using Jellyfin.Plugin.UsageQuota.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.UsageQuota;

/// <summary>
/// The entry point Jellyfin looks for. It names the plugin and exposes the admin settings page.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>The running plugin. Used to read the latest saved settings.</summary>
    public static Plugin? Instance { get; private set; }

    public override string Name => "Usage Quota";

    public override string Description => "Daily per-user data limits for each library.";

    /// <summary>Never change this ID: Jellyfin uses it to recognise updates.</summary>
    public override Guid Id => Guid.Parse("7c3f0b52-8d1e-4a6b-9f24-2b6a1d9e5c41");

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "UsageQuota",
            DisplayName = "Usage Quota",
            EnableInMainMenu = true,
            EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html"
        };
    }
}
