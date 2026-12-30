using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.DigestPage;

/// <summary>The page's script in a real browser: which tab is selected, and what an address brings with it.</summary>
public sealed partial class DigestPageScriptTests(TestDb db, BrowserFixture browser)
    : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    /// <summary>A digest with picks in two topics, an earlier unread pick, a read one and a list of the rest.</summary>
    private async Task<DigestPageSeed> ReaderAsync(bool picks = true, string topic = "Home", int more = 0)
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var older = await reader.DigestAsync(started: DigestPageSeed.Now.AddDays(-1));
        await reader.PickAsync(older, 1, "Unread");
        await reader.StateAsync(await reader.PickAsync(older, 2, "Read one"), read: true);
        var feed = await reader.FeedAsync();
        await reader.InterestsAndKeyAsync();
        var digest = await reader.DigestAsync(considered: 1, tabs: [new DigestTab("café", "Café"), new("home", topic)]);
        await reader.SentAsync(digest, await reader.ItemAsync(feed, "Left out"));
        if (picks)
        {
            await reader.PickAsync(digest, 1, "A pick", p => p.Tab = "café");
        }

        for (var rank = 2; rank < 2 + more; rank++)
        {
            await reader.PickAsync(digest, rank, $"Pick {rank}");
        }

        return reader;
    }

    private static async Task AssertSelectedAsync(IPage page, string key)
    {
        await Expect(page.Locator($"#tab-{key}")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(page.Locator($"#tab-{key}")).ToHaveAttributeAsync("tabindex", "0");
        await Expect(page.Locator("[role=tab][aria-selected=true]")).ToHaveCountAsync(1);
        await Expect(page.Locator("[role=tabpanel]:visible")).ToHaveCountAsync(1);
        await Expect(page.Locator($"#panel-{key}")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("/today", "all")]
    [InlineData("/today#earlier", "earlier")]
    [InlineData("/today#caf%C3%A9", "café")]
    [InlineData("/today#nope", "all")]
    [InlineData("/today#%E0%A4%A", "all")]
    public async Task The_address_chooses_the_tab(string path, string key)
    {
        var reader = await ReaderAsync();
        await using var session = await browser.OpenAsync(db.ConnectionString);

        await session.Page.GotoAsync(path);

        await AssertSelectedAsync(session.Page, key);
    }

    /// <summary>On a phone the tabs scroll sideways; on a desktop the rail stays beside a long list, and on a low screen its tabs scroll above the link.</summary>
    [Theory]
    [InlineData(390, 844, 0)]
    [InlineData(1440, 600, 1200)]
    [InlineData(1440, 240, 1200)]
    public async Task The_link_to_the_topics_is_in_sight(int width, int height, int scrolled)
    {
        var reader = await ReaderAsync(more: 8);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync("/today");
        var link = page.GetByRole(AriaRole.Link, new() { Name = "Edit topics" });

        await page.EvaluateAsync($"window.scrollTo(0, {scrolled})");

        Assert.Equal(scrolled, await page.EvaluateAsync<int>("Math.round(window.scrollY)"));
        await Expect(link).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.Equal(width, await page.EvaluateAsync<int>("document.documentElement.scrollWidth"));
        await link.ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/interests$"));
    }

    [Fact]
    public async Task Clicks_and_keys_move_between_tabs_and_the_address_follows()
    {
        var reader = await ReaderAsync();
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.GotoAsync("/today");

        await page.Locator("#tab-read").ClickAsync();
        await AssertSelectedAsync(page, "read");
        await Expect(page).ToHaveURLAsync(EndsWithRead());

        await page.EvaluateAsync("location.hash = '#not-picked'");
        await AssertSelectedAsync(page, "not-picked");

        await page.Locator("#tab-not-picked").PressAsync("Home");
        await AssertSelectedAsync(page, "all");
        await page.Keyboard.PressAsync("ArrowRight");
        await AssertSelectedAsync(page, "café");
        await Expect(page.Locator("#tab-café")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("End");
        await AssertSelectedAsync(page, "not-picked");
        await page.Keyboard.PressAsync("ArrowDown");
        await AssertSelectedAsync(page, "all");
        await page.Keyboard.PressAsync("ArrowLeft");
        await AssertSelectedAsync(page, "not-picked");
    }

    [Fact]
    public async Task A_digest_without_picks_opens_what_was_left_out()
    {
        var reader = await ReaderAsync(picks: false);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.GotoAsync("/today");

        await session.Page.GetByText("See what was left out").ClickAsync();

        await AssertSelectedAsync(session.Page, "not-picked");
    }

    [Fact]
    public async Task The_wait_leaves_the_address_and_stays_on_screen()
    {
        var reader = await ReaderAsync();
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;

        await page.GotoAsync("/today?wait=480#read");

        await Expect(page).ToHaveURLAsync(EndsWithRead());
        await Expect(page).Not.ToHaveURLAsync(HasQuery());
        await AssertSelectedAsync(page, "read");
        await page.Locator("#tab-all").ClickAsync();
        await Expect(page.GetByText("You can run another digest in 8 minutes.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Run one now" })).ToBeDisabledAsync();
    }

    [Fact]
    public async Task On_a_phone_the_tab_row_scrolls_and_the_page_does_not()
    {
        // Long enough to push the Earlier tab, with its hidden "unread", past the edge of the screen.
        var reader = await ReaderAsync(topic: "Energy and heating at home");
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.SetViewportSizeAsync(390, 844);

        await session.Page.GotoAsync("/today");

        Assert.True(await session.Page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"));
        // A tab chosen by the address is scrolled into the row.
        await session.Page.GotoAsync("/today#not-picked");
        await Expect(session.Page.Locator("#tab-not-picked")).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Fact]
    public async Task A_tab_chosen_far_down_a_list_opens_at_its_top()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await reader.FeedAsync();
        var digest = await reader.DigestAsync(considered: 30);
        for (var i = 1; i <= 30; i++)
        {
            await reader.SentAsync(digest, await reader.ItemAsync(feed, $"Left out {i}"));
        }

        for (var rank = 1; rank <= 9; rank++)
        {
            await reader.PickAsync(digest, rank, $"Pick {rank}");
        }

        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.GotoAsync("/today");
        await session.Page.Locator("#panel-all article").Last.ScrollIntoViewIfNeededAsync();

        await session.Page.Locator("#tab-not-picked").ClickAsync();

        await Expect(session.Page.Locator("#panel-not-picked .digest-page__panel-note")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(-360, "Ranking your feeds now")]
    [InlineData(-1, "You can run another digest in 9 minutes.")]
    public async Task Run_one_now_posts_and_comes_back_to_today(int lastRunMinutes, string shown)
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var digest = await reader.DigestAsync(started: DigestPageSeed.Now.AddMinutes(lastRunMinutes));
        await reader.PickAsync(digest, 1, "A pick");
        await reader.ReadyAsync();
        await using var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.GotoAsync("/today");
        session.Clock.Advance(TimeSpan.FromSeconds(1)); // a press sooner than this counts as a double tap

        await session.Page.GetByRole(AriaRole.Button, new() { Name = "Run one now" }).ClickAsync();

        await Expect(session.Page.GetByText(shown)).ToBeVisibleAsync();
        await Expect(session.Page).ToHaveURLAsync(EndsWithToday());
    }

    [GeneratedRegex("/today$")]
    private static partial Regex EndsWithToday();

    [GeneratedRegex("/today#read$")]
    private static partial Regex EndsWithRead();

    [GeneratedRegex(@"\?")]
    private static partial Regex HasQuery();
}
