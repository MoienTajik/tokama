using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Features.Schedules;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Books;

/// <summary>The book's card on <c>/settings/schedule</c>, beside the cards of another slice.</summary>
public sealed class ScheduleCardTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    private const string _page = "/settings/schedule";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_save_of_one_card_leaves_what_the_other_two_saved()
    {
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        async Task SubmitAsync(string control, params (string, string)[] fields)
        {
            using var page = await client.GetAsync(_page, Ct);
            using var sent = await RenderedForm.SubmitAsync(client, page, control, fields);
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        await SubmitAsync("on", ("on", "1"));
        await SubmitAsync("minimum", ("day", "3"), ("time", "08:30"), ("minimum", "10"));
        await SubmitAsync("days", ("days", "1"), ("days", "4"), ("times", "09:15"));
        var (schedule, book) = await RowsAsync();
        Assert.Equal(("Europe/Amsterdam", "1,4", "09:15"), (schedule.TimeZone, string.Join(',', schedule.Days), $"{schedule.Times.Single():HH:mm}"));
        Assert.Equal(((short)3, new TimeOnly(8, 30), (short)10), (book.DayOfWeek, book.LocalTime, book.Minimum));

        await SubmitAsync("timeZone", ("timeZone", "Asia/Tokyo"));
        var (moved, same) = await RowsAsync();
        Assert.Equal(("Asia/Tokyo", "1,4", "09:15"), (moved.TimeZone, string.Join(',', moved.Days), $"{moved.Times.Single():HH:mm}"));
        Assert.NotEqual(schedule.NextDueAt, moved.NextDueAt);
        Assert.Equal((book.DayOfWeek, book.LocalTime, book.Minimum, book.NextAt), (same.DayOfWeek, same.LocalTime, same.Minimum, same.NextAt));
    }

    [Fact]
    public async Task After_a_mistake_the_Kindle_part_is_open_once_with_what_was_typed()
    {
        await TestMail.ConnectAsync(db);
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        await TurnOnAsync(client);
        var page = await TodayPage.GetAsync(client, _page);
        Assert.False(page.Document.QuerySelector("details#kindle")!.HasAttribute("open"));

        using var refused = await SignInTestClient.PostFormAsync(client, "/settings/book?handler=kindle", page.Html, ("address", "ada@mail.example"));
        var html = await refused.Content.ReadAsStringAsync(Ct);
        var shown = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);

        Assert.True(shown.QuerySelector("details#kindle")!.HasAttribute("open"));
        Assert.Equal("ada@mail.example", shown.QuerySelector("#kindle-address")!.GetAttribute("value"));
        Assert.Equal("kindle-address", Assert.Single(shown.QuerySelectorAll("[autofocus]")).Id);
        var again = await TodayPage.GetAsync(client, _page);
        Assert.False(again.Document.QuerySelector("details#kindle")!.HasAttribute("open"));
        Assert.Equal("", again.Document.QuerySelector("#kindle-address")!.GetAttribute("value"));
    }

    [Fact]
    public async Task What_a_press_left_behind_while_the_book_was_off_does_not_come_back()
    {
        await TestMail.ConnectAsync(db);
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var html = await client.GetStringAsync(_page, Ct);

        // From a tab that was drawn while the book was on, and the link of an email.
        using (await SignInTestClient.PostFormAsync(client, "/settings/book", html, ("day", "2"), ("time", ""), ("minimum", "15")))
        {
        }

        using (await client.GetAsync("/settings/book?kindle=open", Ct))
        {
        }

        await TurnOnAsync(client);
        var page = await TodayPage.GetAsync(client, _page);

        Assert.Equal(0, page.Count("#book-time[aria-invalid]"));
        Assert.False(page.Document.QuerySelector("details#kindle")!.HasAttribute("open"));
    }

    // Saturday 19:00 in UTC is Sunday 08:00 in Auckland: this week's time has passed there and not in UTC.
    [Fact]
    public async Task The_next_book_line_is_in_the_time_of_the_readers_zone()
    {
        await BooksSeed.CreateAsync(db);
        await using (var context = db.NewContext())
        {
            await context.Schedules.ExecuteUpdateAsync(u => u.SetProperty(s => s.TimeZone, "Pacific/Auckland"), Ct);
        }

        await using var factory = new TokamaWebFactory(
            db.ConnectionString, clockStart: new DateTimeOffset(2026, 12, 26, 19, 0, 0, TimeSpan.Zero));
        using var client = factory.CreateSignedInClient();
        await TurnOnAsync(client);

        var page = await TodayPage.GetAsync(client, _page);

        var line = Assert.Single(page.Document.QuerySelectorAll(".next"), l => l.QuerySelector(".next__label")!.TextContent == "Next book");
        Assert.Equal("3 January 2027 at 07:00", line.QuerySelector(".next__time")!.TextContent);
    }

    [Fact]
    public async Task The_time_zones_own_save_answers_in_the_top_card()
    {
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var html = await client.GetStringAsync(_page, Ct);
        var before = await ScheduleAsync();

        using var refused = await SignInTestClient.PostFormAsync(client, _page + "?handler=zone", html, ("timeZone", "Mars/Olympus"));
        var answer = await refused.Content.ReadAsStringAsync(Ct);
        var shown = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(answer);

        // The refused choice does not come back as the saved zone, which would read as saved.
        Assert.Null(ScheduleHtml.SelectedZone(answer));
        Assert.NotNull(shown.QuerySelector("#schedules-tz-error"));

        Assert.True(shown.QuerySelector("#next details")!.HasAttribute("open"));
        Assert.Equal("schedules-tz", Assert.Single(shown.QuerySelectorAll("[autofocus]")).Id);
        Assert.Equal(before.UpdatedAt, (await ScheduleAsync()).UpdatedAt);
        Assert.Equal(before.TimeZone, (await ScheduleAsync()).TimeZone);

        using var saved = await SignInTestClient.PostFormAsync(client, _page + "?handler=zone", html, ("timeZone", "Asia/Tokyo"));
        var page = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(await saved.Content.ReadAsStringAsync(Ct));

        Assert.StartsWith("Saved. Your next digest is", page.QuerySelector("#next .notice")!.TextContent.Trim(), StringComparison.Ordinal);
        Assert.Null(page.QuerySelector("#digest .notice"));
        Assert.Equal("Asia/Tokyo", (await ScheduleAsync()).TimeZone);
    }

    // The old address: emails that were sent and bookmarks have it.
    [Theory]
    [InlineData("/settings/book", true, "/settings/schedule#book")]
    [InlineData("/settings/book?kindle=open", true, "/settings/schedule#kindle")]
    [InlineData("/settings/book?kindle=open", false, "/settings/schedule#book")]
    [InlineData("/settings/book?kindle=change", true, "/settings/schedule")]
    public async Task The_books_own_address_leads_to_its_card(string address, bool on, string target)
    {
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        if (on)
        {
            await TurnOnAsync(client);
        }

        using var direct = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        direct.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");

        using var response = await direct.GetAsync(address, Ct);

        Assert.Equal((HttpStatusCode.Redirect, target), (response.StatusCode, response.Headers.Location!.OriginalString));
    }

    [Fact]
    public async Task Without_the_book_the_page_is_the_digests_and_says_nothing_of_a_book()
    {
        await BooksSeed.CreateAsync(db);
        await using var factory = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Books:Enabled"] = "false" });
        using var client = factory.CreateSignedInClient();

        var page = await TodayPage.GetAsync(client, _page);

        Assert.Equal(1, page.Count(".next"));
        Assert.Equal(["digest", "next"], page.Document.QuerySelectorAll("main section.card").Select(c => c.Id!).Order());
        Assert.DoesNotContain("book", page.Document.QuerySelector("main")!.TextContent, StringComparison.OrdinalIgnoreCase);
    }

    // A browser skips autofocus when the address has a fragment, and every save lands on one.
    [Fact]
    public async Task A_mistake_right_after_a_save_still_takes_the_focus()
    {
        await BooksSeed.CreateAsync(db);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.GotoAsync(_page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Turn on the weekly book" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save book" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("#book$"));

        await page.Locator("#book-time").FillAsync("");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save book" }).ClickAsync();
        await Expect(page.Locator("#book-time")).ToBeFocusedAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Save digest" }).Last.ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("#digest$"));
        await page.Locator("input[name=times]").FillAsync("");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save digest" }).Last.ClickAsync();
        await Expect(page.Locator("input[name=times]")).ToBeFocusedAsync();
    }

    private static async Task TurnOnAsync(HttpClient client)
    {
        var html = await client.GetStringAsync(_page, Ct);
        using var on = await SignInTestClient.PostFormAsync(client, "/settings/book", html, ("on", "1"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
    }

    private async Task<Schedule> ScheduleAsync()
    {
        await using var context = db.NewContext();
        return await context.Schedules.AsNoTracking().SingleAsync(Ct);
    }

    private async Task<(Schedule Schedule, BookSettings Book)> RowsAsync()
    {
        await using var context = db.NewContext();
        return (await context.Schedules.AsNoTracking().SingleAsync(Ct), await context.BookSettings.AsNoTracking().SingleAsync(Ct));
    }
}
