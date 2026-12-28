using Tokama.Features.Fetching;

namespace Tokama.Tests.Features.Fetching;

public sealed class FetchScheduleTests
{
    private static readonly DateTimeOffset _t = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    // Dates newest first, `gap` apart, `count` of them.
    private static List<DateTimeOffset> Dates(TimeSpan gap, int count) => [.. Enumerable.Range(0, count).Select(i => _t - (gap * i))];

    [Fact]
    public void Back_off_doubles_from_1_hour_to_24_hours()
    {
        Assert.Equal(
            [1, 2, 4, 8, 16, 24, 24, 24, 24, 24, 24, 24],
            Enumerable.Range(1, 12).Select(n => FetchSchedule.Backoff(n, null, default).TotalHours));
    }

    [Theory]
    [InlineData(1, 7200, 2)] // a longer Retry-After wins
    [InlineData(1, 259_200, 24)] // 3 days is capped at 24 hours
    [InlineData(1, 60, 1)] // 1 minute is below the back-off
    [InlineData(4, 7200, 8)] // the back-off is already longer
    public void Retry_after_wins_only_when_it_is_longer_and_never_beyond_24_hours(int errors, int retryAfterSeconds, double expectedHours) =>
        Assert.Equal(expectedHours, FetchSchedule.Backoff(errors, TimeSpan.FromSeconds(retryAfterSeconds), default).TotalHours);

    [Fact]
    public void A_feed_is_failing_from_the_tenth_error()
    {
        Assert.False(FetchSchedule.IsFailing(9));
        Assert.True(FetchSchedule.IsFailing(10));
    }

    [Theory]
    [InlineData(30, 10, 30)] // the median gap
    [InlineData(5, 10, 15)] // below the floor
    [InlineData(4320, 10, 120)] // a feed's own rhythm never makes it wait longer than 2 hours
    public void The_interval_is_the_median_gap_within_15_minutes_and_2_hours(int gapMinutes, int count, int expectedMinutes) =>
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), FetchSchedule.Interval(Dates(TimeSpan.FromMinutes(gapMinutes), count), null, null, default));

    [Fact]
    public void A_new_or_flat_feed_gets_one_hour()
    {
        Assert.Equal(TimeSpan.FromHours(1), FetchSchedule.Interval([], null, null, default));
        Assert.Equal(TimeSpan.FromHours(1), FetchSchedule.Interval([_t], null, null, default));
        Assert.Equal(TimeSpan.FromHours(1), FetchSchedule.Interval([_t, _t, _t], null, null, default)); // zero gaps do not count
    }

    [Fact]
    public void An_even_number_of_gaps_gives_the_mean_of_the_middle_two()
    {
        // gaps: 20, 40 minutes (3 dates)
        var dates = new List<DateTimeOffset> { _t, _t.AddMinutes(-20), _t.AddMinutes(-60) };

        Assert.Equal(TimeSpan.FromMinutes(30), FetchSchedule.Interval(dates, null, null, default));
    }

    [Fact]
    public void Max_age_and_retry_after_raise_the_interval_but_never_lower_it()
    {
        var halfHour = Dates(TimeSpan.FromMinutes(30), 10);

        Assert.Equal(TimeSpan.FromHours(2), FetchSchedule.Interval(halfHour, TimeSpan.FromHours(2), null, default));
        Assert.Equal(TimeSpan.FromHours(3), FetchSchedule.Interval(halfHour, TimeSpan.FromHours(2), TimeSpan.FromHours(3), default));
        Assert.Equal(TimeSpan.FromMinutes(15), FetchSchedule.Interval(Dates(TimeSpan.FromMinutes(1), 10), TimeSpan.FromSeconds(60), null, default));
    }

    [Theory]
    [InlineData(1, 60, 3600)] // 200 s is under the feed's own hour
    [InlineData(5, 60, 3600)]
    [InlineData(30, 60, 6000)]
    [InlineData(600, 60, 86_400)] // never more than 24 hours
    [InlineData(5, 15, 1000)]
    public void A_feed_is_not_due_again_sooner_than_200_times_what_it_took(int tookSeconds, int gapMinutes, int expectedSeconds)
    {
        var took = TimeSpan.FromSeconds(tookSeconds);

        Assert.Equal(
            TimeSpan.FromSeconds(expectedSeconds),
            FetchSchedule.Interval(Dates(TimeSpan.FromMinutes(gapMinutes), 10), null, null, took));
        // The first back-off is one hour, whatever the feed's own interval.
        Assert.Equal(
            TimeSpan.FromSeconds(Math.Clamp(tookSeconds * 200, 3600, 86_400)), FetchSchedule.Backoff(1, null, took));
    }

    [Theory]
    [InlineData(21_600, 0, 0, 360)] // max-age of 6 hours
    [InlineData(0, 108_000, 0, 1440)] // Retry-After of 30 hours is capped at 24
    [InlineData(0, 0, 30, 120)] // 200 times 30 seconds is under 2 hours
    [InlineData(0, 0, 45, 150)]
    public void A_quiet_feed_waits_longer_than_2_hours_only_for_its_server(
        int maxAgeSeconds, int retryAfterSeconds, int tookSeconds, int expectedMinutes) =>
        Assert.Equal(
            TimeSpan.FromMinutes(expectedMinutes),
            FetchSchedule.Interval(
                Dates(TimeSpan.FromDays(3), 10), TimeSpan.FromSeconds(maxAgeSeconds),
                TimeSpan.FromSeconds(retryAfterSeconds), TimeSpan.FromSeconds(tookSeconds)));

    public static TheoryData<string, string?, string?> Targets() => new()
    {
        { "http://a.example/f", "http://b.example/f", "http://b.example/f" }, // a plain move
        { "https://a.example/f", "https://B.example:443/f#x", "https://b.example/f" }, // canonical form
        { "https://a.example/f", "http://b.example/f", null }, // never moved off TLS
        { "http://a.example/f", "https://b.example/f", "https://b.example/f" }, // upgrading is fine
        { "https://a.example/f", "https://a.example/f", null }, // the address it has
        { "https://a.example/f", null, null },
        { "https://a.example/f", "https://b.example/" + new string('x', 2040), null }, // longer than 2,048 characters
        { "https://a.example/f", "ftp://b.example/f", null },
        { "https://a.example/f", "https://u:p@b.example/f", null },
    };

    [Theory]
    [MemberData(nameof(Targets))]
    public void A_permanent_redirect_target_is_used_only_when_safe(string current, string? permanent, string? expected) =>
        Assert.Equal(expected, FetchSchedule.PermanentTarget(current, permanent is null ? null : new Uri(permanent)));

    [Theory]
    [InlineData("https://a.example/f", "https://a.example/g", true)]
    [InlineData("http://a.example/f", "https://a.example/f", true)]
    [InlineData("https://A.example/f", "https://a.example/g", true)]
    [InlineData("https://a.example/f", "https://b.example/f", false)]
    [InlineData("https://a.example/f", "https://www.a.example/f", false)]
    [InlineData("http://a.example:8080/f", "http://a.example:8081/f", false)]
    [InlineData("http://a.example:8080/f", "https://a.example/f", false)]
    public void A_row_is_renamed_only_within_one_host_and_port(string current, string target, bool expected) =>
        Assert.Equal(expected, FetchSchedule.SameHostAndPort(current, target));
}
