using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Interests.PickQuiz;

/// <summary>The quiz in a real browser: where the reader is after a press.</summary>
public sealed class PickQuizScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task An_answer_keeps_the_scroll_place()
    {
        await QuizSeed.InsertAsync(db, picked: 10, leftOut: 10, new(2026, 12, 19, 7, 0, 0, TimeSpan.Zero));
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.GotoAsync("/interests");
        await page.GetByRole(AriaRole.Button, new() { Name = "Check my picks" }).ClickAsync();
        await page.WaitForURLAsync("**/interests/check");
        var yes = page.Locator("#a10 button[value=yes]");
        // In the middle of the window, so that neither the bar nor the jump to #a10 puts it there again by chance.
        await yes.EvaluateAsync("e => e.scrollIntoView({ block: 'center', behavior: 'instant' })");
        var before = await page.EvaluateAsync<int>("Math.round(window.scrollY)");

        await yes.ClickAsync();

        await page.WaitForURLAsync("**/interests/check#a10");
        await Expect(yes).ToHaveAttributeAsync("aria-pressed", "true");
        await page.WaitForFunctionAsync("y => Math.abs(window.scrollY - y) < 2", before);
    }

    [Fact]
    public async Task Asking_for_the_result_too_early_focuses_the_message_and_its_link_leads_to_the_first_open_article()
    {
        await QuizSeed.InsertAsync(db, picked: 10, leftOut: 10, new(2026, 12, 19, 7, 0, 0, TimeSpan.Zero));
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        // So low that the bar does not stick: the message is at the end of the page.
        await page.SetViewportSizeAsync(390, 500);
        await page.GotoAsync("/interests");
        await page.GetByRole(AriaRole.Button, new() { Name = "Check my picks" }).ClickAsync();
        await page.WaitForURLAsync("**/interests/check");

        await page.GetByRole(AriaRole.Link, new() { Name = "See how Tokama did" }).ClickAsync();

        var message = page.GetByRole(AriaRole.Status);
        await Expect(message).ToBeFocusedAsync();
        await Expect(message).ToBeInViewportAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Go to the next one" }).ClickAsync();
        await Expect(page.Locator("#a1 .row__title")).ToBeInViewportAsync();
    }

    /// <summary>The message of an early press is longer than the hint it replaces: the button must not move for it.</summary>
    [Theory]
    [InlineData(1280, 8)]
    [InlineData(1024, 8)]
    [InlineData(1024, 1)]
    [InlineData(390, 8)]
    public async Task The_result_button_stays_where_it_is_when_the_message_shows(int width, int open)
    {
        await QuizSeed.InsertAsync(db, picked: 10, leftOut: 10, new(2026, 12, 19, 7, 0, 0, TimeSpan.Zero));
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.SetViewportSizeAsync(width, 844);
        await page.GotoAsync("/interests/check");
        await page.GetByRole(AriaRole.Button, new() { Name = "Check my picks" }).ClickAsync();
        await page.WaitForURLAsync("**/interests/check");

        await using (var context = db.NewContext())
        {
            await context.QuizArticles
                .ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.Answer, a => a.Position > open ? true : (bool?)null),
                    TestContext.Current.CancellationToken);
        }

        await page.GotoAsync("/interests/check");
        var button = page.GetByRole(AriaRole.Link, new() { Name = "See how Tokama did" });
        var before = (await button.BoundingBoxAsync())!;

        await button.ClickAsync();

        await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync(open == 1 ? "Answer the last one first." : "Answer the other 8 first.");
        var after = (await button.BoundingBoxAsync())!;
        Assert.Equal(before.X, after.X, 1f);
        Assert.Equal(before.Y, after.Y, 1f);
        Assert.Equal(before.Width, after.Width, 1f);
    }
}
