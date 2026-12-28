using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>Where the reader is after Remove and Undo in a long list: only a browser shows the scrolling.</summary>
public sealed class FeedsScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task Removing_a_feed_far_down_keeps_Undo_and_then_the_row_in_view()
    {
        await SeedManyAsync(db, 60, DateTimeOffset.UnixEpoch);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.SetViewportSizeAsync(390, 844); // the phone, where the tab bar covers the bottom
        await page.GotoAsync("/feeds");
        var buttons = page.Locator(".row button[aria-label^='Remove ']");
        var remove = buttons.Nth(49);
        var label = await remove.GetAttributeAsync("aria-label");
        var below = await buttons.Nth(50).GetAttributeAsync("aria-label");

        await remove.ClickAsync();

        var undo = page.GetByRole(AriaRole.Button, new() { Name = "Undo" });
        await Expect(undo).ToBeInViewportAsync();
        // Not at the top of the page: the reader is where the row was.
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = below, Exact = true })).ToBeInViewportAsync();

        await undo.ClickAsync();

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = label, Exact = true })).ToBeInViewportAsync();
    }
}
