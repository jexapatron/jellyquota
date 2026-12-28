using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.UsageQuota.Configuration;

/// <summary>
/// Settings edited on the admin page. Jellyfin saves them as XML.
/// Arrays are used (not lists) so loading replaces the defaults instead of adding to them.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Default daily limit for each limited library. Unlisted libraries are unlimited.</summary>
    public LibraryLimit[] Libraries { get; set; } =
    [
        new LibraryLimit { LibraryName = "library-01", DailyLimitGB = 33.5 },
        new LibraryLimit { LibraryName = "library-02", DailyLimitGB = 50 }
    ];

    /// <summary>Per-user changes to the defaults.</summary>
    public UserRule[] UserRules { get; set; } = [];

    /// <summary>
    /// A title that was started under the limit may keep playing while it stays active.
    /// After this many minutes with no activity it counts as over.
    /// </summary>
    public int GrantIdleMinutes { get; set; } = 30;

    /// <summary>Longest a single title can keep going past the limit.</summary>
    public int MaxGrantHours { get; set; } = 12;

    /// <summary>Show the pop-up notice in the web client.</summary>
    public bool ShowWebNotice { get; set; } = true;

    /// <summary>
    /// Refuse media requests when the plugin cannot tell which user is asking.
    /// Off by default because it can break some third-party players.
    /// </summary>
    public bool BlockUnidentified { get; set; }
}

public class LibraryLimit
{
    /// <summary>The library's name exactly as shown in Jellyfin (not case sensitive).</summary>
    public string LibraryName { get; set; } = string.Empty;

    /// <summary>Limit in gigabytes. 1 GB = 1,000,000,000 bytes.</summary>
    public double DailyLimitGB { get; set; }
}

public class UserRule
{
    public string UserId { get; set; } = string.Empty;

    public string LibraryName { get; set; } = string.Empty;

    /// <summary>True removes the limit for this user in this library.</summary>
    public bool Unlimited { get; set; }

    /// <summary>Used when <see cref="Unlimited"/> is false.</summary>
    public double DailyLimitGB { get; set; }
}
