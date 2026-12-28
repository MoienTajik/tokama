using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Updates;

/// <summary>The header with the chip in a real browser, just above the phone breakpoint, where it is tightest.</summary>
public sealed class UpdateChipLayoutTests(TestDb db, BrowserFixture browser)
    : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Theory]
    [InlineData(721, false)]
    [InlineData(780, false)]
    [InlineData(781, true)]
    public async Task A_long_version_does_not_make_the_page_scroll_sideways(int width, bool versionShown)
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var context = db.NewContext())
        {
            await context.UpdateStates.ExecuteUpdateAsync(set => set.SetProperty(row => row.LatestVersion, "10.10.12"), ct);
        }

        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.SetViewportSizeAsync(width, 800);
        await session.Page.GotoAsync("/settings/about");

        // The chip is shown, so this measures a header that has something to show.
        Assert.True(await session.Page.Locator(".nav__update").IsVisibleAsync());
        // The words as drawn: two items in the chip's flex box would put its gap before the colon.
        Assert.Equal(versionShown ? "Update: 10.10.12" : "Update", await session.Page.Locator(".nav__update").InnerTextAsync());
        Assert.Equal("Update: 10.10.12", await session.Page.Locator(".nav__update").GetAttributeAsync("aria-label"));
        Assert.True(await session.Page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
    }
}
