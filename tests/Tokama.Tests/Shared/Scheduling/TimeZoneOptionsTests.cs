using System.Globalization;
using Tokama.Shared.Scheduling;

namespace Tokama.Tests.Shared.Scheduling;

public sealed class TimeZoneOptionsTests
{
    private static readonly DateTimeOffset _winter = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Europe/Amsterdam", "2026-12-21T12:00Z", "Europe", "Amsterdam (UTC+1)")]
    [InlineData("Europe/Amsterdam", "2026-07-01T12:00Z", "Europe", "Amsterdam (UTC+2)")]
    [InlineData("Asia/Kolkata", "2026-12-21T12:00Z", "Asia", "Kolkata (UTC+5:30)")]
    [InlineData("Europe/London", "2026-12-21T12:00Z", "Europe", "London (UTC+0)")]
    [InlineData("America/St_Johns", "2026-12-21T12:00Z", "America", "St Johns (UTC\u22123:30)")]
    [InlineData("America/Argentina/Buenos_Aires", "2026-12-21T12:00Z", "America", "Buenos Aires, Argentina (UTC\u22123)")]
    [InlineData("America/Indiana/Knox", "2026-12-21T12:00Z", "America", "Knox, Indiana (UTC\u22126)")]
    [InlineData("America/North_Dakota/Center", "2026-12-21T12:00Z", "America", "Center, North Dakota (UTC\u22126)")]
    public void A_zone_is_named_by_its_city_and_offset_in_the_group_of_its_region(string id, string now, string group, string text)
    {
        var list = TimeZoneOptions.Build("UTC", DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));

        var option = Assert.Single(list.Groups.Single(g => g.Label == group).Options, o => o.Id == id);
        Assert.Equal(text, option.Text);
    }

    [Fact]
    public void UTC_is_on_top_and_groups_and_cities_are_in_alphabetical_order()
    {
        var list = TimeZoneOptions.Build("UTC", _winter);

        Assert.Equal(new TimeZoneOption("UTC", "UTC", true), list.Top[0]);
        var labels = list.Groups.Select(g => g.Label).ToList();
        Assert.Equal(labels.Order(StringComparer.Ordinal), labels);
        var europe = list.Groups.Single(g => g.Label == "Europe").Options.Select(o => o.Text).ToList();
        Assert.Equal(europe.Order(StringComparer.OrdinalIgnoreCase), europe);
    }

    [Fact]
    public void Only_the_asked_zone_is_selected() =>
        Assert.Equal(["Europe/Amsterdam"], Selected(TimeZoneOptions.Build("Europe/Amsterdam", _winter)));

    [Fact]
    public void An_old_name_is_one_more_option_beside_the_new_one()
    {
        var old = TimeZoneOptions.Build("Asia/Calcutta", _winter);

        var asia = old.Groups.Single(g => g.Label == "Asia").Options;
        Assert.Contains(new TimeZoneOption("Asia/Calcutta", "Calcutta (UTC+5:30)", true), asia);
        Assert.Contains(new TimeZoneOption("Asia/Kolkata", "Kolkata (UTC+5:30)", false), asia);
        Assert.DoesNotContain(All(TimeZoneOptions.Build("Asia/Kolkata", _winter)), o => o.Id == "Asia/Calcutta");
    }

    [Fact]
    public void A_region_that_is_not_listed_gets_its_own_group_in_place()
    {
        var list = TimeZoneOptions.Build("Etc/GMT+5", _winter);

        var labels = list.Groups.Select(g => g.Label).ToList();
        Assert.Equal(["Australia", "Etc", "Europe"], labels.GetRange(labels.IndexOf("Etc") - 1, 3));
        Assert.Equal("Etc/GMT+5", Assert.Single(list.Groups.Single(g => g.Label == "Etc").Options).Id);
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("")]
    public void An_unknown_zone_is_not_offered_and_nothing_is_selected(string zone)
    {
        var list = TimeZoneOptions.Build(zone, _winter);

        Assert.DoesNotContain(All(list), o => o.Id == zone);
        Assert.Empty(Selected(list));
    }

    private static IEnumerable<TimeZoneOption> All(TimeZoneList list) => list.Top.Concat(list.Groups.SelectMany(g => g.Options));

    private static IEnumerable<string> Selected(TimeZoneList list) => All(list).Where(o => o.Selected).Select(o => o.Id);
}
