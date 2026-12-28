using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Notifications;

/// <summary>The one script of the mail form: the address the browser has, for the links in emails.</summary>
public sealed class MailOriginScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task A_new_form_carries_the_address_the_browser_is_on()
    {
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;

        await page.GotoAsync("/settings/notifications?with=icloud");

        await page.WaitForFunctionAsync("document.querySelector('input[data-origin]').value === location.origin");
    }
}
