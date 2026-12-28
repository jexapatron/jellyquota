using System.Text;
using Jellyfin.Plugin.UsageQuota.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>
/// Adds one script tag to the web client's index.html as it is sent to the browser.
/// Nothing on disk is edited, so it survives Jellyfin updates and needs no file permissions.
/// </summary>
public class WebNoticeInjector(QuotaService quota, ILogger<WebNoticeInjector> logger) : IStartupFilter
{
    // Relative to /web/, so it also works when Jellyfin has a base URL.
    private const string Tag = "<script defer src=\"../UsageQuota/notice.js\"></script>";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(InjectAsync);
        next(app);
    };

    private async Task InjectAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isIndex = HttpMethods.IsGet(context.Request.Method)
                      && (path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
                          || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase));
        if (!isIndex || !quota.Config.ShowWebNotice)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // Ask for the whole, uncompressed page so it can be edited.
        var headers = context.Request.Headers;
        headers.Remove("Accept-Encoding");
        headers.Remove("If-Modified-Since");
        headers.Remove("If-None-Match");
        headers.Remove("Range");

        var original = context.Features.GetRequiredFeature<IHttpResponseBodyFeature>();
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Features.Set(original);
        }

        var bytes = buffer.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK)
        {
            var html = Encoding.UTF8.GetString(bytes);
            var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (end >= 0)
            {
                bytes = Encoding.UTF8.GetBytes(html.Insert(end, Tag));
                context.Response.Headers.Remove("ETag");
                context.Response.Headers.Remove("Last-Modified");
                context.Response.ContentLength = bytes.Length;
            }
            else
            {
                logger.LogWarning("The web page had no </body> tag, so the limit notice was not added");
            }
        }

        if (bytes.Length > 0)
        {
            await context.Response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
