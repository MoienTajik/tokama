using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Books;

/// <summary>The Copy button of the Kindle card, in a real browser: <c>shared/copy.js</c>.</summary>
public sealed class KindleScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task Copy_copies_the_sender_and_says_so_for_two_seconds()
    {
        await TestMail.ConnectAsync(db);
        var reader = await BooksSeed.CreateAsync(db);
        await reader.Reader.SqlAsync(
            $"INSERT INTO book_settings (id, enabled, day_of_week, local_time, minimum) VALUES (1, true, 7, '07:00', 5)");
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        await session.Page.GotoAsync("/settings/schedule");
        await session.Page.Locator("#kindle summary").ClickAsync();
        var copy = session.Page.Locator("[data-copy]");

        await copy.ClickAsync();
        await Expect(copy).ToHaveTextAsync("Copied");
        Assert.Equal(TestMail.From, await session.Page.EvaluateAsync<string>("navigator.clipboard.readText()"));
        await Expect(copy).ToHaveTextAsync("Copy");
    }

    // As on plain http: there is no navigator.clipboard.
    [Fact]
    public async Task Copy_works_without_the_clipboard_api()
    {
        await TestMail.ConnectAsync(db);
        var reader = await BooksSeed.CreateAsync(db);
        await reader.Reader.SqlAsync(
            $"INSERT INTO book_settings (id, enabled, day_of_week, local_time, minimum) VALUES (1, true, 7, '07:00', 5)");
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.AddInitScriptAsync(
            "Object.defineProperty(Navigator.prototype, 'clipboard', { get: () => undefined });" +
            "document.addEventListener('copy', () => { window.copied = document.activeElement.value; });");
        await session.Page.GotoAsync("/settings/schedule");
        await session.Page.Locator("#kindle summary").ClickAsync();
        var copy = session.Page.Locator("[data-copy]");

        await copy.ClickAsync();

        await Expect(copy).ToHaveTextAsync("Copied");
        Assert.Equal(TestMail.From, await session.Page.EvaluateAsync<string>("window.copied"));
    }
}
