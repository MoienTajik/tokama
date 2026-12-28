using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tokama.Features.Fetching.Pages;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching.Pages;

/// <summary>The article pages of teaser feeds, from the feed's read to the stored text, on fake sites.</summary>
public sealed class PageFlowTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A feed that is served from none of the hosts that the tests count and quiet.
    private static readonly PageFeed _elsewhere = new(0, "http://elsewhere.example/rss");

    [Fact]
    public async Task A_teaser_feed_gets_the_text_of_its_5_newest_pages_and_no_other_feed_does()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var teaser = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        site.Items = (1, 4);
        var tooFew = await h.AddFeedAsync("http://few.example/feed/b");
        await h.RunOnceAsync();
        (site.Items, site.Text) = ((1, 6), PageSite.Long);
        await h.AddFeedAsync("http://full.example/feed/c");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);
        await PageSite.RunPagesAsync(h); // a second pass adds nothing

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(teaser, row.FeedId);
            Assert.Equal(ItemPageState.Kept, row.State);
            Assert.InRange(row.Text!.Length, 500, PageText.MaxChars);
            Assert.NotNull(row.CheckedAt);
            Assert.Null(row.LockedUntil);
        });
        var items = await h.ItemsAsync(teaser);
        Assert.All(items, item => Assert.Equal("A teaser.", item.Text));
        Assert.Equal(items.Where(i => i.Guid != "a-1").Select(i => i.Id).Order(), rows.Select(r => r.ItemId));
        Assert.Empty(await PageSite.RowsAsync(db, tooFew));
        Assert.Equal(["blog.example/robots.txt"], site.Asked.Except(site.Pages));
        Assert.Equal(5, site.Pages.Count());

        Assert.Contains(h.Logs.Lines, l => l.Contains("Page pass: 5 added, 5 read, 0 given back, 0 waiting", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains("/p/a", StringComparison.Ordinal) || l.Contains("gamma", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_newest_20_items_of_a_first_read_decide_whether_the_feed_is_a_teaser_feed()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Items = (1, 45);
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        // A read stores its newest items first, so they have the lowest ids. The older 25 are long.
        var longText = string.Concat(Enumerable.Repeat("long ", 200));
        await h.SqlAsync($"UPDATE items SET text = {longText} WHERE published_at <= (SELECT published_at FROM items ORDER BY published_at DESC LIMIT 1 OFFSET 20)");

        Assert.Equal(5, await h.Host.Services.GetRequiredService<PageStore>().AddNewAsync(Ct));
    }

    [Theory]
    [InlineData("robots says no", ItemPageState.Refused, 0)]
    [InlineData("robots 500", ItemPageState.Skipped, 0)] // could not be read: nothing against the feed
    [InlineData("robots 429", ItemPageState.Skipped, 0)]
    [InlineData("403", ItemPageState.Refused, 1)] // quiet after the first: the other 4 are skipped
    [InlineData("429", ItemPageState.Skipped, 1)]
    [InlineData("401", ItemPageState.Refused, 1)]
    [InlineData("402", ItemPageState.Refused, 1)]
    [InlineData("451", ItemPageState.Refused, 1)]
    [InlineData("404", ItemPageState.Failed, 5)]
    [InlineData("a PDF", ItemPageState.Failed, 5)]
    [InlineData("the wrong charset", ItemPageState.Failed, 5)]
    [InlineData("paywall", ItemPageState.Paywalled, 5)]
    [InlineData("text in a script only", ItemPageState.Short, 5)]
    [InlineData("redirect to www", ItemPageState.Kept, 10)]
    [InlineData("redirect to another site", ItemPageState.Failed, 5)] // not followed
    [InlineData("redirect to a subdomain", ItemPageState.Failed, 5)]
    public async Task What_a_site_answers_decides_the_result(string answer, ItemPageState state, int requests)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Answer = context =>
        {
            var robots = context.Request.Path == "/robots.txt";
            var host = context.Request.Host.Host;
            var path = context.Request.Path.Value;
            return answer switch
            {
                "robots says no" when robots => context.Response.WriteAsync("User-agent: *\nDisallow: /p/"),
                "robots 500" or "robots 429" when robots => PageSite.Status(context, int.Parse(answer[^3..], null)),
                _ when robots => PageSite.Status(context, 404),
                "403" or "429" or "401" or "402" or "451" or "404" => PageSite.Status(context, int.Parse(answer, null)),
                "a PDF" => PageSite.Html(context, $"<p>{PageSite.Long}</p>", "application/pdf"),
                "the wrong charset" => context.Response.Body.WriteAsync(Encoding.Latin1.GetBytes("<p>" + new string('é', 900) + "</p>")).AsTask(),
                "paywall" => PageSite.Html(context, $$"""<script type="application/ld+json">{"isAccessibleForFree":false}</script><p>{{PageSite.Long}}</p>"""),
                "text in a script only" => PageSite.Html(context, $"<script>document.write('<p>{PageSite.Long}</p>')</script>"),
                "redirect to www" when host == "blog.example" => PageSite.Redirect(context, "http://www.blog.example" + path),
                "redirect to another site" when host == "blog.example" => PageSite.Redirect(context, "http://other.example" + path),
                "redirect to a subdomain" when host == "blog.example" => PageSite.Redirect(context, "http://m.blog.example" + path),
                _ => PageSite.Html(context, $"<article><p>{PageSite.Long}</p></article>"),
            };
        };
        if (answer == "the wrong charset")
        {
            var page = site.Answer;
            site.Answer = context =>
            {
                context.Response.ContentType = context.Request.Path == "/robots.txt" ? "text/plain" : "text/html; charset=utf-8";
                return page(context);
            };
        }

        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(5, rows.Count);
        Assert.Equal(state, rows[0].State); // the newest item: stored first, read first
        Assert.All(rows.Skip(1), row => Assert.Equal(requests == 1 ? ItemPageState.Skipped : state, row.State));
        Assert.All(rows, row => Assert.Equal(row.State == ItemPageState.Kept, row.Text is not null));
        Assert.Equal(requests, site.Pages.Count());
        // No robots.txt of a second host: the one of the link's host is the one that is asked.
        Assert.Equal(["blog.example/robots.txt"], site.Asked.Except(site.Pages));
    }

    [Theory]
    [InlineData(9, 499, ItemPageState.Short)]
    [InlineData(9, 500, ItemPageState.Kept)]
    [InlineData(400, 799, ItemPageState.Short)] // under twice the feed's text
    [InlineData(400, 800, ItemPageState.Kept)]
    public async Task A_page_with_little_more_than_the_feed_is_short(int feedText, int pageText, ItemPageState state)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Text = new string('a', feedText);
        site.Answer = context => context.Request.Path == "/robots.txt" ? PageSite.Status(context, 404)
            : PageSite.Html(context, $"<p>{new string('b', pageText)}</p>");
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        await h.SqlAsync($"UPDATE items SET text = {new string('a', 1500)} WHERE guid = 'a-6'"); // the newest: long enough without its page

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row => Assert.Equal(state, row.State));
        Assert.DoesNotContain(site.Pages, p => p.EndsWith("/p/a6", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Between_two_requests_to_one_host_is_the_gap()
    {
        using var h = await FetchHarness.CreateAsync(db, systemClock: true, names: true, settings: new() { ["Fetching:MinHostGap"] = "00:00:00.3" });
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var asked = new ConcurrentQueue<long>();
        var answer = site.Answer;
        site.Answer = context =>
        {
            asked.Enqueue(Stopwatch.GetTimestamp());
            return answer(context);
        };
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        Assert.Equal(6, asked.Count); // robots.txt and 5 pages
        Assert.All(asked.Zip(asked.Skip(1)), t => Assert.True(Stopwatch.GetElapsedTime(t.First, t.Second) >= TimeSpan.FromMilliseconds(250)));
    }

    [Theory]
    [InlineData("http://victim.example/p/{n}", null, ItemPageState.Failed)] // another site
    [InlineData("http://10.0.0.1/p/{n}", "http://10.0.0.1/", ItemPageState.Skipped)] // a private address the feed calls its site
    public async Task A_link_that_must_not_be_opened_is_never_requested(string link, string? siteUrl, ItemPageState state)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = link;
        await h.AddFeedAsync("http://blog.example/feed/a", configure: f => f.SiteUrl = siteUrl);
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        Assert.All(await PageSite.RowsAsync(db), row => Assert.Equal(state, row.State));
        Assert.Empty(site.Asked);
    }

    [Fact]
    public async Task A_link_on_the_host_of_the_feeds_site_is_read()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://blog.example/p/{n}";
        await h.AddFeedAsync("http://feeds.example/feed/a", configure: f => f.SiteUrl = "https://www.blog.example/");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        Assert.All(await PageSite.RowsAsync(db), row => Assert.Equal(ItemPageState.Kept, row.State));
    }

    [Theory]
    [InlineData(200, true, ItemPageState.Kept, 1)] // the 500th request; the other 9 are skipped
    [InlineData(429, true, ItemPageState.Skipped, 1)]
    [InlineData(200, false, ItemPageState.Failed, 0)] // not named as their site
    public async Task A_redirect_is_checked_and_counted_for_the_host_it_leads_to(int status, bool named, ItemPageState first, int requests)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        site.Answer = context => context.Request.Path == "/robots.txt" ? answer(context)
            : context.Request.Host.Host != "victim.example" ? PageSite.Redirect(context, "http://victim.example" + context.Request.Path)
            : status == 200 ? answer(context)
            : PageSite.Status(context, status);
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        for (var i = 1; status == 200 && i < PageHosts.MaxRequests; i++)
        {
            hosts.Count(new Uri("https://victim.example./"), _elsewhere); // the same host as without the dot
        }

        foreach (var host in new[] { "h1.example", "h2.example" })
        {
            await h.AddFeedAsync($"http://{host}/feed/a", configure: f => f.SiteUrl = named ? "http://victim.example/" : null);
        }

        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(10, rows.Count);
        Assert.Equal(requests, site.Pages.Count(a => a.StartsWith("victim.example/", StringComparison.Ordinal)));
        Assert.DoesNotContain("victim.example/robots.txt", site.Asked); // quiet, or had its 500, or not named
        // Named: the one request ends as `first`, the other 9 are not asked for. Else all 10 fail.
        Assert.Equal(!named || first == ItemPageState.Skipped ? 10 : 1, rows.Count(r => r.State == first));
        Assert.Equal(named ? first == ItemPageState.Skipped ? 10 : 9 : 0, rows.Count(r => r.State == ItemPageState.Skipped));
    }

    [Theory]
    [InlineData(200, ItemPageState.Refused)] // it forbids the pages
    [InlineData(503, ItemPageState.Skipped)] // it could not be read
    public async Task The_robots_txt_of_a_host_reached_by_a_redirect_is_asked_after_the_page_and_obeyed_from_then_on(
        int status, ItemPageState then)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        site.Answer = context => context.Request.Host.Host == "blog.example"
            ? context.Request.Path != "/robots.txt" ? answer(context)
                : status == 200 ? context.Response.WriteAsync("User-agent: *\nDisallow: /p/") : PageSite.Status(context, status)
            : context.Request.Path == "/robots.txt" ? answer(context)
            : PageSite.Redirect(context, "http://blog.example" + context.Request.Path);
        await h.AddFeedAsync("http://feeds.example/feed/a", configure: f => f.SiteUrl = "http://blog.example/");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(ItemPageState.Kept, rows[0].State);
        Assert.All(rows.Skip(1), row => Assert.Equal(then, row.State));
        Assert.Single(site.Pages, a => a.StartsWith("blog.example/", StringComparison.Ordinal));
        Assert.Equal(
            ["feeds.example/robots.txt", "feeds.example/p/a6", "blog.example/p/a6", "blog.example/robots.txt", "feeds.example/p/a5"],
            site.Asked.Take(5));
    }

    [Fact]
    public async Task A_robots_txt_that_leads_to_another_site_is_not_followed()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Answer = context => PageSite.Redirect(context, "http://victim.example" + context.Request.Path);
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        Assert.All(await PageSite.RowsAsync(db), row => Assert.Equal(ItemPageState.Skipped, row.State));
        Assert.Equal(["blog.example/robots.txt"], site.Asked);
    }

    [Theory]
    [InlineData(404, ItemPageState.Kept)] // the 500th request
    [InlineData(429, ItemPageState.Skipped)] // the first feed's robots.txt could not be read
    public async Task A_redirect_of_robots_txt_is_counted_for_the_host_it_leads_to_and_its_429_quiets_it(int status, ItemPageState first)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        site.Answer = context => context.Request.Host.Host == "victim.example" ? PageSite.Status(context, status)
            : context.Request.Path == "/robots.txt" ? PageSite.Redirect(context, "http://victim.example/robots.txt")
            : answer(context);
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        for (var i = 1; status != 429 && i < PageHosts.MaxRequests; i++)
        {
            hosts.Count(new Uri("https://victim.example/"), _elsewhere);
        }

        foreach (var host in new[] { "h1.example", "h2.example" })
        {
            await h.AddFeedAsync($"http://{host}/feed/a", configure: f => f.SiteUrl = "http://victim.example/");
        }

        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Single(site.Asked, a => a.StartsWith("victim.example/", StringComparison.Ordinal));
        // The first feed's own pages end as `first`, the second feed's as skipped.
        Assert.Equal(first == ItemPageState.Skipped ? 10 : 5, rows.Count(r => r.State == first));
        Assert.Equal(first == ItemPageState.Skipped ? 10 : 5, rows.Count(r => r.State == ItemPageState.Skipped));
    }

    [Fact]
    public async Task A_redirect_of_robots_txt_that_one_feed_may_not_follow_says_nothing_to_the_others()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://feeds.example/p/{feed}{n}";
        var answer = site.Answer;
        site.Answer = context => context.Request.Host.Host == "feeds.example" && context.Request.Path == "/robots.txt"
            ? PageSite.Redirect(context, "http://blog.example/robots.txt")
            : answer(context);
        var hostile = await h.AddFeedAsync("http://evil.example/feed/a", configure: f => f.SiteUrl = "http://feeds.example/");
        await h.RunOnceAsync(); // the hostile feed's pages are read first
        var honest = await h.AddFeedAsync("http://feeds.example/feed/b", configure: f => f.SiteUrl = "http://blog.example/");
        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        Assert.All(await PageSite.RowsAsync(db, hostile), row => Assert.Equal(ItemPageState.Skipped, row.State));
        Assert.All(await PageSite.RowsAsync(db, honest), row => Assert.Equal(ItemPageState.Kept, row.State));
        Assert.Equal(2, site.Asked.Count(a => a == "feeds.example/robots.txt")); // once for each feed
    }

    [Fact]
    public async Task A_403_quiets_the_host_for_the_feed_that_got_it_only()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://popular.example/p/{feed}{n}";
        var answer = site.Answer;
        site.Answer = context => context.Request.Path.Value!.StartsWith("/p/a", StringComparison.Ordinal)
            ? PageSite.Status(context, 403)
            : answer(context);
        var hostile = await h.AddFeedAsync("http://a.example/feed/a", configure: f => f.SiteUrl = "http://popular.example/");
        await h.RunOnceAsync(); // the hostile feed's pages are the older rows: they are read first
        var honest = await h.AddFeedAsync("http://b.example/feed/b", configure: f => f.SiteUrl = "http://popular.example/");
        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        Assert.Equal(1, site.Pages.Count(a => a.StartsWith("popular.example/p/a", StringComparison.Ordinal)));
        Assert.Equal(4, (await PageSite.RowsAsync(db, hostile)).Count(r => r.State == ItemPageState.Skipped));
        Assert.All(await PageSite.RowsAsync(db, honest), row => Assert.Equal(ItemPageState.Kept, row.State));
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        Assert.False(hosts.MayAsk(new Uri("https://www.popular.example/"), new(hostile, "http://a.example/feed/a")));
        h.Clock!.Advance(TimeSpan.FromHours(23));
        Assert.False(hosts.MayAsk(new Uri("https://popular.example/"), new(hostile, "http://a.example/feed/a")));
        h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True(hosts.MayAsk(new Uri("https://popular.example/"), new(hostile, "http://a.example/feed/a")));
    }

    [Theory]
    [InlineData(true)] // the host's own feeds are at 499
    [InlineData(false)] // the others are
    public async Task The_feeds_of_a_host_and_those_that_only_name_it_have_a_count_each(bool ownIsFull)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://victim.example/p/{feed}{n}";
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        var victim = new Uri("http://victim.example/");
        for (var i = 1; i < PageHosts.MaxRequests; i++)
        {
            hosts.Count(victim, ownIsFull ? new(0, victim.AbsoluteUri) : _elsewhere);
        }

        var own = await h.AddFeedAsync("http://www.victim.example/feed/a"); // one host with and without www.
        var other = await h.AddFeedAsync("http://other.example/feed/b", configure: f => f.SiteUrl = victim.AbsoluteUri);
        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        var (full, free) = ownIsFull ? (own, other) : (other, own);
        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(1, rows.Count(r => r.FeedId == full && r.State == ItemPageState.Kept)); // the 500th
        Assert.Equal(4, rows.Count(r => r.FeedId == full && r.State == ItemPageState.Skipped)); // the 501st and on
        Assert.Equal(5, rows.Count(r => r.FeedId == free && r.State == ItemPageState.Kept));
        Assert.Equal(6, site.Pages.Count());
    }

    [Theory]
    [InlineData(false)] // a feed that names the host gets the 429: the host's own feed goes on
    [InlineData(true)] // the host's own feed gets it: nobody asks on
    public async Task A_429_quiets_the_others_and_one_to_the_hosts_own_feed_quiets_all(bool toOwn)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://victim.example/p/{feed}{n}";
        var answer = site.Answer;
        site.Answer = context => context.Request.Path.Value!.StartsWith("/p/a", StringComparison.Ordinal)
            ? PageSite.Status(context, 429)
            : answer(context);
        const string own = "http://www.victim.example/feed/";
        var name = "http://victim.example/";

        // Feed "a" gets the 429, and its pages are read first.
        var first = await h.AddFeedAsync(toOwn ? own + "a" : "http://first.example/feed/a", configure: f => f.SiteUrl = name);
        await h.RunOnceAsync();
        var second = await h.AddFeedAsync(toOwn ? "http://second.example/feed/b" : own + "b", configure: f => f.SiteUrl = name);
        var third = await h.AddFeedAsync("http://third.example/feed/c", configure: f => f.SiteUrl = name);
        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(5, rows.Count(r => r.FeedId == first && r.State == ItemPageState.Skipped)); // the 429 and the 4 after it
        Assert.Equal(5, rows.Count(r => r.FeedId == second && r.State == (toOwn ? ItemPageState.Skipped : ItemPageState.Kept)));
        Assert.Equal(5, rows.Count(r => r.FeedId == third && r.State == ItemPageState.Skipped));
        Assert.Equal(toOwn ? 1 : 6, site.Pages.Count());
    }

    [Theory]
    [InlineData(true)] // the feed lives on the host that the redirect leads to
    [InlineData(false)] // it only names it
    public async Task A_redirected_request_counts_for_the_feeds_kind_at_the_host_it_arrives_at(bool own)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://hop.example/p/{feed}{n}";
        var answer = site.Answer;
        site.Answer = context => context.Request.Host.Host == "hop.example" && context.Request.Path != "/robots.txt"
            ? PageSite.Redirect(context, "http://victim.example" + context.Request.Path)
            : answer(context);
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        var victim = new Uri("http://victim.example/");
        var (mine, theirs) = own ? (new PageFeed(0, victim.AbsoluteUri), _elsewhere) : (_elsewhere, new(0, victim.AbsoluteUri));
        for (var i = 0; i < PageHosts.MaxRequests; i++)
        {
            if (i > 0)
            {
                hosts.Count(victim, mine); // 499 of the feed's kind
            }

            hosts.Count(victim, theirs); // 500 of the other kind, which do not matter
        }

        await h.AddFeedAsync(own ? "http://victim.example/feed/a" : "http://hop.example/feed/a",
            configure: f => f.SiteUrl = own ? "http://hop.example/" : victim.AbsoluteUri);
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(1, rows.Count(r => r.State == ItemPageState.Kept));
        Assert.Equal(4, rows.Count(r => r.State == ItemPageState.Skipped));
    }

    [Theory]
    [InlineData(true)] // the feed lives on the host that the redirect leads to: quiet for all
    [InlineData(false)] // it only names it: quiet for the others
    public async Task A_429_after_a_page_redirect_quiets_for_the_feeds_kind_at_the_host_it_arrives_at(bool own)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://hop.example/p/{feed}{n}";
        site.Answer = context => context.Request.Path == "/robots.txt" ? PageSite.Status(context, 404)
            : context.Request.Host.Host == "hop.example" ? PageSite.Redirect(context, "http://victim.example" + context.Request.Path)
            : PageSite.Status(context, 429);
        var victim = new Uri("http://victim.example/");
        await h.AddFeedAsync(own ? "http://victim.example/feed/a" : "http://hop.example/feed/a",
            configure: f => f.SiteUrl = own ? "http://hop.example/" : victim.AbsoluteUri);
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        Assert.Equal(!own, hosts.MayAsk(victim, new(0, victim.AbsoluteUri)));
        Assert.False(hosts.MayAsk(victim, _elsewhere));
    }

    [Theory]
    [InlineData(true, 404)] // the feed lives on the host that the redirect leads to
    [InlineData(false, 404)] // it only names it
    [InlineData(true, 429)]
    [InlineData(false, 429)]
    public async Task A_redirect_of_robots_txt_counts_and_quiets_for_the_feeds_kind_at_the_host_it_arrives_at(bool own, int status)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Link = "http://hop.example/p/{feed}{n}";
        var answer = site.Answer;
        site.Answer = context => context.Request.Host.Host == "victim.example" ? PageSite.Status(context, status)
            : context.Request.Path == "/robots.txt" ? PageSite.Redirect(context, "http://victim.example/robots.txt")
            : answer(context);
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        var victim = new Uri("http://victim.example/");
        var onVictim = new PageFeed(0, victim.AbsoluteUri);
        for (var i = 1; status == 404 && i < PageHosts.MaxRequests; i++)
        {
            hosts.Count(victim, own ? onVictim : _elsewhere); // 499 of the feed's kind
        }

        await h.AddFeedAsync(own ? "http://victim.example/feed/a" : "http://hop.example/feed/a",
            configure: f => f.SiteUrl = own ? "http://hop.example/" : victim.AbsoluteUri);
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        Assert.Single(site.Asked, a => a.StartsWith("victim.example/", StringComparison.Ordinal));
        // The request was the 500th of the feed's kind; a 429 quiets the others, and with the host's own feed everybody.
        Assert.Equal(!own, hosts.MayAsk(victim, onVictim));
        Assert.Equal(status == 404 && own, hosts.MayAsk(victim, _elsewhere));
    }

    [Theory]
    [InlineData(429, ItemPageState.Skipped, 5)] // "not now"
    [InlineData(403, ItemPageState.Refused, 0)] // "no": the feed is left alone
    public async Task Ten_answered_pages_stop_a_feed_after_403_and_not_after_429(int status, ItemPageState state, int added)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Answer = context => PageSite.Status(context, context.Request.Path == "/robots.txt" ? 404 : status);
        var feed = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        var store = h.Host.Services.GetRequiredService<PageStore>();
        foreach (var first in new[] { 1, 11 })
        {
            if (first > 1)
            {
                await ReadAgainAsync(h, site, first);
            }

            Assert.Equal(5, await store.AddNewAsync(Ct));
            for (var i = 0; i < 5; i++)
            {
                var (due, later) = (new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero));
                await h.SqlAsync(
                    $"""
                    UPDATE item_pages SET due_at = CASE WHEN item_id = (SELECT min(item_id) FROM item_pages WHERE checked_at IS NULL)
                        THEN {due} ELSE {later} END
                    WHERE checked_at IS NULL
                    """);
                await PageSite.Runner(h).RunOnceAsync(Ct);
                h.Clock!.Advance(TimeSpan.FromHours(25));
            }
        }

        Assert.Equal(10, site.Pages.Count());
        Assert.All(await PageSite.RowsAsync(db, feed), row => Assert.Equal(state, row.State));

        await ReadAgainAsync(h, site, 21);

        Assert.Equal(added, await store.AddNewAsync(Ct));
    }

    [Theory]
    [InlineData(ItemPageState.Skipped, 5)]
    [InlineData(ItemPageState.Refused, 0)]
    public async Task Skipped_pages_do_not_count_against_a_feed_and_refused_ones_do(ItemPageState state, int added)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Answer = context => context.Response.WriteAsync("User-agent: *\nDisallow: /");
        if (state == ItemPageState.Skipped)
        {
            var blog = new Uri("http://blog.example/");
            h.Host.Services.GetRequiredService<PageHosts>().TooMany(blog, new(0, blog.AbsoluteUri), null);
        }

        var feed = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        await PageSite.RunPagesAsync(h);
        await ReadAgainAsync(h, site, 11);
        await PageSite.RunPagesAsync(h);
        var rows = await PageSite.RowsAsync(db, feed);
        Assert.Equal(10, rows.Count(r => r.State == state));

        await ReadAgainAsync(h, site, 21);

        Assert.Equal(added, await h.Host.Services.GetRequiredService<PageStore>().AddNewAsync(Ct));
    }

    [Fact]
    public async Task A_host_gets_at_most_500_page_requests_in_24_hours()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        for (var i = 1; i < PageHosts.MaxRequests; i++)
        {
            hosts.Count(new Uri("https://www.blog.example./"), new(0, "http://blog.example/rss"));
        }

        var feed = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(1, rows.Count(r => r.State == ItemPageState.Kept)); // the 500th
        Assert.Equal(4, rows.Count(r => r.State == ItemPageState.Skipped));
        Assert.Single(site.Pages);

        h.Clock!.Advance(TimeSpan.FromHours(24));
        await ReadAgainAsync(h, site, 11);
        await PageSite.RunPagesAsync(h);

        Assert.Equal(6, (await PageSite.RowsAsync(db, feed)).Count(r => r.State == ItemPageState.Kept));
        Assert.Equal(2, site.Asked.Count(a => a.EndsWith("/robots.txt", StringComparison.Ordinal))); // read again after 24 hours
    }

    [Fact]
    public async Task A_feed_with_pages_waiting_or_with_10_results_and_none_kept_gets_no_new_rows_for_a_month()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        site.Answer = context => PageSite.Status(context, 404);
        var feed = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        var store = h.Host.Services.GetRequiredService<PageStore>();
        Assert.Equal(5, await store.AddNewAsync(Ct));

        await ReadAgainAsync(h, site, 11);
        Assert.Equal(0, await store.AddNewAsync(Ct)); // 5 wait
        await PageSite.RunPagesAsync(h);
        await ReadAgainAsync(h, site, 21);
        await PageSite.RunPagesAsync(h);
        Assert.Equal(10, (await PageSite.RowsAsync(db, feed)).Count);

        await ReadAgainAsync(h, site, 31);
        Assert.Equal(0, await store.AddNewAsync(Ct));

        h.Clock!.Advance(TimeSpan.FromDays(31));
        await ReadAgainAsync(h, site, 41);
        Assert.Equal(5, await store.AddNewAsync(Ct));
    }

    [Fact]
    public async Task A_claimed_page_that_never_comes_back_has_failed_and_one_given_back_is_asked_once()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var feed = await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        var store = h.Host.Services.GetRequiredService<PageStore>();
        await store.AddNewAsync(Ct);

        var back = (await store.ClaimAsync(TimeSpan.FromHours(1), Ct))!.Value;
        await store.GiveBackAsync(back, h.Now.AddMinutes(1), Ct);
        for (var i = 0; i < 4; i++)
        {
            Assert.NotEqual(back.Id, (await store.ClaimAsync(TimeSpan.FromHours(1), Ct))!.Value.Id);
        }

        h.Clock!.Advance(TimeSpan.FromHours(2));
        await PageSite.RunPagesAsync(h);

        var rows = await PageSite.RowsAsync(db, feed);
        Assert.Equal(4, rows.Count(r => r.State == ItemPageState.Failed && r.CheckedAt is not null)); // cut off, and never again
        Assert.Equal(ItemPageState.Kept, rows.Single(r => r.ItemId == back.Id).State);
        Assert.Single(site.Pages);

        // 5 more that never come back: 10 results, 1 kept, so the feed still counts. Without it the feed is left alone.
        await ReadAgainAsync(h, site, 11);
        await store.AddNewAsync(Ct);
        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(await store.ClaimAsync(TimeSpan.FromHours(1), Ct));
        }

        Assert.Null(await store.ClaimAsync(TimeSpan.FromHours(1), Ct));

        await ReadAgainAsync(h, site, 21);
        Assert.Equal(5, await store.AddNewAsync(Ct));

        await h.ExecuteAsync("DELETE FROM item_pages WHERE checked_at IS NULL");
        await h.ExecuteAsync("UPDATE item_pages SET state = 'failed', text = NULL WHERE state = 'kept'");
        await ReadAgainAsync(h, site, 31);
        Assert.Equal(0, await store.AddNewAsync(Ct));
    }

    [Fact]
    public async Task A_page_that_a_shutdown_cuts_off_is_not_asked_for_again()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var answer = site.Answer;
        site.Answer = async context =>
        {
            if (context.Request.Path == "/p/a6" && !shutdown.IsCancellationRequested) // a second request is answered, and counted
            {
                await shutdown.CancelAsync();
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }

            await answer(context);
        };
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PageSite.Runner(h).RunOnceAsync(shutdown.Token));
        h.Clock!.Advance(TimeSpan.FromHours(2));
        await PageSite.RunPagesAsync(h);

        Assert.Equal(1, site.Pages.Count(p => p.EndsWith("/p/a6", StringComparison.Ordinal)));
        var rows = await PageSite.RowsAsync(db);
        Assert.Equal(ItemPageState.Failed, rows[0].State); // the newest item: stored first, read first
        Assert.Equal(4, rows.Count(r => r.State == ItemPageState.Kept));
    }

    [Fact]
    public async Task A_page_that_hangs_delays_no_other_host_and_its_own_hosts_feed_goes_first_after_it()
    {
        using var h = await FetchHarness.CreateAsync(db, systemClock: true, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = site.Answer;
        site.Answer = async context =>
        {
            if (context.Request.Path.StartsWithSegments("/p"))
            {
                asked.TrySetResult();
                await release.Task;
            }

            await answer(context);
        };
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        var pass = PageSite.Runner(h).RunOnceAsync(Ct);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        var other = await h.AddFeedAsync("http://other.example/feed/b");
        var same = await h.AddFeedAsync("http://blog.example/feed/c");
        await h.RunOnceAsync();

        Assert.Equal(6, (await h.ItemsAsync(other)).Count); // read while the page hangs
        var waiting = await h.FeedAsync(same);
        Assert.Null(waiting.LastFetchedAt);
        Assert.InRange(waiting.NextFetchAt - h.Now, TimeSpan.Zero, TimeSpan.FromSeconds(5));

        release.SetResult();
        Assert.False(await pass);
        Assert.Single(site.Pages); // the other 4 went back: the feed of this host waits
        await h.SqlAsync($"UPDATE feeds SET next_fetch_at = {h.Now.AddSeconds(-1)} WHERE last_fetched_at IS NULL");
        await h.RunOnceAsync();

        Assert.Equal(6, (await h.ItemsAsync(same)).Count);
        Assert.Single(site.Pages);
    }

    [Fact]
    public async Task Two_runners_never_ask_for_one_page_twice()
    {
        using var first = await FetchHarness.CreateAsync(db, names: true);
        using var second = await FetchHarness.CreateAsync(db, sharedClock: first.Clock, names: true);
        await using var site = await PageSite.StartAsync();
        first.NamesPort = second.NamesPort = site.Port;
        for (var i = 0; i < 8; i++)
        {
            await first.AddFeedAsync($"http://blog{i}.example/feed/a");
        }

        await first.RunUntilIdleAsync();
        await first.Host.Services.GetRequiredService<PageStore>().AddNewAsync(Ct);

        await Task.WhenAll(PageSite.RunPagesAsync(first), PageSite.RunPagesAsync(second));

        Assert.Equal(40, site.Pages.Count());
        Assert.Equal(40, site.Pages.Distinct().Count());
        Assert.All(await PageSite.RowsAsync(db), row => Assert.Equal(ItemPageState.Kept, row.State));
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData("false", 0)]
    public async Task The_switch_stops_the_rows_and_the_requests(string? readPages, int expected)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true, settings: new() { ["Fetching:ReadPages"] = readPages });
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        var worker = h.Host.Services.GetServices<IHostedService>().OfType<PageWorker>().Single();

        await worker.StartAsync(Ct);
        for (var i = 0; i < 200 && site.Pages.Count() < 5; i++)
        {
            if (expected == 0 && i == 25)
            {
                break;
            }

            await Task.Delay(20, Ct);
        }

        await worker.StopAsync(Ct);

        Assert.Equal(expected, site.Pages.Count());
        Assert.Equal(expected, (await PageSite.RowsAsync(db)).Count);
    }

    // The header as a site sends it, through the real client. A date is given as minutes from now.
    [Theory]
    [InlineData("60", 60)]
    [InlineData("7200", 120)]
    [InlineData("0", 60)]
    [InlineData("date:180", 180)]
    [InlineData("date:-180", 60)] // in the past
    [InlineData("999999999", 1440)]
    [InlineData("99999999999999999999", 1440)] // no number that can be read
    [InlineData("soon", 1440)]
    [InlineData(null, 1440)]
    public async Task The_host_is_quiet_for_the_time_that_Retry_After_names(string? header, int minutes)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var value = header?.StartsWith("date:", StringComparison.Ordinal) == true
            ? h.Now.AddMinutes(int.Parse(header[5..], null)).ToString("R", null)
            : header;
        site.Answer = context =>
        {
            if (context.Request.Path == "/robots.txt")
            {
                return PageSite.Status(context, 404);
            }

            context.Response.Headers.RetryAfter = value;
            return PageSite.Status(context, 429);
        };
        var feed = new PageFeed(await h.AddFeedAsync("http://blog.example/feed/a"), "http://blog.example/feed/a");
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        var blog = new Uri("http://blog.example/");
        h.Clock!.Advance(TimeSpan.FromMinutes(minutes - 1));
        Assert.False(hosts.MayAsk(blog, feed));
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(hosts.MayAsk(blog, feed));
        Assert.Single(site.Pages);
    }

    [Theory]
    [InlineData("60", true, 30, 61)]
    [InlineData(null, true, 23 * 60, (24 * 60) + 1)]
    [InlineData("60", false, 23 * 60, (24 * 60) + 1)] // a feed that only names the host: the header opens nothing
    public async Task The_pages_of_a_quiet_host_are_skipped_without_a_request_and_asked_for_afterwards(
        string? header, bool own, int quietAt, int openAt)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        var says429 = true;
        site.Answer = context =>
        {
            if (!says429 || context.Request.Path == "/robots.txt")
            {
                return answer(context);
            }

            context.Response.Headers.RetryAfter = header;
            return PageSite.Status(context, 429);
        };
        site.Link = "http://blog.example/p/{feed}{n}";
        await h.AddFeedAsync(own ? "http://blog.example/feed/a" : "http://other.example/feed/a",
            configure: f => f.SiteUrl = "http://blog.example/");
        await h.RunOnceAsync();
        await PageSite.RunPagesAsync(h);
        says429 = false;
        var start = h.Now;

        h.Clock!.Advance(TimeSpan.FromMinutes(quietAt - 20));
        await ReadAgainAsync(h, site, 11); // 20 minutes more
        await PageSite.RunPagesAsync(h);
        Assert.Equal(TimeSpan.FromMinutes(quietAt), h.Now - start);
        Assert.Single(site.Pages);
        Assert.Equal(10, (await PageSite.RowsAsync(db)).Count(r => r.State == ItemPageState.Skipped)); // the 429 too

        h.Clock.Advance(TimeSpan.FromMinutes(openAt - quietAt - 20));
        await ReadAgainAsync(h, site, 21);
        await PageSite.RunPagesAsync(h);
        Assert.Equal(6, site.Pages.Count());
    }

    [Theory]
    [InlineData(429, "60", 2, 5)]
    [InlineData(429, null, 1, 0)] // asked again after 24 hours
    [InlineData(503, "60", 1, 0)] // Retry-After counts on a 429 only: asked again after 24 hours
    public async Task A_robots_txt_that_answered_429_is_asked_again_when_the_site_says(int status, string? header, int files, int pages)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        var says429 = true;
        site.Answer = context =>
        {
            if (!says429 || context.Request.Path != "/robots.txt")
            {
                return answer(context);
            }

            context.Response.Headers.RetryAfter = header;
            return PageSite.Status(context, status);
        };
        await h.AddFeedAsync("http://blog.example/feed/a");
        await h.RunOnceAsync();
        await PageSite.RunPagesAsync(h);
        says429 = false;

        h.Clock!.Advance(TimeSpan.FromMinutes(39));
        await ReadAgainAsync(h, site, 11); // 59 minutes after the 429
        await PageSite.RunPagesAsync(h);
        Assert.Equal(["blog.example/robots.txt"], site.Asked);

        await ReadAgainAsync(h, site, 21);
        await PageSite.RunPagesAsync(h);
        Assert.Equal(files, site.Asked.Count(a => a == "blog.example/robots.txt"));
        Assert.Equal(pages, site.Pages.Count());
    }

    [Theory]
    [InlineData("/p/", true)] // a page redirect ends in the 429
    [InlineData("/p/", false)]
    [InlineData("/robots.txt", true)] // a redirect of robots.txt does
    [InlineData("/robots.txt", false)]
    public async Task The_time_that_a_429_names_holds_after_a_redirect_for_the_hosts_own_feed_only(string redirected, bool own)
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        await using var site = await PageSite.StartAsync();
        h.NamesPort = site.Port;
        var answer = site.Answer;
        site.Answer = context =>
        {
            if (context.Request.Host.Host == "victim.example")
            {
                context.Response.Headers.RetryAfter = "60";
                return PageSite.Status(context, 429);
            }

            return context.Request.Path.Value!.StartsWith(redirected, StringComparison.Ordinal)
                ? PageSite.Redirect(context, "http://victim.example" + context.Request.Path)
                : answer(context);
        };
        var victim = new Uri("http://victim.example/");
        site.Link = "http://hop.example/p/{feed}{n}";
        var address = own ? "http://victim.example/feed/a" : "http://hop.example/feed/a";
        var feed = new PageFeed(
            await h.AddFeedAsync(address, configure: f => f.SiteUrl = own ? "http://hop.example/" : victim.AbsoluteUri), address);
        await h.RunOnceAsync();

        await PageSite.RunPagesAsync(h);

        var hosts = h.Host.Services.GetRequiredService<PageHosts>();
        h.Clock!.Advance(TimeSpan.FromMinutes(59));
        Assert.False(hosts.MayAsk(victim, feed));
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(own, hosts.MayAsk(victim, feed));
        h.Clock.Advance(TimeSpan.FromHours(22));
        Assert.Equal(own, hosts.MayAsk(victim, feed));
        Assert.False(hosts.MayAsk(victim, _elsewhere)); // a day for those that only name it, whoever got the 429
        h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True(hosts.MayAsk(victim, feed));
        Assert.True(hosts.MayAsk(victim, _elsewhere));
    }

    /// <summary>Postgres only. The test of two runners needs two claims to meet by chance; here the row is held.</summary>
    [Fact]
    public async Task A_claim_passes_a_page_that_another_runner_holds()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await h.AddFeedAsync("http://blog.example/feed", due: TimeSpan.FromDays(1));
        var ids = new List<long>();
        await using (var context = db.NewContext())
        {
            foreach (var guid in new[] { "one", "two" })
            {
                var item = new Item
                {
                    FeedId = feed,
                    Guid = guid,
                    Title = guid,
                    Text = "Short.",
                    PublishedAt = h.Now,
                    FirstSeenAt = h.Now,
                    ContentHash = [1],
                };
                context.Items.Add(item);
                await context.SaveChangesAsync(Ct);
                context.ItemPages.Add(new ItemPage { ItemId = item.Id, FeedId = feed, DueAt = h.Now.AddMinutes(ids.Count - 2) });
                await context.SaveChangesAsync(Ct);
                ids.Add(item.Id);
            }
        }

        await using var other = db.NewContext();
        await using var held = await other.Database.BeginTransactionAsync(Ct);
        await other.ItemPages.Where(p => p.ItemId == ids[0]).ExecuteUpdateAsync(set => set.SetProperty(p => p.CheckedAt, h.Now), Ct);
        var claiming = h.Host.Services.GetRequiredService<PageStore>().ClaimAsync(TimeSpan.FromMinutes(5), Ct);
        await Task.WhenAny(claiming, Task.Delay(TimeSpan.FromSeconds(2), Ct)); // without the lock text it waits for the held row
        await held.CommitAsync(Ct);

        Assert.Equal(ids[1], Assert.NotNull(await claiming).Id);
    }

    [Fact]
    public async Task A_page_result_after_the_lease_is_gone_is_dropped()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await h.AddFeedAsync("http://blog.example/feed", due: TimeSpan.FromDays(1));
        await using (var context = db.NewContext())
        {
            var item = new Item
            {
                FeedId = feed,
                Guid = "one",
                Title = "One",
                Text = "Short.",
                PublishedAt = h.Now,
                FirstSeenAt = h.Now,
                ContentHash = [1],
            };
            context.Items.Add(item);
            await context.SaveChangesAsync(Ct);
            context.ItemPages.Add(new ItemPage { ItemId = item.Id, FeedId = feed, DueAt = h.Now });
            await context.SaveChangesAsync(Ct);
        }

        var store = h.Host.Services.GetRequiredService<PageStore>();
        var claim = Assert.NotNull(await store.ClaimAsync(TimeSpan.FromMinutes(5), Ct));
        var other = claim.LeaseUntil.AddHours(1);
        await h.SqlAsync($"UPDATE item_pages SET locked_until = {other}");

        await store.SaveAsync(claim, ItemPageState.Kept, "The page.", Ct);
        await store.GiveBackAsync(claim, h.Now.AddDays(1), Ct);

        var row = Assert.Single(await PageSite.RowsAsync(db, feed));
        Assert.Equal((ItemPageState.Failed, null, h.Now, other), (row.State, row.Text, row.DueAt, row.LockedUntil!.Value));
    }

    /// <summary>The next read of every feed, with 6 new items numbered from <paramref name="first"/>.</summary>
    private static async Task ReadAgainAsync(FetchHarness h, PageSite site, int first)
    {
        site.Items = (first, 6);
        h.Clock!.Advance(TimeSpan.FromMinutes(20));
        await h.MakeDueAsync();
        Assert.True(await h.RunOnceAsync());
    }
}
