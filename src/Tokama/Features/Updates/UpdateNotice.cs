using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Versioning;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Updates;

/// <summary>
/// A newer version if one is out, else the one that runs; a build that nobody released has no number to show.
/// Read once for a request, also when the page has two menus. It never fails a page.
/// </summary>
internal sealed partial class UpdateNotice(TokamaDbContext db, AppVersion running, ILogger<UpdateNotice> logger) : INavNotice
{
    private Task<NavNotice?>? _notice;

    public Task<NavNotice?> CurrentAsync(CancellationToken ct) => _notice ??= ReadAsync(ct);

    private async Task<NavNotice?> ReadAsync(CancellationToken ct)
    {
        try
        {
            var state = await db.UpdateStates.AsNoTracking().SingleAsync(ct);
            if (NewerVersion.In(state, running) is { } latest)
            {
                return new NavNotice(AboutModel.Route, latest.ToString(), IsNewer: true);
            }
        }
#pragma warning disable CA1031 // The navigation is on every page: without this answer the page still works.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogReadFailed(logger, ex);
        }

        return running.IsRelease ? new NavNotice(AboutModel.Route, running.ToString(), IsNewer: false) : null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read whether a newer version is out")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
