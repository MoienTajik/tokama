using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Ai;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Digests;

/// <summary>
/// Who may start a run under <see cref="Digest.RunsPerDay"/>: each one spends the reader's own key, and saving the
/// schedule over and over makes it due again and again.
/// </summary>
internal static class RunLimit
{
    // A run that a restart of the app cut off, and the stop after two of them: Tokama's doing, not the reader's.
    private static readonly string[] _cutOff = [AiErrorKinds.Abandoned, DigestErrorKinds.StoppedAfterAbandoned];

    /// <summary>
    /// How many of them Run now may start. It leaves the schedule one run for each of its times, and one more: yesterday's
    /// run of the same time started a few seconds either side of 24 hours ago, so it can still count.
    /// </summary>
    public static int RunNowPerDay(int timesPerDay) => Digest.RunsPerDay - 1 - timesPerDay;

    /// <summary>
    /// The user's runs of the last 24 hours that count against the limits. A skipped run called no model and does not count.
    /// Nor does one that failed on a key since replaced: it paid for nothing, and the reader must not wait after saving the
    /// new key. Nor does one that was cut off, though it may have paid: a slot adds at most two of those.
    /// </summary>
    public static IQueryable<Digest> Counted(TokamaDbContext db, long userId, DateTimeOffset now)
    {
        var since = now.AddHours(-24);
        // Both sides are filtered by user: without it each call reads the runs of all readers.
        var replaced = db.WithReplacedKey()
            .Where(d => db.Profiles.Any(p => p.Id == d.ProfileId && p.UserId == userId))
            .Select(d => d.Id);
        return db.Digests.Where(d => d.StartedAt > since && d.Status != DigestStatus.Skipped && !replaced.Contains(d.Id)
            && !_cutOff.Contains(d.ErrorKind!)
            && db.Profiles.Any(p => p.Id == d.ProfileId && p.UserId == userId));
    }

    /// <summary>When the number of these runs is below <paramref name="max"/> again; null when it is now.</summary>
    public static async Task<DateTimeOffset?> FreeAtAsync(IQueryable<Digest> counted, int max, CancellationToken ct)
    {
        var oldestThatCounts = await counted
            .OrderByDescending(d => d.StartedAt)
            .Skip(max - 1)
            .Select(d => (DateTimeOffset?)d.StartedAt)
            .FirstOrDefaultAsync(ct);
        return oldestThatCounts?.AddHours(24);
    }
}
