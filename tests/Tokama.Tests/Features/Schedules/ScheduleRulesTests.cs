using Tokama.Features.Schedules;

namespace Tokama.Tests.Features.Schedules;

public sealed class ScheduleRulesTests
{
    private const string _amsterdam = "Europe/Amsterdam";
    private static readonly int[] _all = [1, 2, 3, 4, 5, 6, 7];

    [Fact]
    public void A_good_form_is_stored_in_order_without_duplicates()   // R1, R13, R14
    {
        var check = ScheduleRules.Check([7, 1, 1], ["18:00", "07:00"], " europe/amsterdam ");

        Assert.True(check.Ok);
        Assert.Equal(_amsterdam, check.Values!.TimeZone);
        Assert.Equal([1, 7], check.Values.Days);
        Assert.Equal([new TimeOnly(7, 0), new TimeOnly(18, 0)], check.Values.Times);
    }

    [Fact]
    public void Seconds_of_zero_are_dropped()   // R11
    {
        var check = ScheduleRules.Check(_all, ["07:00:00"], _amsterdam);

        Assert.Equal([new TimeOnly(7, 0)], check.Values!.Times);
    }

    [Fact]
    public void No_days_is_refused()   // R2
    {
        var check = ScheduleRules.Check([], ["07:00"], _amsterdam);

        Assert.Equal("Pick at least one day.", check.DaysError);
        Assert.Null(check.TimesError);
        Assert.Null(check.TimeZoneError);
        Assert.Null(check.Values);
    }

    [Fact]
    public void No_times_is_refused()
    {
        Assert.Equal("Add at least one time.", ScheduleRules.Check(_all, [], _amsterdam).TimesError);
    }

    [Theory]
    [InlineData("07:00,11:00,15:00,19:00,23:00", "Up to 4 times a day.")]          // R3: only the count is reported
    [InlineData("07:00,12:00,18:00,22:00", null)]                                   // R4
    [InlineData("07:00,07:30", "07:00 and 07:30 are less than an hour apart.")]    // R5
    [InlineData("07:00,08:00", null)]                                               // R6
    [InlineData("23:30,00:15", "23:30 and 00:15 are less than an hour apart.")]    // R7: around the clock
    [InlineData("23:00,00:00", null)]                                               // R8
    [InlineData("07:00,07:00", "07:00 and 07:00 are less than an hour apart.")]    // R9
    [InlineData("07:00,12:00,12:30", "12:00 and 12:30 are less than an hour apart.")]   // the first failing pair
    public void Times_have_a_cap_and_a_gap(string times, string? error) =>
        Assert.Equal(error, ScheduleRules.Check(_all, times.Split(','), _amsterdam).TimesError);

    [Fact]
    public void Both_times_of_the_failing_pair_are_marked()
    {
        var check = ScheduleRules.Check(_all, ["07:00", "12:00", "07:30"], _amsterdam);

        Assert.Equal([0, 2], check.InvalidTimeIndexes.Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("7:00")]
    [InlineData("25:00")]
    [InlineData("07:60")]
    [InlineData("07:00:30")]
    [InlineData("noon")]
    [InlineData(null)]
    public void An_unreadable_time_is_marked(string? bad)   // R10
    {
        var check = ScheduleRules.Check(_all, [bad, "18:00"], _amsterdam);

        Assert.Equal("Enter a time, or remove this one.", check.TimesError);
        Assert.Equal([0], check.InvalidTimeIndexes);
    }

    [Theory]
    [InlineData("Amsterdam")]
    [InlineData("")]
    [InlineData(null)]
    public void A_time_zone_that_is_not_in_the_list_is_refused(string? zone) =>   // R12
        Assert.Equal("Pick a time zone from the list.", ScheduleRules.Check(_all, ["07:00"], zone).TimeZoneError);

    [Fact]
    public void Every_field_reports_at_once()   // R15
    {
        var check = ScheduleRules.Check([], ["07:00", "07:30"], "x");

        Assert.Equal("Pick at least one day.", check.DaysError);
        Assert.Equal("07:00 and 07:30 are less than an hour apart.", check.TimesError);
        Assert.Equal("Pick a time zone from the list.", check.TimeZoneError);
    }
}
