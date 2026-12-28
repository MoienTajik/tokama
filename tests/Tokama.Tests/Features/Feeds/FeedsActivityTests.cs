using AngleSharp.Html.Parser;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>How often a feed posts and how many of its articles were picked, on <c>/feeds</c>.</summary>
public sealed class FeedsActivityTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _now = DigestPageSeed.Now;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Picks_count_only_the_ok_digests_of_the_last_30_days()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await FeedAsync("Shared");
        await reader.SubscribeAsync(feed);
        var items = new List<long>();
        for (var i = 0; i < 6; i++)
        {
            items.Add(await ItemAsync(feed, _now.AddDays(-10).AddHours(i)));
        }

        var ok = await reader.DigestAsync();
        await reader.SentAsync(ok, items[0]);
        await reader.SentAsync(ok, items[1]);
        await reader.PickAsync(ok, 1, "Mine", p => p.ItemId = items[0]);

        await DigestOfAsync(reader, DigestStatus.Failed, _now.AddHours(-4), items[3]);
        await DigestOfAsync(reader, DigestStatus.Skipped, _now.AddHours(-5), items[4]);
        await DigestOfAsync(reader, DigestStatus.Ok, _now.AddDays(-31), items[5]);

        // A second feed has its own numbers.
        var second = await FeedAsync("Second");
        await reader.SubscribeAsync(second);
        var more = await reader.DigestAsync(started: _now.AddHours(-6));
        for (var i = 0; i < 3; i++)
        {
            await reader.SentAsync(more, await ItemAsync(second, _now.AddDays(-9).AddHours(i)));
        }

        var rows = await RowsAsync();

        Assert.Equal(
            [("Second", "About 3 posts a month 0 of 3 articles picked"), ("Shared", "About 1 post a week 1 of 2 articles picked")],
            rows);
    }

    [Fact]
    public async Task A_feed_with_many_ranked_articles_and_none_picked_has_the_chip()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await FeedAsync("Loud");
        await reader.SubscribeAsync(feed);
        var digest = await reader.DigestAsync();
        for (var i = 0; i < 20; i++)
        {
            await reader.SentAsync(digest, await ItemAsync(feed, _now.AddDays(-5).AddHours(i)));
        }

        var row = Assert.Single(await RowsWithChipAsync());

        Assert.Equal(("0 of 20 picked", "0 of 20 picked About 5 posts a week"), (row.Chip, row.Line));
    }

    [Fact]
    public async Task A_post_without_a_date_counts_after_the_feeds_first_day()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await FeedAsync("Undated", added: _now.AddDays(-10));
        await reader.SubscribeAsync(feed);
        for (var i = 0; i < 10; i++)
        {
            // Without a date, a post gets the time Tokama read it.
            var read = _now.AddDays(-8).AddHours(i);
            await ItemAsync(feed, read, firstSeen: read);
        }

        var row = Assert.Single(await RowsAsync());

        Assert.Equal("About 1 post a day", row.Line);
    }

    [Theory]
    [InlineData(true)] // a first read of old posts that carry their own dates
    [InlineData(false)] // a first read of posts without a date, which got the time they were read
    public async Task A_first_read_does_not_make_a_feed_look_busy(bool dated)
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await FeedAsync("New", added: _now);
        await reader.SubscribeAsync(feed);
        for (var i = 0; i < 20; i++)
        {
            await ItemAsync(feed, dated ? _now.AddDays(-40 - i) : _now, firstSeen: _now);
        }

        var row = Assert.Single(await RowsAsync());

        // No pace, and the newest post is the right one, however old the entries are.
        Assert.Equal(dated ? "No new posts since 11 November" : "Newest post 1 min ago", row.Line);
    }

    [Fact]
    public async Task A_feed_added_today_is_measured_over_the_days_its_posts_cover()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var feed = await FeedAsync("Today", added: _now);
        await reader.SubscribeAsync(feed);
        for (var i = 1; i <= 12; i++)
        {
            await ItemAsync(feed, _now.AddHours(-6 * i), firstSeen: _now);
        }

        var row = Assert.Single(await RowsAsync());

        // No digest yet, so nothing is said of picks.
        Assert.Equal("About 4 posts a day", row.Line);
    }

    [Fact]
    public async Task A_loud_feed_is_paced_over_what_was_read()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var loud = await FeedAsync("Loud", added: _now.AddDays(-25));
        await reader.SubscribeAsync(loud);
        // 100 posts a day for 20 days.
        await ItemsAsync(loud, Enumerable.Range(1, 2000)
            .Select(n => _now.AddSeconds(-864 * n))
            .Select(published => (published, published.AddMinutes(1))));

        // An old entry that shows up today: its date must not stretch the time the rows read cover.
        await ItemAsync(loud, _now.AddYears(-2), firstSeen: _now);
        var row = Assert.Single(await RowsAsync());

        Assert.Equal("About 100 posts a day", row.Line);
    }

    // A first read is up to 200 entries seen at once. A cut inside it would count part of them over the time of all.
    [Fact]
    public async Task A_pace_stays_right_when_the_limit_falls_inside_the_first_read()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var added = _now.AddDays(-15);
        var feed = await FeedAsync("Steady", added: added);
        await reader.SubscribeAsync(feed);
        // 20 posts a day, one every 72 minutes: 200 at the first read, inserted newest first, then 300 more.
        await ItemsAsync(feed, Enumerable.Range(1, 200).Select(n => (added.AddMinutes(-72 * n), added)));
        await ItemsAsync(feed, Enumerable.Range(1, 300).Select(n => added.AddMinutes(72 * n)).Select(seen => (seen.AddMinutes(-1), seen)));

        var row = Assert.Single(await RowsAsync());

        Assert.Equal("About 20 posts a day", row.Line);
    }

    [Theory]
    [InlineData("/feeds?sort=busy", "Broken,Zebra,Apple,Mute", "Busiest first")]
    [InlineData("/feeds?sort=anything", "Broken,Apple,Mute,Zebra", "A to Z")]
    [InlineData("/feeds", "Broken,Apple,Mute,Zebra", "A to Z")]
    public async Task The_busiest_working_feed_comes_first_only_when_asked(string path, string titles, string current)
    {
        var reader = await BusyReaderAsync();
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        var page = await new HtmlParser().ParseDocumentAsync(await client.GetStringAsync(path, Ct), Ct);

        Assert.Equal(titles.Split(','), page.QuerySelectorAll(".row__title").Select(e => e.TextContent));
        Assert.Equal(current, Assert.Single(page.QuerySelectorAll(".feeds__sort [aria-current=true]")).TextContent);
    }

    [Fact]
    public async Task No_sort_line_when_no_row_has_a_rate()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        await reader.SubscribeAsync(await FeedAsync("Mute"));
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        var html = await client.GetStringAsync("/feeds?sort=busy", Ct);

        Assert.DoesNotContain("feeds__sort", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("busy", "&sort=busy")]
    [InlineData("\" onload=x", "")]
    public async Task Remove_and_undo_come_back_in_the_same_order(string sort, string kept)
    {
        var reader = await BusyReaderAsync();
        var feed = (await SubscribedFeedIdsAsync(db))[0];
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", $"{feed}"), ("sort", sort));
        var removed = removal.Headers.Location!.OriginalString;
        var page = await new HtmlParser().ParseDocumentAsync(await client.GetStringAsync(removed, Ct), Ct);
        var token = page.QuerySelector("input[name=token]")!.GetAttribute("value")!;
        var undo = await PostFormAsync(client, "/feeds?handler=undo", ("token", token), ("sort", sort));

        Assert.EndsWith(kept, removed, StringComparison.Ordinal);
        Assert.Equal($"/feeds?added={feed}&next={feed}{kept}", undo.Headers.Location!.OriginalString);
        // The Undo form and each Remove form post the order back.
        Assert.Equal(kept.Length > 0, page.QuerySelector("input[name=token] ~ input[name=sort][value=busy]") is not null);
        Assert.Equal(kept.Length > 0, page.QuerySelector("input[name=feedId] ~ input[name=sort][value=busy]") is not null);
    }

    /// <summary>A failing feed, a feed with a low rate, one without posts and a busy one.</summary>
    private async Task<DigestPageSeed> BusyReaderAsync()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var apple = await FeedAsync("Apple");
        var zebra = await FeedAsync("Zebra");
        var mute = await FeedAsync("Mute");
        var broken = await FeedAsync("Broken", status: FeedStatus.Failing);
        foreach (var feed in new[] { apple, zebra, mute, broken })
        {
            await reader.SubscribeAsync(feed);
        }

        await ItemAsync(apple, _now.AddDays(-2));
        for (var i = 1; i <= 9; i++)
        {
            await ItemAsync(zebra, _now.AddDays(-i));
        }

        return reader;
    }

    private static async Task DigestOfAsync(
        DigestPageSeed reader, DigestStatus status, DateTimeOffset started, params long[] items)
    {
        var digest = await reader.DigestAsync(status, started: started);
        for (var i = 0; i < items.Length; i++)
        {
            await reader.SentAsync(digest, items[i]);
            await reader.PickAsync(digest, i + 1, "Not counted", p => p.ItemId = items[i]);
        }
    }

    /// <summary>A working feed, read just now, that Tokama got <paramref name="added"/>: 60 days ago by default.</summary>
    private Task<long> FeedAsync(string title, DateTimeOffset? added = null, FeedStatus status = FeedStatus.Active) =>
        SeedFeedAsync(
            db, $"https://{Guid.NewGuid():N}.example/feed", added ?? _now.AddDays(-60), title: title, status: status,
            lastFetchedAt: _now);

    private async Task<long> ItemAsync(long feedId, DateTimeOffset publishedAt, DateTimeOffset? firstSeen = null)
    {
        await using var context = db.NewContext();
        var item = new Item
        {
            FeedId = feedId,
            Guid = Guid.NewGuid().ToString("N"),
            Title = "A post",
            Text = "Text",
            PublishedAt = publishedAt,
            FirstSeenAt = firstSeen ?? publishedAt.AddHours(1),
        };
        context.Items.Add(item);
        await context.SaveChangesAsync(Ct);
        return item.Id;
    }

    private async Task ItemsAsync(long feedId, IEnumerable<(DateTimeOffset Published, DateTimeOffset FirstSeen)> posts)
    {
        await using var context = db.NewContext();
        context.Items.AddRange(posts.Select(p => new Item
        {
            FeedId = feedId,
            Guid = Guid.NewGuid().ToString("N"),
            Title = "A post",
            Text = "Text",
            PublishedAt = p.Published,
            FirstSeenAt = p.FirstSeen,
            ContentHash = [1],
        }));
        await context.SaveChangesAsync(Ct);
    }

    private async Task<List<(string Title, string Line)>> RowsAsync() =>
        [.. (await RowsWithChipAsync()).Select(r => (r.Title, r.Line))];

    private async Task<List<(string Title, string Line, string? Chip)>> RowsWithChipAsync()
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var page = await new HtmlParser().ParseDocumentAsync(await client.GetStringAsync("/feeds", Ct), Ct);
        return [.. page.QuerySelectorAll(".row").Select(row => (
            row.QuerySelector(".row__title")!.TextContent,
            string.Join(' ', row.QuerySelector(".row__meta")!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
            row.QuerySelector(".chip")?.TextContent))];
    }
}
