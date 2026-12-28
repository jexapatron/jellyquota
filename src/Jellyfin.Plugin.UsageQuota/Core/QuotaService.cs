using System.Collections.Concurrent;
using Jellyfin.Plugin.UsageQuota.Configuration;

namespace Jellyfin.Plugin.UsageQuota.Core;

/// <summary>What a request is doing. Playing and downloading are allowed separately.</summary>
public enum MediaKind
{
    Play,
    Download
}

/// <summary>One library's numbers for one user.</summary>
public record LibraryStatus(string Library, long UsedBytes, long? LimitBytes, bool Lifted)
{
    public bool Exceeded => !Lifted && LimitBytes is { } limit && UsedBytes >= limit;
}

/// <summary>
/// The rules: what each user's limit is, whether they are over it, and which titles
/// they are still allowed to finish.
/// </summary>
public class QuotaService
{
    public const long BytesPerGB = 1_000_000_000;

    private static readonly TimeSpan _stopGrace = TimeSpan.FromSeconds(60);

    private readonly Func<PluginConfiguration> _config;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<(Guid User, Guid Item, MediaKind Kind), Grant> _grants = new();

    public QuotaService(Func<PluginConfiguration> config, UsageStore store, TimeProvider time)
    {
        _config = config;
        Store = store;
        _time = time;
    }

    public UsageStore Store { get; }

    public PluginConfiguration Config => _config();

    /// <summary>True when the library has a default limit or any user rule.</summary>
    public bool IsTracked(string library)
        => Config.Libraries.Any(l => Same(l.LibraryName, library))
           || Config.UserRules.Any(r => Same(r.LibraryName, library));

    public IEnumerable<string> TrackedLibraries()
        => Config.Libraries.Select(l => l.LibraryName)
            .Concat(Config.UserRules.Select(r => r.LibraryName))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The limit in bytes, or null for no limit. A user rule beats the default.</summary>
    public long? LimitFor(Guid userId, string library)
    {
        var rule = Config.UserRules.FirstOrDefault(r =>
            Same(r.LibraryName, library) && Guid.TryParse(r.UserId, out var id) && id == userId);
        if (rule is not null)
        {
            return rule.Unlimited ? null : ToBytes(rule.DailyLimitGB);
        }

        var standard = Config.Libraries.FirstOrDefault(l => Same(l.LibraryName, library));
        return standard is null ? null : ToBytes(standard.DailyLimitGB);
    }

    public LibraryStatus Status(Guid userId, string library)
        => new(library, Store.Get(userId, library), LimitFor(userId, library), Store.IsLifted(userId, library));

    /// <summary>
    /// Decides whether a media request may go ahead.
    /// Going over the limit never cuts off a title that was started under it.
    /// </summary>
    /// <param name="startsTitle">True for requests that fetch media, which earn the right to finish.</param>
    public bool TryAllow(Guid userId, Guid itemId, MediaKind kind, IReadOnlyList<string> libraries, bool startsTitle)
    {
        var now = _time.GetUtcNow();
        var key = (userId, itemId, kind);

        if (_grants.TryGetValue(key, out var grant) && grant.IsAlive(now, Config))
        {
            grant.Touch(now);
            return true;
        }

        if (libraries.Any(l => Status(userId, l).Exceeded))
        {
            return false;
        }

        if (startsTitle)
        {
            _grants[key] = new Grant(now);
            Prune(now);
        }

        return true;
    }

    /// <summary>Playback is still going (including paused), so keep the title allowed.</summary>
    public void KeepAlive(Guid userId, Guid itemId)
    {
        var now = _time.GetUtcNow();
        if (_grants.TryGetValue((userId, itemId, MediaKind.Play), out var grant) && grant.IsAlive(now, Config))
        {
            grant.Touch(now);
        }
    }

    /// <summary>
    /// Playback stopped. Allow a short grace period, because players sometimes stop and
    /// restart when the quality or audio track changes.
    /// </summary>
    public void Stopped(Guid userId, Guid itemId)
    {
        if (_grants.TryGetValue((userId, itemId, MediaKind.Play), out var grant))
        {
            grant.EndsAt = _time.GetUtcNow() + _stopGrace;
        }
    }

    private static long ToBytes(double gigabytes) => (long)(Math.Max(0, gigabytes) * BytesPerGB);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void Prune(DateTimeOffset now)
    {
        foreach (var pair in _grants)
        {
            if (!pair.Value.IsAlive(now, Config))
            {
                _grants.TryRemove(pair.Key, out _);
            }
        }
    }

    private sealed class Grant(DateTimeOffset started)
    {
        private readonly DateTimeOffset _started = started;
        private DateTimeOffset _lastSeen = started;

        /// <summary>Set after a stop. Any new activity clears it.</summary>
        public DateTimeOffset? EndsAt { get; set; }

        public void Touch(DateTimeOffset now)
        {
            _lastSeen = now;
            EndsAt = null;
        }

        public bool IsAlive(DateTimeOffset now, PluginConfiguration config)
            => (EndsAt is null || now < EndsAt)
               && now - _lastSeen < TimeSpan.FromMinutes(Math.Max(1, config.GrantIdleMinutes))
               && now - _started < TimeSpan.FromHours(Math.Max(1, config.MaxGrantHours));
    }
}
