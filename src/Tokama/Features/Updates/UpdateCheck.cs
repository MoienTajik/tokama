using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.GitHub;
using Tokama.Shared.Versioning;

namespace Tokama.Features.Updates;

/// <summary>One round of <see cref="UpdateWorker"/>: remember the version that runs, then ask for a newer one.</summary>
internal sealed class UpdateCheck(TokamaDbContext db, GitHubReleases github, AppVersion running, TimeProvider time)
{
    private static readonly TimeSpan _between = TimeSpan.FromHours(24);

    // Two rounds at once read the clock a moment apart: the earlier one must not take the other's time for one in the
    // future. A clock that was really wrong is wrong by more.
    private static readonly TimeSpan _clockSlack = TimeSpan.FromMinutes(5);

    public async Task RunAsync(CancellationToken ct)
    {
        // A build that nobody released is never remembered, so that the way back never names it, and it never asks.
        if (!running.IsRelease)
        {
            return;
        }

        // Also when the check is off.
        var version = running.ToString();
        await db.UpdateStates
            .Where(u => u.RunningVersion != version)
            .ExecuteUpdateAsync(
                row => row.SetProperty(u => u.PreviousVersion, u => u.RunningVersion).SetProperty(u => u.RunningVersion, version),
                ct);

        // The request is noted before it is made: a crash, a restart or off and on again never makes a second one.
        var now = time.GetDbNow();
        var dueIfAskedUpTo = now - _between;
        var fromTheFuture = now + _clockSlack;
        var due = await db.UpdateStates
            .Where(u => u.CheckEnabled && (u.AskedAt == null || u.AskedAt <= dueIfAskedUpTo || u.AskedAt > fromTheFuture))
            .ExecuteUpdateAsync(row => row.SetProperty(u => u.AskedAt, now), ct);
        if (due == 0)
        {
            return;
        }

        var latest = await github.LatestAsync(ct);

        // Switched off while GitHub answered: the answer is dropped.
        var enabled = db.UpdateStates.Where(u => u.CheckEnabled);
        var at = time.GetDbNow();
        if (latest is null)
        {
            await enabled.ExecuteUpdateAsync(row => row.SetProperty(u => u.FailedAt, at), ct);
            return;
        }

        var number = latest.Version.ToString();
        await enabled.ExecuteUpdateAsync(
            row => row.SetProperty(u => u.LatestVersion, number)
                .SetProperty(u => u.LatestPublishedAt, latest.PublishedAt)
                .SetProperty(u => u.LatestNotes, latest.Notes)
                .SetProperty(u => u.AnsweredAt, at)
                .SetProperty(u => u.FailedAt, (DateTimeOffset?)null),
            ct);
    }
}
