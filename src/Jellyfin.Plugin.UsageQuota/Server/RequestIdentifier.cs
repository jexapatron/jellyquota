using System.Collections.Concurrent;
using System.Security.Claims;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>
/// Works out which user a request belongs to.
/// Jellyfin lets many video requests through without a login, so when there is none we fall
/// back to clues remembered from that user's earlier, logged-in requests.
/// </summary>
public class RequestIdentifier(ISessionManager sessionManager)
{
    private static readonly TimeSpan _memory = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<string, (Guid User, DateTime Seen)> _clues = new();
    private DateTime _nextPrune = DateTime.UtcNow.AddHours(1);

    /// <summary>Remember clues from a logged-in request.</summary>
    public void Learn(HttpContext context, Guid? itemId)
    {
        var user = LoggedInUser(context);
        if (user is null)
        {
            return;
        }

        var entry = (user.Value, DateTime.UtcNow);
        foreach (var clue in Clues(context, itemId))
        {
            _clues[clue] = entry;
        }

        Prune();
    }

    public Guid? Identify(HttpContext context, Guid itemId)
    {
        // 1. A real login is always the best answer.
        if (LoggedInUser(context) is { } user)
        {
            return user;
        }

        // An API key (another program, not a person) is not limited.
        if (context.User.HasClaim("Jellyfin-IsApiKey", bool.TrueString))
        {
            return Guid.Empty;
        }

        // 2. Clues, from most to least specific.
        foreach (var clue in Clues(context, itemId))
        {
            if (_clues.TryGetValue(clue, out var hit) && DateTime.UtcNow - hit.Seen < _memory)
            {
                return hit.User;
            }
        }

        // 3. A session at the same address that is playing this item.
        var address = context.Connection.RemoteIpAddress?.ToString();
        var session = sessionManager.Sessions.FirstOrDefault(s =>
            s.RemoteEndPoint == address && s.NowPlayingItem?.Id == itemId && s.UserId != Guid.Empty);
        return session?.UserId;
    }

    private static Guid? LoggedInUser(HttpContext context)
        => Guid.TryParse(context.User.FindFirstValue("Jellyfin-UserId"), out var id) && id != Guid.Empty ? id : null;

    private static IEnumerable<string> Clues(HttpContext context, Guid? itemId)
    {
        var playSession = Query(context, "PlaySessionId");
        if (playSession is not null)
        {
            yield return "play:" + playSession;
        }

        var device = Query(context, "DeviceId") ?? context.User.FindFirstValue("Jellyfin-DeviceId");
        if (!string.IsNullOrEmpty(device))
        {
            yield return "device:" + device;
        }

        var address = context.Connection.RemoteIpAddress?.ToString();
        if (address is not null)
        {
            if (itemId is not null)
            {
                yield return $"item:{address}|{itemId:N}";
            }

            // Weakest clue: the last user seen at this address.
            yield return "address:" + address;
        }
    }

    // ASP.NET query lookups ignore upper and lower case.
    private static string? Query(HttpContext context, string name)
    {
        var value = context.Request.Query[name].ToString();
        return value.Length == 0 ? null : value;
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        if (now < _nextPrune)
        {
            return;
        }

        _nextPrune = now.AddHours(1);
        foreach (var pair in _clues)
        {
            if (now - pair.Value.Seen > _memory)
            {
                _clues.TryRemove(pair.Key, out _);
            }
        }
    }
}
