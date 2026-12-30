using Jellyfin.Plugin.UsageQuota.Core;
using Jellyfin.Plugin.UsageQuota.Server;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.UsageQuota;

/// <summary>
/// Jellyfin calls this once at startup so the plugin can add its own services.
/// </summary>
public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        // Usage numbers and limit rules.
        serviceCollection.AddSingleton(provider =>
        {
            var paths = provider.GetRequiredService<IApplicationPaths>();
            var file = Path.Combine(paths.PluginConfigurationsPath, "UsageQuota.usage.json");
            return new QuotaService(
                () => Plugin.Instance!.Configuration,
                new UsageStore(file, TimeProvider.System),
                TimeProvider.System);
        });

        serviceCollection.AddSingleton<LibraryResolver>();
        serviceCollection.AddSingleton<ActivityLog>();
        serviceCollection.AddSingleton<RequestIdentifier>();
        serviceCollection.AddSingleton<UserNotifier>();

        // Keeps "finish what you started" alive and saves usage to disk.
        serviceCollection.AddHostedService<SessionWatcher>();

        // Counts and blocks media requests. It runs around every API controller.
        serviceCollection.AddSingleton<QuotaFilter>();
        serviceCollection.Configure<MvcOptions>(options => options.Filters.AddService<QuotaFilter>());

        // Adds the notice script to the web client without editing any files on disk.
        serviceCollection.AddSingleton<IStartupFilter, WebNoticeInjector>();
    }
}
