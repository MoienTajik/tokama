namespace Tokama.Features.Schedules;

/// <summary>A quick pick: it fills the form, and the reader still saves it.</summary>
public sealed record SchedulePreset(string Key, string Title, string Text, int[] Days, TimeOnly[] Times);

internal static class SchedulePresets
{
    public static readonly SchedulePreset Morning = new("morning", "Every morning", "07:00, every day", [1, 2, 3, 4, 5, 6, 7], [new(7, 0)]);

    public static IReadOnlyList<SchedulePreset> All { get; } =
    [
        Morning,
        new("weekdays", "Weekdays, twice", "07:00 and 18:00, Monday to Friday", [1, 2, 3, 4, 5], [new(7, 0), new(18, 0)]),
        new("sundays", "Sundays", "08:00, once a week", [7], [new(8, 0)]),
    ];

    public static SchedulePreset? Find(string? key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal));
}
