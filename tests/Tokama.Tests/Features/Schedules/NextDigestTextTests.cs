using System.Globalization;
using Tokama.Features.Schedules;
using Tokama.Shared.Scheduling;

namespace Tokama.Tests.Features.Schedules;

public sealed class NextDigestTextTests
{
    private const string _amsterdam = "Europe/Amsterdam";

    [Fact]
    public void On_the_night_the_clocks_go_back_a_time_later_the_same_day_reads_hours_beside_Today()
    {
        var now = Utc("2026-10-24T22:10Z");   // Sunday 00:10 in Amsterdam, a 25-hour day
        var due = Utc("2026-10-25T22:10Z");   // Sunday 23:10

        Assert.Equal("Today at 23:10", NextDigestText.Box(due, now, _amsterdam));
        Assert.Equal("in 24 hours", TimeText.In(due, now, _amsterdam));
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
        Assert.Equal("Next digest: tomorrow at 07:00, once you save.", NextDigestText.Unsaved(due, now, _amsterdam));
    }

    private static DateTimeOffset Utc(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
