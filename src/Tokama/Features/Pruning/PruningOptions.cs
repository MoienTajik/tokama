using System.ComponentModel.DataAnnotations;

namespace Tokama.Features.Pruning;

/// <summary>Section <c>Pruning</c>. What a pass deletes cannot be restored without a backup, so the lower limits matter.</summary>
internal sealed class PruningOptions
{
    /// <summary>An item first seen longer ago may be deleted. At least 30, over four times the 7-day digest window.</summary>
    [Range(30, 3650)]
    public int ItemDays { get; set; } = 60;

    /// <summary>A feed nobody has followed for this long may be deleted.</summary>
    [Range(7, 3650)]
    public int OrphanFeedDays { get; set; } = 30;

    /// <summary>The text of a save made longer ago is deleted; the save stays.</summary>
    [Range(7, 3650)]
    public int SaveTextDays { get; set; } = 30;

    /// <summary>The UTC time from which a day's pass is due. It runs later when the app is off then.</summary>
    public TimeOnly RunAtUtc { get; set; } = new(3, 0);

    /// <summary>The day whose work is due at <paramref name="now"/>: the day of the last <see cref="RunAtUtc"/> that has passed.</summary>
    public DateOnly DayOfWork(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime - RunAtUtc.ToTimeSpan());
}
