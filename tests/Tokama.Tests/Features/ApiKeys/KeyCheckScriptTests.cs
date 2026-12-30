using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.ApiKeys;

/// <summary>The busy button of the key form, in a real browser: <c>features/apikeys/key-check.js</c>.</summary>
public sealed class KeyCheckScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task The_button_is_busy_while_the_check_runs_sends_once_and_unlocks_again()
    {
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        var posts = 0;
        // Answered in the browser with "no content", so no provider is asked and the page stays, as after Stop or Esc.
        await page.RouteAsync(url => url.Contains("handler=Save", StringComparison.Ordinal), route =>
        {
            Interlocked.Increment(ref posts);
            return route.FulfillAsync(new() { Status = 204 });
        });
        await page.Clock.InstallAsync();
        await page.GotoAsync("/settings/api-key");
        var input = page.Locator("input[name=key]");
        var button = page.Locator("button[data-busy]");
        await input.FillAsync("sk-ant-test-key-000000000000");

        await button.ClickAsync();

        await Expect(button).ToBeDisabledAsync();
        await Expect(button).ToHaveAttributeAsync("aria-busy", "true");
        await Expect(button).ToHaveTextAsync("Checking with Anthropic…");
        await Expect(input).ToHaveJSPropertyAsync("readOnly", true);
        await input.PressAsync("Enter");
        await button.ClickAsync(new() { Force = true });

        // Nothing tells the page that the request ended, so it unlocks by itself.
        await page.Clock.RunForAsync(20_000);

        await Expect(button).ToBeEnabledAsync();
        await Expect(button).ToHaveTextAsync("Check and save");
        await Expect(input).ToHaveJSPropertyAsync("readOnly", false);
        Assert.Equal(1, posts);
    }
}
