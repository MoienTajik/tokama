using System.Net;
using Tokama.Features.Feeds;
using Tokama.Shared.Web.Slots;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;
using Tokama.Tests.SlotMisuse;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>The <c>feeds.top</c> slot is between the add box and the list, and in the first run above the box.</summary>
public sealed class FeedsSlotTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private async Task<string> GetAsync(bool withProbe, bool follows)
    {
        var features = withProbe
            ? new Tokama.Shared.Hosting.IFeature[]
            {
                new FeedsFeature(),
                new SlotMisuseFeature(c => c.AddSlot<ProbeSlotAViewComponent>(PageSlots.FeedsTop)),
            }
            : [new FeedsFeature()];
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, features);
        if (follows)
        {
            await SeedSubscriptionAsync(db, await SeedFeedAsync(db, $"https://slot-{Guid.NewGuid():N}.example/feed", _now, "Followed"), _now);
        }

        using var client = TestHosts.Client(app, signedIn: true);
        var response = await client.GetAsync("/feeds", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyAsync(response);
    }

    [Fact]
    public async Task With_feeds_the_slot_is_between_the_add_box_and_the_list()
    {
        var html = await GetAsync(withProbe: true, follows: true);

        var add = html.IndexOf("Add feed", StringComparison.Ordinal);
        var probe = html.IndexOf("probe-slot-a", StringComparison.Ordinal);
        Assert.True(add >= 0 && probe > add);
        Assert.True(probe < html.IndexOf("Your feeds", StringComparison.Ordinal));
    }

    [Fact]
    public async Task In_the_first_run_the_slot_is_above_the_add_box()
    {
        var html = await GetAsync(withProbe: true, follows: false);

        var add = html.IndexOf("Add feed", StringComparison.Ordinal);
        var probe = html.IndexOf("probe-slot-a", StringComparison.Ordinal);
        Assert.True(probe >= 0 && probe < add);
        Assert.True(probe > html.IndexOf("Which sites do you", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_component_the_page_renders_with_no_slot_markup(bool follows)
    {
        var html = await GetAsync(withProbe: false, follows);

        Assert.DoesNotContain("<tk-slot", html, StringComparison.Ordinal);
        Assert.DoesNotContain("probe-slot", html, StringComparison.Ordinal);
    }
}
