using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Books;

/// <summary>What the box after a press says while the weekly book is on, in a real browser.</summary>
public sealed class BookScriptTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task Worth_it_says_in_your_next_book_and_a_reason_says_saved()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await reader.FeedAsync();
        var digest = await reader.DigestAsync(considered: 1);
        var item = await reader.ItemAsync(feed, "A pick");
        await reader.SentAsync(digest, item);
        var pick = await reader.PickAsync(digest, 1, "A pick", p => p.ItemId = item);
        await reader.SqlAsync(
            $"INSERT INTO book_settings (user_id, enabled, day_of_week, local_time, minimum) VALUES ({reader.UserId}, true, 7, '07:00', 5)");

        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.GotoAsync("/today");
        var card = session.Page.Locator($"#panel-all [data-pick-id='{pick}']");
        var box = card.Locator("[data-feedback-saved]");

        await card.Locator("[data-act='worth_it']").ClickAsync();
        await Expect(box).ToContainTextAsync("In your next book", new() { UseInnerText = true });
        await Expect(box).Not.ToContainTextAsync("Saved", new() { UseInnerText = true });

        await card.Locator("[data-act='not_interested']").ClickAsync();
        await card.Locator("[data-reason='shallow']").ClickAsync();
        await Expect(box).ToContainTextAsync("Saved", new() { UseInnerText = true });
        await Expect(box).Not.ToContainTextAsync("In your next book", new() { UseInnerText = true });
    }
}
