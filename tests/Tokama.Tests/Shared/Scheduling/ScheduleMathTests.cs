using System.Globalization;
using Tokama.Shared.Scheduling;

namespace Tokama.Tests.Shared.Scheduling;

/// <summary>
/// The expected instants come from Python's <c>zoneinfo</c> with the same rules (earlier instant in an overlap, first
/// instant after a gap). If NodaTime disagrees on a row, report the row; do not change it.
/// </summary>
public sealed class ScheduleMathTests
{
    private const string _daily = "1234567";
    private const string _weekdays = "12345";

    [Theory]
    [InlineData("Europe/Amsterdam", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-22T06:00Z")]               // M1 next day
    [InlineData("Europe/Amsterdam", _daily, "02:30", "2026-03-28T11:00Z", "2026-03-29T01:00Z")]               // M2 spring gap -> 03:00 CEST
    [InlineData("Europe/Amsterdam", _daily, "02:30", "2026-03-29T01:00Z", "2026-03-30T00:30Z")]               // M3 day after the gap
    [InlineData("Europe/Amsterdam", _daily, "02:30", "2026-10-24T10:00Z", "2026-10-25T00:30Z")]               // M4 fall overlap -> earlier
    [InlineData("Europe/Amsterdam", _daily, "02:30", "2026-10-25T00:30Z", "2026-10-26T01:30Z")]               // M5 no second 02:30
    [InlineData("Europe/Amsterdam", _daily, "02:30", "2026-10-25T01:45Z", "2026-10-26T01:30Z")]               // M6 after both
    [InlineData("Europe/Amsterdam", _daily, "02:00,03:00", "2026-03-28T23:00Z", "2026-03-29T01:00Z")]         // M7 both -> 03:00
    [InlineData("Europe/Amsterdam", _daily, "02:00,03:00", "2026-03-29T01:00Z", "2026-03-30T00:00Z")]         // M8 collapsed slot once
    [InlineData("Europe/Amsterdam", _daily, "07:00", "2026-03-28T06:00Z", "2026-03-29T05:00Z")]               // M9 23 h later
    [InlineData("America/New_York", _daily, "02:30", "2026-03-07T17:00Z", "2026-03-08T07:00Z")]               // M10 gap -> 03:00 EDT
    [InlineData("America/New_York", _daily, "01:30", "2026-10-31T16:00Z", "2026-11-01T05:30Z")]               // M11 overlap -> EDT
    [InlineData("America/New_York", _daily, "01:30", "2026-11-01T05:30Z", "2026-11-02T06:30Z")]               // M12 no second run
    [InlineData("Australia/Lord_Howe", _daily, "02:15", "2026-10-03T01:30Z", "2026-10-03T15:30Z")]            // M13 30-min gap -> 02:30 +11
    [InlineData("Australia/Lord_Howe", _daily, "01:45", "2026-04-04T01:00Z", "2026-04-04T14:45Z")]            // M14 30-min overlap -> +11
    [InlineData("Australia/Lord_Howe", _daily, "01:45", "2026-04-04T14:45Z", "2026-04-05T15:15Z")]            // M15 no second run
    [InlineData("Asia/Kathmandu", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-22T01:15Z")]                 // M16 +05:45
    [InlineData("Asia/Kolkata", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-22T01:30Z")]                   // M17 +05:30
    [InlineData("Australia/Adelaide", _daily, "02:30", "2026-10-03T02:30Z", "2026-10-03T16:30Z")]             // M18 southern gap, half-hour zone
    [InlineData("Australia/Adelaide", _daily, "02:30", "2026-04-04T01:30Z", "2026-04-04T16:00Z")]             // M19 southern overlap -> +10:30
    [InlineData("America/St_Johns", _daily, "02:30", "2026-03-07T15:30Z", "2026-03-08T05:30Z")]               // M20 -03:30 gap
    [InlineData("America/Santiago", _daily, "00:30", "2026-09-05T16:00Z", "2026-09-06T04:00Z")]               // M21 gap at midnight -> 01:00
    [InlineData("Pacific/Apia", "1", "07:00", "2026-12-21T12:00Z", "2026-12-27T18:00Z")]                      // M22 +13: local Monday is Sunday in UTC
    [InlineData("Pacific/Apia", _daily, "07:00", "2011-12-29T17:00Z", "2011-12-30T10:00Z")]                   // M23 skipped 30 Dec 2011 -> 31 Dec 00:00 +14
    [InlineData("Pacific/Apia", _daily, "07:00", "2011-12-30T10:00Z", "2011-12-30T17:00Z")]                   // M24 then 31 Dec 07:00
    [InlineData("Pacific/Kiritimati", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-21T17:00Z")]             // M25 +14
    [InlineData("Pacific/Pago_Pago", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-21T18:00Z")]              // M26 -11
    [InlineData("Europe/Amsterdam", "7", "08:00", "2026-12-20T08:00Z", "2026-12-27T07:00Z")]                  // M27 Sunday after the time -> next week
    [InlineData("Europe/Amsterdam", "7", "08:00", "2026-12-20T06:59Z", "2026-12-20T07:00Z")]                  // M28 Sunday before the time
    [InlineData("Europe/Amsterdam", _weekdays, "07:00,18:00", "2026-12-21T11:00Z", "2026-12-21T17:00Z")]      // M29 later today
    [InlineData("Europe/Amsterdam", _weekdays, "07:00,18:00", "2026-12-25T17:00Z", "2026-12-28T06:00Z")]      // M30 Friday's last -> Monday
    [InlineData("Europe/Amsterdam", _daily, "07:00", "2026-12-22T06:00Z", "2026-12-23T06:00Z")]               // M31 equal to a slot -> strictly after
    [InlineData("Europe/Amsterdam", _daily, "07:00", "2026-12-22T05:59:59.9999999Z", "2026-12-22T06:00Z")]    // M32 one tick before
    [InlineData("Europe/Amsterdam", _weekdays, "18:00,07:00", "2026-12-21T11:00Z", "2026-12-21T17:00Z")]      // M33 unsorted input
    [InlineData("UTC", "6", "23:30", "2026-12-27T00:00Z", "2027-01-02T23:30Z")]                               // M34 new year
    [InlineData("Europe/Amsterdam", _daily, "00:00", "2026-12-21T22:30Z", "2026-12-21T23:00Z")]               // M35 midnight
    [InlineData("America/New_York", _daily, "07:00", "2026-12-21T12:00Z", "2026-12-22T12:00Z")]               // M36 `after` is 07:00 local
    public void NextDue_resolves_the_slot(string zone, string days, string times, string after, string expected)
    {
        var due = ScheduleMath.NextDue(zone, Days(days), Times(times), Utc(after));

        Assert.Equal(Utc(expected), due);
        Assert.Equal(TimeSpan.Zero, due.Offset);
    }

    [Fact]
    public void NextDue_rejects_input_that_cannot_make_a_schedule()
    {
        var after = Utc("2026-12-21T12:00Z");
        var seven = Times("07:00");

        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("Mars/Olympus", Days(_daily), seven, after));
        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("europe/amsterdam", Days(_daily), seven, after));
        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("UTC", [], seven, after));
        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("UTC", [0], seven, after));
        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("UTC", [8], seven, after));
        Assert.Throws<ArgumentException>(() => ScheduleMath.NextDue("UTC", Days(_daily), [], after));
    }

    /// <summary>Around every kind of zone change, the answer is later than the question, within a day, exactly a slot or a change, and stable.</summary>
    [Theory]
    [InlineData("Europe/Amsterdam")]
    [InlineData("America/New_York")]
    [InlineData("Australia/Lord_Howe")]
    [InlineData("America/Santiago")]
    [InlineData("Asia/Kathmandu")]
    [InlineData("Pacific/Apia")]
    public void NextDue_sweep_over_a_year_holds_its_invariants(string zone)
    {
        var days = Days(_daily);
        var times = Times("00:30,02:30,23:30");
        var start = Utc("2026-01-01T00:00Z");
        var end = Utc("2027-01-01T00:00Z");

        for (var after = start; after < end; after = after.AddMinutes(37))
        {
            var due = ScheduleMath.NextDue(zone, days, times, after);

            Assert.True(due > after, $"{zone} after {after:O}: {due:O} is not later");
            Assert.True(due - after <= TimeSpan.FromHours(25), $"{zone} after {after:O}: {due:O} is more than 25 h later");
            Assert.Equal(TimeSpan.Zero, due.Offset);

            var local = ScheduleMath.ToLocal(zone, due);
            var isSlot = times.Contains(TimeOnly.FromTimeSpan(local.TimeOfDay));
            var isChange = ScheduleMath.ToLocal(zone, due.AddTicks(-1)).Offset != local.Offset;
            Assert.True(isSlot || isChange, $"{zone} after {after:O}: {due:O} is neither a configured time nor a zone change");

            Assert.Equal(due, ScheduleMath.NextDue(zone, days, times, due.AddTicks(-1)));
        }
    }

    [Theory]
    [InlineData("Europe/Amsterdam", "Europe/Amsterdam")]
    [InlineData(" europe/amsterdam ", "Europe/Amsterdam")]
    [InlineData("Asia/Calcutta", "Asia/Calcutta")]
    [InlineData("UTC", "UTC")]
    [InlineData("Amsterdam", null)]
    [InlineData("Mars/Olympus", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeTimeZone_returns_the_tzdb_spelling_or_null(string? input, string? expected) =>
        Assert.Equal(expected, ScheduleMath.NormalizeTimeZone(input));

    [Fact]
    public void NormalizeTimeZone_refuses_65_characters() =>
        Assert.Null(ScheduleMath.NormalizeTimeZone(new string('a', 65)));

    [Fact]
    public void TimeZoneIds_lists_the_places_once_each_in_ordinal_order()
    {
        var ids = ScheduleMath.TimeZoneIds;

        Assert.Contains("Europe/Amsterdam", ids);
        Assert.Contains("Asia/Kathmandu", ids);
        Assert.Contains("Australia/Lord_Howe", ids);
        Assert.Contains("UTC", ids);
        Assert.Equal(ids.Distinct(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.All(ids, id => Assert.True(ScheduleMath.IsValidTimeZone(id), id));
    }

    [Fact]
    public void ToLocal_keeps_the_instant_and_carries_the_zone_offset()
    {
        var local = ScheduleMath.ToLocal("Asia/Kathmandu", Utc("2026-12-21T12:00Z"));

        Assert.Equal(Utc("2026-12-21T12:00Z"), local);
        Assert.Equal(new TimeSpan(5, 45, 0), local.Offset);
    }

    private static int[] Days(string digits) => [.. digits.Select(c => c - '0')];

    private static TimeOnly[] Times(string list) =>
        [.. list.Split(',').Select(t => TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture))];

    private static DateTimeOffset Utc(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
