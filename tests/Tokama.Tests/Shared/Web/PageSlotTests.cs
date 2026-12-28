using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;
using Tokama.Tests.SlotMisuse;

namespace Tokama.Tests.Shared.Web;

public sealed class PageSlotTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _notFoundText = "<h1 class=\"display\">Page not found</h1>";

    [Fact]
    public async Task Enabled_feature_renders_its_slot_components_in_registration_order()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.GetAsync("/no-such-page", TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(_notFoundText, html, StringComparison.Ordinal);
        var b = html.IndexOf("probe-slot-b", StringComparison.Ordinal);
        var a = html.IndexOf("probe-slot-a", StringComparison.Ordinal);
        Assert.True(b >= 0);
        Assert.True(a > b);
        Assert.True(a < html.IndexOf(_notFoundText, StringComparison.Ordinal));
        Assert.True(b > html.IndexOf("</header>", StringComparison.Ordinal));
        Assert.True(a < html.IndexOf("<main", StringComparison.Ordinal));
        Assert.DoesNotContain("<tk-slot", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_slot_component_runs_for_a_signed_out_request_only_when_it_asks_to()
    {
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString,
            null,
            new SlotMisuseFeature(ctx =>
            {
                ctx.AddSlot<ProbeSlotAViewComponent>(PageSlots.LayoutBanner);
                ctx.AddSlot<ProbeSlotBViewComponent>(PageSlots.LayoutBanner, signedOutToo: true);
            }));
        using var owner = TestHosts.Client(app, signedIn: true);
        using var stranger = TestHosts.Client(app);

        var theirs = await (await owner.GetAsync("/no-such-page", TestContext.Current.CancellationToken))
            .Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var signedOut = await (await stranger.GetAsync("/no-such-page", TestContext.Current.CancellationToken))
            .Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("probe-slot-a", theirs, StringComparison.Ordinal);
        Assert.Contains("probe-slot-b", theirs, StringComparison.Ordinal);
        Assert.DoesNotContain("probe-slot-a", signedOut, StringComparison.Ordinal);
        Assert.Contains("probe-slot-b", signedOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disabled_feature_leaves_its_slot_empty()
    {
        var settings = new Dictionary<string, string?> { ["Probe:Enabled"] = "false" };
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, settings, new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.GetAsync("/no-such-page", TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("probe-slot", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<tk-slot", html, StringComparison.Ordinal);
        Assert.Empty(app.Services.GetRequiredService<PageSlotRegistry>().ComponentsFor(PageSlots.LayoutBanner));
    }

    [Theory]
    [InlineData("unknown-slot", "no.such.slot")]
    [InlineData("registered-twice", "more than once")]
    public async Task Invalid_slot_registration_stops_startup(string misuse, string expectedMessage)
    {
        var feature = new SlotMisuseFeature(misuse == "unknown-slot"
            ? ctx => ctx.AddSlot<ProbeSlotAViewComponent>("no.such.slot")
            : ctx =>
            {
                ctx.AddSlot<ProbeSlotAViewComponent>(PageSlots.FeedsTop);
                ctx.AddSlot<ProbeSlotAViewComponent>(PageSlots.FeedsTop);
            });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestHosts.StartWebAsync(db.ConnectionString, null, feature));

        Assert.Contains(expectedMessage, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failing_slot_component_is_skipped_and_the_page_still_renders()
    {
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString,
            null,
            new SlotMisuseFeature(ctx => ctx.AddSlot<ProbeSlotThrowsViewComponent>(PageSlots.LayoutBanner)),
            new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.GetAsync("/no-such-page", TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(_notFoundText, html, StringComparison.Ordinal);
        var b = html.IndexOf("probe-slot-b", StringComparison.Ordinal);
        var a = html.IndexOf("probe-slot-a", StringComparison.Ordinal);
        Assert.True(b >= 0);
        Assert.True(a > b);
        Assert.DoesNotContain("probe slot failure", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<tk-slot", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Slots_render_nothing_on_a_500_response()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.PostAsync("/probe/throw", new StringContent(""), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Something went wrong", html, StringComparison.Ordinal);
        Assert.DoesNotContain("probe-slot", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<tk-slot", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Slot_registration_after_features_registered_is_refused()
    {
        FeatureContext? captured = null;
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString, null, new SlotMisuseFeature(ctx => captured = ctx));

        var ex = Assert.Throws<InvalidOperationException>(
            () => captured!.AddSlot<ProbeSlotAViewComponent>(PageSlots.LayoutBanner));

        Assert.Contains("read-only", ex.Message, StringComparison.Ordinal);
    }
}
