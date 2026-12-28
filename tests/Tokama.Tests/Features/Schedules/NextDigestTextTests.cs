using System.Globalization;
using Tokama.Features.Schedules;

namespace Tokama.Tests.Features.Schedules;

public sealed class NextDigestTextTests
{
    private const string _amsterdam = "Europe/Amsterdam";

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
        Assert.Equal(expected, NextDigestText.In(Utc(due), Utc("2026-12-21T17:00Z"), _amsterdam));

    [Theory]
    [InlineData("2026-03-28T06:00Z", "2026-03-29T05:00Z", "in 23 hours")]   // W16: spring forward
    [InlineData("2026-10-24T05:00Z", "2026-10-25T06:00Z", "in 1 day")]      // W17: 25 hours, next calendar day
    [InlineData("2026-12-21T22:30Z", "2026-12-22T23:30Z", "in 2 days")]     // W18: 25 hours over two midnights
    [InlineData("2026-12-20T08:00Z", "2026-12-27T07:00Z", "in 7 days")]     // P11: a week ahead
    public void In_follows_the_calendar_across_zone_changes(string now, string due, string expected) =>
        Assert.Equal(expected, NextDigestText.In(Utc(due), Utc(now), _amsterdam));

    [Fact]
    public void On_the_night_the_clocks_go_back_a_time_later_the_same_day_reads_hours_beside_Today()
    {
        var now = Utc("2026-10-24T22:10Z");   // Sunday 00:10 in Amsterdam, a 25-hour day
        var due = Utc("2026-10-25T22:10Z");   // Sunday 23:10

        Assert.Equal("Today at 23:10", NextDigestText.Box(due, now, _amsterdam));
        Assert.Equal("in 24 hours", NextDigestText.In(due, now, _amsterdam));
    }

    [Fact]
    public void A_due_time_that_has_come_reads_Due_now()   // P10
    {
        var now = Utc("2026-12-21T12:00Z");

        Assert.Equal("Due now", NextDigestText.Box(now, now, _amsterdam));
        Assert.Equal("Due now", NextDigestText.Box(now.AddDays(-3), now, _amsterdam));
        Assert.Equal("due now", NextDigestText.Sentence(now, now, _amsterdam));
        Assert.Equal("due now", NextDigestText.Sentence(now.AddDays(-3), now, _amsterdam));
    }

    [Fact]
    public void A_future_time_uses_the_shared_wording()
    {
        var now = Utc("2026-12-21T12:00Z");
        var due = Utc("2026-12-22T06:00Z");

        Assert.Equal("Tomorrow at 07:00", NextDigestText.Box(due, now, _amsterdam));
        Assert.Equal("tomorrow at 07:00", NextDigestText.Sentence(due, now, _amsterdam));
        Assert.Equal("Tomorrow at 07:00, once you save", NextDigestText.Unsaved(due, now, _amsterdam));
    }

    private static DateTimeOffset Utc(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
