using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Updates;

/// <summary>The update button in a real browser: one of its two copies shows, and the header stays one line.</summary>
public sealed class UpdateChipLayoutTests(TestDb db, BrowserFixture browser)
    : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    private const string _version = "10.12.103";

    [Theory]
    [InlineData(320, "Update")]
    [InlineData(359, "Update")]
    [InlineData(360, "Update to 10.12.103")]
    [InlineData(390, "Update to 10.12.103")]
    [InlineData(720, "Update to 10.12.103")]
    [InlineData(721, "Update")]
    [InlineData(768, "Update")]
    [InlineData(780, "Update")]
    [InlineData(781, "Update to 10.12.103")]
    [InlineData(1024, "Update to 10.12.103")]
    [InlineData(1280, "Update to 10.12.103")]
    public async Task One_button_shows_and_the_header_stays_one_line(int width, string words)
    {
        await using var session = await OpenAsync(width);
        var page = session.Page;

        // By role: a copy with display:none is not there for a screen reader, and takes no focus.
        var button = page.GetByRole(AriaRole.Link, new() { Name = $"Update to {_version}", Exact = true });
        Assert.Equal(1, await button.CountAsync());
        Assert.Equal(words, await button.InnerTextAsync());
        // Nothing in the bar is on a second line or pushed out: the bar keeps its height.
        Assert.True(await page.EvaluateAsync<bool>(
            """
            () => {
              const bar = document.querySelector('.shell__bar');
              const end = bar.querySelector('.shell__end').getBoundingClientRect();
              return bar.getBoundingClientRect().height <= (innerWidth <= 720 ? 56 : 64)
                && bar.scrollWidth <= bar.clientWidth
                && end.right <= bar.getBoundingClientRect().right
                && document.documentElement.scrollWidth <= document.documentElement.clientWidth;
            }
            """));
    }

    [Theory]
    [InlineData(ReducedMotion.NoPreference, "nav-update-pulse 1")]
    [InlineData(ReducedMotion.Reduce, "none 1")]
    public async Task The_button_pulses_once_unless_motion_is_reduced(ReducedMotion motion, string animation)
    {
        await using var session = await OpenAsync(1280);
        await session.Page.EmulateMediaAsync(new() { ReducedMotion = motion });

        Assert.Equal(animation, await session.Page.Locator(".nav__update:visible").EvaluateAsync<string>(
            "button => getComputedStyle(button).animationName + ' ' + getComputedStyle(button).animationIterationCount"));
    }

    private async Task<BrowserSession> OpenAsync(int width)
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var context = db.NewContext())
        {
            await context.UpdateStates.ExecuteUpdateAsync(set => set.SetProperty(row => row.LatestVersion, _version), ct);
        }

        var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.SetViewportSizeAsync(width, 800);
        await session.Page.GotoAsync("/settings/about");
        return session;
    }
}
