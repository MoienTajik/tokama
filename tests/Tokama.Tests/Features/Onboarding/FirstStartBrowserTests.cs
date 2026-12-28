using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Playwright;
using Tokama.Tests.Features.ApiKeys;
using Tokama.Tests.Features.Tags;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Onboarding;

/// <summary>
/// The whole first start in a real browser, from a new installation to "You’re set", over plain http on a name that is
/// not localhost, as on a home network. Only the AI provider is made up.
/// </summary>
public sealed class FirstStartBrowserTests(DatabaseFixture databases, BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task Each_step_can_wait_and_the_strip_leads_to_the_end()
    {
        await using var db = new TestDb(databases);
        await db.InitializeAsync();
        await using (var context = db.NewContext())
        {
            await TestAccount.ClearAsync(context);
        }

        var provider = new RecordedHttpHandler(ApiKeyWebHarness.FixtureDirectory, [StubStep.Respond("keycheck-ok")]);
        // Noon of the next day, so that "tomorrow at 07:00" holds at every time of the real day. Later than the real time,
        // as the browser's cookie jar asks.
        var noon = new DateTimeOffset(TimeProvider.System.GetUtcNow().UtcDateTime.Date.AddDays(1).AddHours(12), TimeSpan.Zero);
        await using var session = await browser.OpenPlainHttpAsync(db.ConnectionString, "tokama.test", "Europe/Amsterdam", clockStart: noon, testServices: services =>
        {
            TestTags.Catalog([TestTags.Tag("walks", "Walks")]).Invoke(services);
            services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(h => h.PrimaryHandler = provider));
        });
        var page = session.Page;
        var strip = page.Locator("aside.onboarding");
        var later = strip.GetByRole(AriaRole.Link, new() { Name = "Later" });
        var next = strip.GetByRole(AriaRole.Link, new() { Name = "Continue" });

        await page.GotoAsync("/today");
        await page.WaitForURLAsync("**/setup");
        await page.Locator("input[name=password]").FillAsync("a password for the browser");
        await page.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();
        await page.WaitForURLAsync("**/feeds");

        // Every step left for later: forwards, and at the end Today asks for what is missing first.
        await later.ClickAsync();
        await page.WaitForURLAsync("**/interests");
        await later.ClickAsync();
        await page.WaitForURLAsync("**/settings/api-key");
        await later.ClickAsync();
        await page.WaitForURLAsync("**/today");
        await Expect(page.Locator("main a[href='/feeds']")).ToBeVisibleAsync();

        // Signed out, the steps after setup are closed.
        await using (var stranger = await session.Context.Browser!.NewContextAsync())
        {
            var other = await stranger.NewPageAsync();
            foreach (var step in new[] { "/feeds", "/interests", "/settings/api-key" })
            {
                await other.GotoAsync(new Uri(new Uri(page.Url), step).ToString());
                await Expect(other).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/signin"));
            }
        }

        await page.GotoAsync("/feeds/tags");
        await page.GetByText("Walks").First.ClickAsync();
        await page.Locator("form:has(input[name=keys]) button[type=submit]").ClickAsync();
        await page.WaitForURLAsync("**/feeds");
        await next.ClickAsync();
        await page.WaitForURLAsync("**/interests");
        await page.GetByRole(AriaRole.Button, new() { Name = "Edit as text" }).ClickAsync();
        await page.Locator("#interests-text").FillAsync("## Topics\n\n### Walking\n- [med] Long walks");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await next.ClickAsync();
        await page.WaitForURLAsync("**/settings/api-key");
        await page.Locator("input[name=key]").FillAsync("sk-ant-test-key-000000000000");
        await page.Locator("form:has(input[name=key]) button[type=submit]").ClickAsync();

        await Expect(strip.Locator(".onboarding__title")).ToHaveTextAsync("You’re set");
        await Expect(strip.Locator(".page__note")).ToHaveTextAsync("Your first digest comes tomorrow at 07:00. It will be on Today.");
        await strip.GetByRole(AriaRole.Link, new() { Name = "Go to Today" }).ClickAsync();
        await page.WaitForURLAsync("**/today");
        await Expect(page.Locator("form[action='/digests/run-now']")).ToHaveCountAsync(1);
    }
}
