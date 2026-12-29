using System.Collections.Concurrent;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>
/// Sends an on-screen message when playback is refused. This reaches apps that cannot run
/// the web notice, as long as they support Jellyfin's "display message" command.
/// </summary>
public class UserNotifier(ISessionManager sessionManager, ILogger<UserNotifier> logger)
{
    private readonly ConcurrentDictionary<Guid, DateTime> _lastSent = new();

    private readonly ConcurrentDictionary<Guid, (string Libraries, DateTime At)> _lastRefusal = new();

    /// <summary>
    /// The libraries behind a refusal in the last few seconds, or null. The web script uses
    /// this to tell a limit apart from any other playback error.
    /// </summary>
    public string? RecentRefusal(Guid userId)
        => _lastRefusal.TryGetValue(userId, out var refusal) && DateTime.UtcNow - refusal.At < TimeSpan.FromSeconds(15)
            ? refusal.Libraries
            : null;

    public void LimitReached(Guid userId, string libraries)
    {
        _lastRefusal[userId] = (libraries, DateTime.UtcNow);

        // Players retry many times. One message per 30 seconds is enough.
        var now = DateTime.UtcNow;
        if (_lastSent.TryGetValue(userId, out var last) && now - last < TimeSpan.FromSeconds(30))
        {
            return;
        }

        _lastSent[userId] = now;
        _ = SendAsync(userId, libraries);
    }

    private async Task SendAsync(Guid userId, string libraries)
    {
        foreach (var session in sessionManager.Sessions.Where(s => s.UserId == userId).ToList())
        {
            try
            {
                var message = new MessageCommand
                {
                    Header = "Daily data limit reached",
                    Text = $"You have used today's data for {libraries}. It resets at midnight (server time).",
                    TimeoutMs = 10000
                };
                await sessionManager.SendMessageCommand(session.Id, session.Id, message, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not send the limit message to {Device}", session.DeviceName);
            }
        }
    }
}
