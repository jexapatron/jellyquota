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
    ActivityLog activity,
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
        var request = "unknown";
        Guid? itemId = null;

        try
        {
            itemId = ItemId(context);
            identifier.Learn(http, itemId);

            var action = context.ActionDescriptor as ControllerActionDescriptor;
            var rule = action is null ? Rule.Ignore : RuleFor(action);
            request = action is null ? "unknown" : $"{action.ControllerName}.{action.ActionName}";

            if (rule == Rule.Ignore || itemId is null)
            {
                // Note video-looking requests that are skipped, so nothing goes missing silently.
                var path = http.Request.Path.Value ?? string.Empty;
                if (HttpMethods.IsGet(http.Request.Method)
                    && (path.Contains("/Videos/", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("/Audio/", StringComparison.OrdinalIgnoreCase)))
                {
                    activity.Record(null, itemId, request, string.Empty, "Not counted: request type not recognised");
                }
            }
            else
            {
                var item = itemId.Value;
                var all = libraries.LibrariesFor(item);
                var tracked = all.Where(quota.IsTracked).ToList();
                var names = string.Join(", ", all);
                var user = identifier.Identify(http, item);
                var userId = user ?? Guid.Empty;   // Empty: unknown user or an API key.
                var show = rule != Rule.CountOnly; // Artwork would flood the recent list.

                if (user is null && tracked.Count > 0)
                {
                    WarnUnidentified(http);
                    if (quota.Config.BlockUnidentified && rule is Rule.Media or Rule.Download)
                    {
                        activity.Record(null, item, request, names, "Refused: user unknown");
                        context.Result = Refused("The server could not tell who is asking for this.");
                        return;
                    }
                }

                if (userId != Guid.Empty && tracked.Count > 0 && rule != Rule.CountOnly)
                {
                    var kind = rule == Rule.Download ? MediaKind.Download : MediaKind.Play;
                    var startsTitle = rule != Rule.CheckOnly && !HttpMethods.IsHead(http.Request.Method);
                    if (!quota.TryAllow(userId, item, kind, tracked, startsTitle))
                    {
                        var over = string.Join(", ", tracked.Where(l => quota.Status(userId, l).Exceeded));
                        notifier.LimitReached(userId, over);
                        activity.Record(userId, item, request, names, "Refused: limit reached");
                        context.Result = Refused($"Daily data limit reached for {over}.");
                        return;
                    }
                }

                var result = user is null ? "Yearly total only: user unknown"
                    : userId == Guid.Empty ? "Yearly total only: API key"
                    : all.Count == 0 ? "Counted for the user: no library found"
                    : tracked.Count == 0 ? "Counted for the user: library has no limit"
                    : "Counted";
                var entry = show ? activity.Record(user, item, request, names, result) : null;

                // Yearly totals count everything sent. Daily numbers only cover limited libraries.
                count = bytes =>
                {
                    entry?.AddBytes(bytes);
                    quota.Store.AddToYearTotal(bytes, userId);
                    if (userId != Guid.Empty)
                    {
                        tracked.ForEach(l => quota.Store.Add(userId, l, bytes));
                    }
                };
            }
        }
        catch (Exception ex)
        {
            // A bug here must never take down playback for everyone.
            logger.LogError(ex, "Usage Quota could not check {Path}", http.Request.Path);
            activity.Record(null, itemId, request, string.Empty, "Not counted: error (" + ex.Message + ")");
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
