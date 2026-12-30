using Jellyfin.Plugin.UsageQuota.Core;
using Jellyfin.Plugin.UsageQuota.Server;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.UsageQuota.Api;

/// <summary>Web addresses used by the notice script and the admin page.</summary>
[ApiController]
[Route("UsageQuota")]
public class UsageQuotaController(QuotaService quota, UserNotifier notifier, ActivityLog activity) : ControllerBase
{
    /// <summary>The browser script. It holds no private data, so no login is needed.</summary>
    [HttpGet("notice.js")]
    [AllowAnonymous]
    public ActionResult Script()
    {
        var stream = GetType().Assembly.GetManifestResourceStream("Jellyfin.Plugin.UsageQuota.Web.quota-notice.js");
        return stream is null ? NotFound() : File(stream, "text/javascript");
    }

    /// <summary>The signed-in user's own numbers.</summary>
    [HttpGet("Me")]
    [Authorize]
    public ActionResult<IEnumerable<LibraryStatus>> Me()
    {
        return Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var userId) && userId != Guid.Empty
            ? Ok(StatusFor(userId))
            : Ok(Array.Empty<LibraryStatus>());
    }

    /// <summary>Was the signed-in user just refused because of a limit?</summary>
    [HttpGet("Refusal")]
    [Authorize]
    public ActionResult Refusal()
    {
        return Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var userId)
               && notifier.RecentRefusal(userId) is { } libraries
            ? Ok(new { Library = libraries })
            : NoContent();
    }

    /// <summary>Data used by everyone since 1 January.</summary>
    [HttpGet("Total")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Total()
    {
        var (year, bytes) = quota.Store.YearTotal();
        return Ok(new { Year = year, Bytes = bytes, Users = quota.Store.UserYearTotals() });
    }

    /// <summary>What happened to the latest video and audio requests.</summary>
    [HttpGet("Activity")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<IEnumerable<ActivityEntry>> Activity() => Ok(activity.Recent());

    /// <summary>The drive care guide linked from the settings page. General advice, nothing private.</summary>
    [HttpGet("drive-care")]
    [AllowAnonymous]
    public ActionResult DriveCare()
    {
        var stream = GetType().Assembly.GetManifestResourceStream("Jellyfin.Plugin.UsageQuota.Web.drive-care.html");
        return stream is null ? NotFound() : File(stream, "text/html; charset=utf-8");
    }

    /// <summary>Today's usage and the yearly total, for a backup file.</summary>
    [HttpGet("State")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<UsageSnapshot> ExportState() => quota.Store.Export();

    /// <summary>Restores usage from a backup file.</summary>
    [HttpPost("State")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult ImportState([FromBody] UsageSnapshot snapshot)
    {
        quota.Store.Import(snapshot);
        quota.Store.Save();
        return NoContent();
    }

    [HttpGet("Users/{userId}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<IEnumerable<LibraryStatus>> ForUser(Guid userId) => Ok(StatusFor(userId));

    /// <summary>Set today's usage back to zero.</summary>
    [HttpPost("Users/{userId}/Reset")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Reset(Guid userId, [FromQuery] string library)
    {
        quota.Store.Reset(userId, library);
        quota.Store.Save();
        return NoContent();
    }

    /// <summary>Lift (or restore) the limit until midnight.</summary>
    [HttpPost("Users/{userId}/Lift")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Lift(Guid userId, [FromQuery] string library, [FromQuery] bool lifted = true)
    {
        quota.Store.SetLifted(userId, library, lifted);
        quota.Store.Save();
        return NoContent();
    }

    private IEnumerable<LibraryStatus> StatusFor(Guid userId)
        => quota.TrackedLibraries().Select(l => quota.Status(userId, l)).ToList();
}
        => quota.TrackedLibraries().Select(l => quota.Status(userId, l)).ToList();
}
