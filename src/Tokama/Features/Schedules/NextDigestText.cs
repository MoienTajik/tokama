using Tokama.Shared.Scheduling;

namespace Tokama.Features.Schedules;

/// <summary>
/// The words of the "Next digest" box that are this page's own. The day wording is <see cref="TimeText"/>, shared
/// with the other pages. No zone name appears: the zone field is right above.
/// </summary>
internal static class NextDigestText
{
    public const string TimeDue = "Due now";

    /// <summary>The time on its own line (<c>Tomorrow at 07:00</c>), or <c>Due now</c> when it has come.</summary>
    public static string Box(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        due <= now ? TimeDue : TimeText.When(due, now, timeZone, standalone: true);

    /// <summary>The time inside a sentence (<c>tomorrow at 07:00</c>), or <c>due now</c> when it has come.</summary>
    public static string Sentence(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        due <= now ? "due now" : TimeText.When(due, now, timeZone);

    /// <summary>The line for a schedule that is not saved yet.</summary>
    public static string Unsaved(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        TimeText.When(due, now, timeZone, standalone: true) + ", once you save";

    /// <summary>
    /// How long until <paramref name="due"/>: <c>in 40 minutes</c> (rounded up), <c>in 13 hours</c> (to the nearest
    /// hour, while under 24 hours or on the same local date), then calendar days in the zone (<c>in 3 days</c>), so the
    /// number agrees with the day word beside it. Null at or after the due time.
    /// </summary>
    public static string? In(DateTimeOffset due, DateTimeOffset now, string timeZone)
    {
        var span = due - now;
        if (span <= TimeSpan.Zero)
        {
            return null;
        }

        var minutes = (int)Math.Ceiling(span.TotalMinutes);
        if (minutes < 60)
        {
            return minutes == 1 ? "in 1 minute" : $"in {minutes} minutes";
        }

        var dueDay = DateOnly.FromDateTime(ScheduleMath.ToLocal(timeZone, due).DateTime);
        var nowDay = DateOnly.FromDateTime(ScheduleMath.ToLocal(timeZone, now).DateTime);
        if (span < TimeSpan.FromHours(24) || dueDay == nowDay)
        {
            var hours = (int)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero);
            return hours == 1 ? "in 1 hour" : $"in {hours} hours";
        }

        var days = dueDay.DayNumber - nowDay.DayNumber;
        return days == 1 ? "in 1 day" : $"in {days} days";
    }
}
