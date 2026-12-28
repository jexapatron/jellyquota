using Jellyfin.Plugin.UsageQuota.Core;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>
/// Listens for playback progress and stop events, and saves usage to disk every few seconds.
/// </summary>
public class SessionWatcher(ISessionManager sessions, QuotaService quota, ILogger<SessionWatcher> logger)
    : BackgroundService
{
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        sessions.PlaybackProgress += OnProgress;
        sessions.PlaybackStopped += OnStopped;
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        sessions.PlaybackProgress -= OnProgress;
        sessions.PlaybackStopped -= OnStopped;
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        Save();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            Save();
        }
    }

    private void Save()
    {
        try
        {
            quota.Store.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Usage Quota could not save today's usage");
        }
    }

    private void OnProgress(object? sender, PlaybackProgressEventArgs e)
    {
        if (e.Item is not null)
        {
            e.Users.ForEach(u => quota.KeepAlive(u.Id, e.Item.Id));
        }
    }

    private void OnStopped(object? sender, PlaybackStopEventArgs e)
    {
        if (e.Item is not null)
        {
            e.Users.ForEach(u => quota.Stopped(u.Id, e.Item.Id));
        }
    }
}
