using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;

namespace Tokama.Features.Pruning;

public enum CopyReason
{
    Unknown,
    DiskFull,
    NotWritable,
    FolderUnreadable,
}

/// <summary>What the line on Today says while no nightly copy works.</summary>
/// <param name="Since">The day of the newest nightly copy, such as "24 December"; null when there is none.</param>
/// <param name="Reason">Why, when Tokama knows it.</param>
public sealed record CopyGap(string? Since, CopyReason Reason);

/// <summary>Says when nightly copies have stopped, by the names of the copies that are there and the last try.</summary>
public sealed class CopyWatch
{
    // A line at the first failed night would mostly be about a failure that the next try mends.
    private const int _daysWithoutCopy = 3;

    private readonly DatabaseCopies _copies;
    private readonly TokamaDbContext _db;
    private readonly PruningOptions _options;
    private readonly TimeProvider _time;

    internal CopyWatch(DatabaseCopies copies, TokamaDbContext db, PruningOptions options, TimeProvider time)
    {
        _copies = copies;
        _db = db;
        _options = options;
        _time = time;
    }

    /// <summary>
    /// Null unless the last try failed and the newest nightly copy is more than 3 days old. Without a try that failed,
    /// an old copy only means that the computer slept and the next one is about to be made. Without any copy, the oldest
    /// feed or save must be that old: before it there is little to lose. A folder that can't be read is said at once.
    /// </summary>
    public async Task<CopyGap?> FindAsync(CancellationToken ct)
    {
        var today = _options.DayOfWork(_time.GetUtcNow());
        DateOnly? last;
        try
        {
            last = _copies.LastNightlyCopy(today);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new CopyGap(null, CopyReason.FolderUnreadable);
        }

        CopyReason reason;
        switch (_copies.LastTrouble)
        {
            case CopyTrouble.None:
                return null;
            case CopyTrouble.DiskFull:
                reason = CopyReason.DiskFull;
                break;
            case CopyTrouble.NotAllowed:
                reason = CopyReason.NotWritable;
                break;
            default:
                reason = CopyReason.Unknown;
                break;
        }

        if (last is { } day)
        {
            return IsLongAgo(day, today) ? new CopyGap(day.ToString("d MMMM", CultureInfo.InvariantCulture), reason) : null;
        }

        var feed = await _db.Subscriptions.OrderBy(s => s.CreatedAt).Select(s => (DateTimeOffset?)s.CreatedAt).FirstOrDefaultAsync(ct);
        var save = await _db.Saves.OrderBy(s => s.SavedAt).Select(s => (DateTimeOffset?)s.SavedAt).FirstOrDefaultAsync(ct);
        return new[] { feed, save }.Min() is { } first && IsLongAgo(_options.DayOfWork(first), today) ? new CopyGap(null, reason) : null;
    }

    private static bool IsLongAgo(DateOnly day, DateOnly today) => today.DayNumber - day.DayNumber > _daysWithoutCopy;
}
