using Jellyfin.Plugin.UsageQuota.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>
/// Runs around every Jellyfin API request. For requests that send media it
/// (1) refuses them when the user is over the limit and (2) counts the bytes sent.
/// </summary>
public class QuotaFilter(
    QuotaService quota,
    LibraryResolver libraries,
    RequestIdentifier identifier,
    UserNotifier notifier,
    ILogger<QuotaFilter> logger) : IAsyncResourceFilter
{
    // Jellyfin names the item differently in different controllers.
    private static readonly string[] _itemRouteNames = ["itemId", "routeItemId", "videoId"];

    private DateTime _lastWarning;

    private enum Rule
    {
        Ignore,
        CountOnly,   // Artwork: counted, never blocked, so browsing still works.
        CheckOnly,   // "Can I play this?" requests.
        Media,
        Download
    }

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        Action<long>? count = null;

        try
        {
            var itemId = ItemId(context);
            identifier.Learn(http, itemId);

            var rule = context.ActionDescriptor is ControllerActionDescriptor action ? RuleFor(action) : Rule.Ignore;
            if (rule != Rule.Ignore && itemId is { } item)
            {
                var tracked = libraries.LibrariesFor(item).Where(quota.IsTracked).ToList();
                Guid? limitedUser = null;

                // Only limited libraries need to know who is asking.
                if (tracked.Count > 0)
                {
                    var user = identifier.Identify(http, item);
                    if (user is null)
                    {
                        WarnUnidentified(http);
                        if (quota.Config.BlockUnidentified && rule is Rule.Media or Rule.Download)
                        {
                            context.Result = Refused("The server could not tell who is asking for this.");
                            return;
                        }
                    }
                    else if (user.Value != Guid.Empty)
                    {
                        var userId = user.Value;
                        if (rule != Rule.CountOnly)
                        {
                            var kind = rule == Rule.Download ? MediaKind.Download : MediaKind.Play;
                            var startsTitle = rule != Rule.CheckOnly && !HttpMethods.IsHead(http.Request.Method);
                            if (!quota.TryAllow(userId, item, kind, tracked, startsTitle))
                            {
                                var names = string.Join(", ", tracked.Where(l => quota.Status(userId, l).Exceeded));
                                notifier.LimitReached(userId, names);
                                context.Result = Refused($"Daily data limit reached for {names}.");
                                return;
                            }
                        }

                        limitedUser = userId;
                    }
                }

                // The yearly total counts everything sent: every library and every user.
                count = bytes =>
                {
                    quota.Store.AddToYearTotal(bytes);
                    if (limitedUser is { } id)
                    {
                        tracked.ForEach(l => quota.Store.Add(id, l, bytes));
                    }
                };
            }
        }
        catch (Exception ex)
        {
            // A bug here must never take down playback for everyone.
            logger.LogError(ex, "Usage Quota could not check {Path}", http.Request.Path);
        }

        if (count is null)
        {
            await next().ConfigureAwait(false);
            return;
        }

        // Swap in a counting response body for the length of this request.
        var original = http.Features.GetRequiredFeature<IHttpResponseBodyFeature>();
        var counting = new StreamResponseBodyFeature(new CountingStream(original.Stream, count), original);
        http.Features.Set<IHttpResponseBodyFeature>(counting);
        try
        {
            await next().ConfigureAwait(false);
            if (!http.RequestAborted.IsCancellationRequested)
            {
                // Flush anything still buffered so it is counted too.
                await counting.Writer.FlushAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            http.Features.Set(original);
        }
    }

    // Matching on Jellyfin's controller names. Review this list after a major server upgrade.
    private static Rule RuleFor(ControllerActionDescriptor action)
    {
        var name = action.ActionName;
        return action.ControllerName switch
        {
            "Videos" or "Audio" => name.Contains("Stream", StringComparison.Ordinal) ? Rule.Media : Rule.Ignore,
            "UniversalAudio" or "DynamicHls" or "HlsSegment" or "Trickplay" or "VideoAttachments" => Rule.Media,
            "Subtitle" => name.StartsWith("GetSubtitle", StringComparison.Ordinal) ? Rule.Media : Rule.Ignore,
            "Library" => name is "GetDownload" or "GetFile" ? Rule.Download : Rule.Ignore,
            "MediaInfo" => name.Contains("PlaybackInfo", StringComparison.Ordinal) ? Rule.CheckOnly : Rule.Ignore,
            "Image" => Rule.CountOnly,
            _ => Rule.Ignore
        };
    }

    private static Guid? ItemId(ResourceExecutingContext context)
    {
        foreach (var name in _itemRouteNames)
        {
            if (context.RouteData.Values.TryGetValue(name, out var value) && Guid.TryParse(value?.ToString(), out var id))
            {
                return id;
            }
        }

        return null;
    }

    private static ObjectResult Refused(string message)
        => new(message) { StatusCode = StatusCodes.Status403Forbidden };

    private void WarnUnidentified(HttpContext http)
    {
        if (DateTime.UtcNow - _lastWarning > TimeSpan.FromMinutes(10))
        {
            _lastWarning = DateTime.UtcNow;
            logger.LogWarning(
                "Could not tell which user requested {Path} from {Address}, so it was not counted",
                http.Request.Path,
                http.Connection.RemoteIpAddress);
        }
    }
}
