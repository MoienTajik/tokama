using System.Globalization;
using Tokama.Shared.Scheduling;

namespace Tokama.Tests.Shared.Scheduling;

public sealed class TimeTextTests
{
    // zone, now, t, in a sentence, on its own
    [Theory]
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-21T17:00Z", "today at 18:00", "Today at 18:00")]                            // P1
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-22T06:00Z", "tomorrow at 07:00", "Tomorrow at 07:00")]                    // P2
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-20T06:00Z", "yesterday at 07:00", "Yesterday at 07:00")]                  // yesterday
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-23T06:00Z", "on Wednesday at 07:00", "Wednesday at 07:00")]               // P3
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-17T06:00Z", "on Thursday at 07:00", "Thursday at 07:00")]                 // four days back
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-27T06:00Z", "on Sunday at 07:00", "Sunday at 07:00")]                     // 6 days: the last weekday
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-15T06:00Z", "on Tuesday at 07:00", "Tuesday at 07:00")]                   // -6 days: the last weekday back
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "2026-12-14T06:00Z", "on 14 December at 07:00", "14 December at 07:00")]           // -7 days: a date
    [InlineData("Europe/Amsterdam", "2026-12-20T08:00Z", "2026-12-27T07:00Z", "on 27 December at 08:00", "27 December at 08:00")]            // P11, 7 days
    [InlineData("UTC", "2026-12-26T23:45Z", "2027-01-02T23:30Z", "on 2 January 2027 at 23:30", "2 January 2027 at 23:30")]                  // P4, other year
    [InlineData("UTC", "2026-12-27T00:00Z", "2027-01-02T23:30Z", "on Saturday at 23:30", "Saturday at 23:30")]                              // P4, 6 days: no year
    [InlineData("UTC", "2026-12-31T12:00Z", "2027-01-01T07:00Z", "tomorrow at 07:00", "Tomorrow at 07:00")]                                 // P9, no year for tomorrow
    [InlineData("Pacific/Kiritimati", "2026-12-21T12:00Z", "2026-12-21T18:00Z", "today at 08:00", "Today at 08:00")]                        // P6, +14
    [InlineData("Pacific/Pago_Pago", "2026-12-21T12:00Z", "2026-12-21T18:00Z", "today at 07:00", "Today at 07:00")]                         // P6, -11
    [InlineData("Asia/Tokyo", "2026-12-21T12:00Z", "2026-12-21T18:00Z", "tomorrow at 03:00", "Tomorrow at 03:00")]                          // P6, the date moves with the zone
    [InlineData("Europe/Amsterdam", "2026-03-28T12:00Z", "2026-03-29T01:00Z", "tomorrow at 03:00", "Tomorrow at 03:00")]                    // P7, 02:30 does not exist: 03:00
    [InlineData("Europe/Amsterdam", "2026-10-24T12:00Z", "2026-10-25T00:30Z", "tomorrow at 02:30", "Tomorrow at 02:30")]                    // P8, the first 02:30
    public void When_words_the_time_in_the_readers_calendar(string zone, string now, string t, string sentence, string standalone)
    {
        Assert.Equal(sentence, TimeText.When(Utc(t), Utc(now), zone));
        Assert.Equal(standalone, TimeText.When(Utc(t), Utc(now), zone, standalone: true));
    }

    [Theory]
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00:00Z", "2026-12-21T12:00:00Z", "just now", "Just now")]       // the same second
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00:59Z", "2026-12-21T12:00:00Z", "just now", "Just now")]       // 59 s old
    [InlineData("UTC", "2026-12-21T12:01:00Z", "2026-12-21T12:00:00Z", "today at 12:00", "Today at 12:00")]        // 60 s old: no longer just now
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00:00Z", "2026-12-21T12:00:01Z", "today at 13:00", "Today at 13:00")]   // a time ahead is never just now
    public void When_says_just_now_for_a_time_under_a_minute_old(string zone, string now, string t, string sentence, string standalone)
    {
        Assert.Equal(sentence, TimeText.When(Utc(t), Utc(now), zone));
        Assert.Equal(standalone, TimeText.When(Utc(t), Utc(now), zone, standalone: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus")]
    [InlineData("europe/amsterdam")]
    public void When_without_a_valid_zone_uses_UTC_and_says_so(string? zone)   // P12
    {
        var now = Utc("2026-12-21T12:00Z");
        var t = Utc("2026-12-22T07:00Z");

        Assert.Equal("tomorrow at 07:00 UTC", TimeText.When(t, now, zone));
        Assert.Equal("Tomorrow at 07:00 UTC", TimeText.When(t, now, zone, standalone: true));
    }

    private static DateTimeOffset Utc(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    // now is Monday 18:00 in Amsterdam unless a row says otherwise
    [Theory]
    [InlineData("2026-12-21T17:00:30Z", "in 1 minute")]       // W1
    [InlineData("2026-12-21T17:01Z", "in 1 minute")]          // W2
    [InlineData("2026-12-21T17:40Z", "in 40 minutes")]        // W3
    [InlineData("2026-12-21T17:59Z", "in 59 minutes")]        // W4
    [InlineData("2026-12-21T17:59:30Z", "in 1 hour")]         // W5
    [InlineData("2026-12-21T18:00Z", "in 1 hour")]            // W6
    [InlineData("2026-12-21T18:29Z", "in 1 hour")]            // W7
    [InlineData("2026-12-21T18:30Z", "in 2 hours")]           // W8
    [InlineData("2026-12-22T06:00Z", "in 13 hours")]          // W9
    [InlineData("2026-12-22T16:59Z", "in 24 hours")]          // W10
    [InlineData("2026-12-22T17:00Z", "in 1 day")]             // W11
    [InlineData("2026-12-23T05:00Z", "in 2 days")]            // W12
    [InlineData("2026-12-27T07:00Z", "in 6 days")]            // W13
    [InlineData("2026-12-21T17:00Z", null)]                   // W14: at the due time
    [InlineData("2026-12-21T15:00Z", null)]                   // W15: past
    public void In_rounds_minutes_up_hours_to_the_nearest_and_counts_calendar_days(string due, string? expected) =>
        Assert.Equal(expected, TimeText.In(Utc(due), Utc("2026-12-21T17:00Z"), "Europe/Amsterdam"));

    [Theory]
    [InlineData("2026-03-28T06:00Z", "2026-03-29T05:00Z", "in 23 hours")]   // W16: spring forward
    [InlineData("2026-10-24T05:00Z", "2026-10-25T06:00Z", "in 1 day")]      // W17: 25 hours, next calendar day
    [InlineData("2026-12-21T22:30Z", "2026-12-22T23:30Z", "in 2 days")]     // W18: 25 hours over two midnights
    [InlineData("2026-12-20T08:00Z", "2026-12-27T07:00Z", "in 7 days")]     // P11: a week ahead
    public void In_follows_the_calendar_across_zone_changes(string now, string due, string expected) =>
        Assert.Equal(expected, TimeText.In(Utc(due), Utc(now), "Europe/Amsterdam"));
}
