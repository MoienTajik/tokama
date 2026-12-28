using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Auth;

/// <summary>
/// Setup, sign-out and sign-in in a real browser, over plain http on a name that is not localhost: a browser treats
/// localhost as secure, so a wrong cookie flag would stay hidden there.
/// </summary>
public sealed class SetupBrowserTests(DatabaseFixture databases, BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    private const string _password = "a password for the browser";

    [Fact]
    public async Task Setup_sign_out_and_sign_in_work_over_plain_http()
    {
        await using var db = new TestDb(databases);
        await db.InitializeAsync();
        await using (var context = db.NewContext())
        {
            await TestAccount.ClearAsync(context);
        }

        await using var session = await browser.OpenPlainHttpAsync(db.ConnectionString, "tokama.test", "Asia/Tokyo");
        var page = session.Page;
        var password = page.Locator("input[name=password]");
        var show = page.GetByLabel("Show the password");

        await page.GotoAsync("/signin");

        await page.WaitForURLAsync("**/setup");
        await Expect(page.Locator("select[name=timeZone]")).ToHaveValueAsync("Asia/Tokyo");
        await password.FillAsync(_password);
        await show.CheckAsync();
        await Expect(password).ToHaveAttributeAsync("type", "text");
        await show.UncheckAsync();
        await Expect(password).ToHaveAttributeAsync("type", "password");
        await page.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();
        await page.WaitForURLAsync("**/feeds");
        var cookies = await session.Context.CookiesAsync();
        Assert.Contains(cookies, c => c.Name == "tokama" && !c.Secure);
        Assert.Contains(cookies, c => c.Name == "tokama-known" && !c.Secure && c.HttpOnly);

        await page.GotoAsync("/settings/account");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/signin", StringComparison.Ordinal));
        await Expect(page.GetByText("You’re signed out.")).ToBeVisibleAsync();

        await password.FillAsync(_password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync("**/today");
    }
}
