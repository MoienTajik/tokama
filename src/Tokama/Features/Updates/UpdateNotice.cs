using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Versioning;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Updates;

/// <summary>Read once for a request, also when the page has two menus. It never fails a page.</summary>
internal sealed partial class UpdateNotice(TokamaDbContext db, AppVersion running, ILogger<UpdateNotice> logger) : INavNotice
{
    private Task<NavNotice?>? _notice;

    public Task<NavNotice?> CurrentAsync(CancellationToken ct) => _notice ??= ReadAsync(ct);

    private async Task<NavNotice?> ReadAsync(CancellationToken ct)
    {
        try
        {
            var state = await db.UpdateStates.AsNoTracking().SingleAsync(ct);
            return NewerVersion.In(state, running) is { } latest ? new NavNotice(AboutModel.Route, latest.ToString()) : null;
        }
#pragma warning disable CA1031 // The navigation is on every page: without this answer the page still works.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogReadFailed(logger, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read whether a newer version is out")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
