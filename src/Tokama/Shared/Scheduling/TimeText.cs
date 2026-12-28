using System.Globalization;

namespace Tokama.Shared.Scheduling;

/// <summary>
/// One wording for every time the app shows to a reader, so the pages agree. The reader's calendar decides the words:
/// today, tomorrow, yesterday, the weekday within six days, then day and month (and the year when it is not this year).
/// </summary>
public static class TimeText
{
    /// <summary>
    /// <paramref name="t"/> as words, in the reader's zone: <c>today at 18:00</c>, <c>tomorrow at 07:00</c>,
    /// <c>yesterday at 07:00</c>, <c>on Wednesday at 07:00</c> (2 to 6 days away, before or after), then
    /// <c>on 27 December at 08:00</c>, with the year only when it differs from <paramref name="now"/>'s local year
    /// (<c>on 2 January 2027 at 23:30</c>). The default form fits in a sentence. <paramref name="standalone"/> drops
    /// the leading <c>on </c> and capitalises the first letter, for a line of its own. The clock is 24-hour and
    /// English, and it is the resolved local time (02:30 on the spring-forward night reads 03:00). When
    /// <paramref name="timeZone"/> is null or not a TZDB id, the zone is UTC and <c> UTC</c> ends the text.
    /// A time in the past that is under 60 seconds old reads <c>just now</c> (<c>Just now</c> on its own), in any zone.
    /// </summary>
    public static string When(DateTimeOffset t, DateTimeOffset now, string? timeZone, bool standalone = false)
    {
        if (t <= now && now - t < TimeSpan.FromSeconds(60))
        {
            return standalone ? "Just now" : "just now";
        }

        var known = ScheduleMath.IsValidTimeZone(timeZone);
        var zone = known ? timeZone! : "UTC";
        var local = ScheduleMath.ToLocal(zone, t);
        var today = ScheduleMath.ToLocal(zone, now);
        var days = DateOnly.FromDateTime(local.DateTime).DayNumber - DateOnly.FromDateTime(today.DateTime).DayNumber;

        var clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var text = days switch
        {
            0 => $"today at {clock}",
            1 => $"tomorrow at {clock}",
            -1 => $"yesterday at {clock}",
            >= 2 and <= 6 or <= -2 and >= -6 => $"on {local.ToString("dddd", CultureInfo.InvariantCulture)} at {clock}",
            _ => $"on {local.ToString(local.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture)} at {clock}",
        };

        if (!known)
        {
            text += " UTC";
        }

        if (!standalone)
        {
            return text;
        }

        var bare = text.StartsWith("on ", StringComparison.Ordinal) ? text[3..] : text;
        return char.ToUpperInvariant(bare[0]) + bare[1..];
    }
}
