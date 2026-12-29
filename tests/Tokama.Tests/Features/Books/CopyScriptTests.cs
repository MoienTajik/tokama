using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Books;

/// <summary>The Copy button, in a real browser: <c>shared/copy.js</c>, on the Kindle card and on Settings, About.</summary>
public sealed class CopyScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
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

    // The update command is no field: the script selects the element, and what is selected is what is copied.
    [Theory]
    [InlineData(true, 1280)]
    [InlineData(true, 390)]
    [InlineData(false, 1280)]
    [InlineData(false, 390)]
    public async Task Copy_copies_the_update_command_as_one_line(bool clipboard, int width)
    {
        const string command = "docker compose pull && docker compose up -d";
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.SetViewportSizeAsync(width, 800);
        if (clipboard)
        {
            await session.Page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        }
        else
        {
            await session.Page.AddInitScriptAsync(
                "Object.defineProperty(Navigator.prototype, 'clipboard', { get: () => undefined });" +
                "document.addEventListener('copy', () => { window.copied = getSelection().toString(); });");
        }

        await session.Page.GotoAsync("/settings/about");
        var box = session.Page.Locator("#update-command");
        var copy = session.Page.Locator("[data-copy=update-command]");

        // Reached by the keyboard, from the button after it, and named for a screen reader with the command as its value.
        await copy.FocusAsync();
        await session.Page.Keyboard.PressAsync("Shift+Tab");
        await Expect(box).ToBeFocusedAsync();
        await Expect(session.Page.GetByRole(AriaRole.Textbox, new() { Name = "The command that updates Tokama" })).ToHaveTextAsync(command);
        await copy.ClickAsync();

        await Expect(copy).ToHaveTextAsync("Copied");
        Assert.Equal(command, await session.Page.EvaluateAsync<string>(clipboard ? "navigator.clipboard.readText()" : "window.copied"));
        // One line on a wide screen, two on a phone, and nothing sticks out.
        Assert.Equal(
            width > 720 ? 1 : 2,
            await box.EvaluateAsync<int>("e => new Set([...e.children].map(half => half.getBoundingClientRect().top)).size"));
        Assert.True(await box.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth"));
    }
}
