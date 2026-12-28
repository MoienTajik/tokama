using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Scheduling;

namespace Tokama.Features.Schedules;

/// <summary>The result of <see cref="ScheduleStore.SaveAsync"/>.</summary>
public readonly record struct SaveResult(bool OverDailyCap, DateTimeOffset NextDueAt);

/// <summary>Reads and writes the <c>schedules</c> row of one profile, and reads what its digests cost. Every method takes the profile id, never a user's request data.</summary>
public sealed class ScheduleStore(TokamaDbContext db, TimeProvider time)
{
    public Task<Schedule?> GetAsync(long profileId, CancellationToken ct) =>
        db.Schedules.AsNoTracking().SingleOrDefaultAsync(s => s.ProfileId == profileId, ct);

    /// <summary>What the newest ok digests of the profile cost, at most <see cref="ScheduleCost.Digests"/>.</summary>
    public Task<List<decimal>> RecentCostsAsync(long profileId, CancellationToken ct) =>
        db.Digests
            .Where(d => d.ProfileId == profileId && d.Status == DigestStatus.Ok)
            .OrderByDescending(d => d.StartedAt)
            .ThenByDescending(d => d.Id)
            .Select(d => d.CostUsd)
            .Take(ScheduleCost.Digests)
            .ToListAsync(ct);

    /// <summary>The first row of a new profile. No cap check: a first profile with one time a day is under it.</summary>
    public async Task CreateAsync(long profileId, ScheduleValues values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        var now = time.GetUtcNow();
        db.Schedules.Add(Row(profileId, values, now, ScheduleMath.NextDue(values.TimeZone, values.Days, values.Times, now)));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Writes the schedule and sets <c>next_due_at</c> to the next slot after now, with one exception: a row that is
    /// already due (<c>next_due_at &lt;= now</c>) keeps its time, so a save never cancels a run that is due or under
    /// way. It never writes <c>locked_until</c>. Returns <c>OverDailyCap</c> and writes nothing when this user's other
    /// profiles plus these times are more than <see cref="ScheduleRules.MaxTimesPerDay"/> digests a day.
    /// </summary>
    public async Task<SaveResult> SaveAsync(long profileId, ScheduleValues values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        var now = time.GetUtcNow();
        var next = ScheduleMath.NextDue(values.TimeZone, values.Days, values.Times, now);

        var owner = db.Profiles.Where(p => p.Id == profileId).Select(p => p.UserId);
        var others = await db.Schedules
            .Where(s => s.ProfileId != profileId && db.Profiles.Any(p => p.Id == s.ProfileId && owner.Contains(p.UserId)))
            .SumAsync(s => s.Times.Length, ct);
        if (others + values.Times.Length > ScheduleRules.MaxTimesPerDay)
        {
            return new SaveResult(OverDailyCap: true, default);
        }

        if (await UpdateAsync(profileId, values, now, next, ct) == 0)
        {
            try
            {
                db.Schedules.Add(Row(profileId, values, now, next));
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
            {
                // Two first saves raced and the other one won: update its row.
                db.ChangeTracker.Clear();
                await UpdateAsync(profileId, values, now, next, ct);
            }
        }

        var due = await db.Schedules.AsNoTracking().Where(s => s.ProfileId == profileId).Select(s => s.NextDueAt).SingleAsync(ct);
        return new SaveResult(OverDailyCap: false, due);
    }

    private static Schedule Row(long profileId, ScheduleValues values, DateTimeOffset now, DateTimeOffset next) => new()
    {
        ProfileId = profileId,
        TimeZone = values.TimeZone,
        Days = values.Days,
        Times = values.Times,
        NextDueAt = next,
        LockedUntil = null,
        UpdatedAt = now,
    };

    private Task<int> UpdateAsync(long profileId, ScheduleValues values, DateTimeOffset now, DateTimeOffset next, CancellationToken ct) =>
        db.Schedules.Where(s => s.ProfileId == profileId).ExecuteUpdateAsync(
            set => set
                .SetProperty(s => s.TimeZone, values.TimeZone)
                .SetProperty(s => s.Days, values.Days)
                .SetProperty(s => s.Times, values.Times)
                .SetProperty(s => s.UpdatedAt, now)
                .SetProperty(s => s.NextDueAt, s => s.NextDueAt <= now ? s.NextDueAt : next),
            ct);
}
