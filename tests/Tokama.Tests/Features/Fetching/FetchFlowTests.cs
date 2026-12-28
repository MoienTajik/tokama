using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Fetching;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>
/// The fetcher end to end, against a real database and a local HTTP server, on a fake clock. Each
/// test calls <c>RunOnceAsync</c> itself; the host is never started.
/// </summary>
public sealed class FetchFlowTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _t = FetchHarness.Start;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Canonical(LocalHttpServer server, string path) => FetchHarness.Canonical(server.Url(path));

    [Fact]
    public async Task The_first_fetch_stores_the_items_and_the_feed_state()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            ctx.Response.ContentType = "application/rss+xml";
            ctx.Response.Headers.ETag = "\"v1\"";
            ctx.Response.Headers.LastModified = "Mon, 21 Dec 2026 11:00:00 GMT";
            return ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-3)), ("b", "Beta", _t.AddHours(-2)), ("c", "Gamma", _t.AddHours(-1))), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        Assert.True(await h.RunOnceAsync());

        var items = await h.ItemsAsync(id);
        Assert.Equal(["a", "b", "c"], items.Select(i => i.Guid));
        var alpha = items[0];
        Assert.Equal("https://site.example/a", alpha.Url);
        Assert.Equal("https://site.example/a", alpha.CanonicalUrl);
        Assert.Equal("Alpha", alpha.Title);
        Assert.Equal("Text of a", alpha.Text);
        Assert.Null(alpha.Author);
        Assert.Equal(_t.AddHours(-3), alpha.PublishedAt);
        Assert.Equal(_t, alpha.FirstSeenAt);
        Assert.Equal(32, alpha.ContentHash.Length);

        var feed = await h.FeedAsync(id);
        Assert.Equal("Test feed", feed.Title);
        Assert.Equal("https://site.example/", feed.SiteUrl);
        Assert.Equal("\"v1\"", feed.Etag);
        Assert.Equal("Mon, 21 Dec 2026 11:00:00 GMT", feed.LastModified);
        Assert.Equal(_t, feed.LastFetchedAt);
        Assert.Equal(TimeSpan.FromHours(1), feed.FetchInterval);
        Assert.Equal(_t.AddHours(1), feed.NextFetchAt);
        Assert.Null(feed.LockedUntil);
        Assert.Equal(0, feed.ConsecutiveErrors);
        Assert.Null(feed.LastErrorKind);
        Assert.Equal(FeedStatus.Active, feed.Status);

        Assert.False(await h.RunOnceAsync()); // not due again yet
    }

    [Fact]
    public async Task A_feed_stores_at_most_300_new_items_in_24_hours()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        var listed = Enumerable.Empty<int>();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(
            FeedXml.Rss([.. listed.Select(n => ($"{n}", $"Item {n}", _t.AddDays(-3).AddSeconds(n)))]), Ct))); // a higher number is newer
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        async Task<HashSet<int>> FetchAsync(IEnumerable<int> items)
        {
            listed = items;
            await h.MakeDueAsync();
            Assert.True(await h.RunOnceAsync());
            h.Clock!.Advance(TimeSpan.FromMinutes(20));
            return [.. (await h.ItemsAsync(id)).Select(i => int.Parse(i.Guid, CultureInfo.InvariantCulture))];
        }

        Assert.Equal(90, (await FetchAsync(Enumerable.Range(0, 90))).Count);
        Assert.Equal(180, (await FetchAsync(Enumerable.Range(90, 90))).Count);
        Assert.Equal(270, (await FetchAsync(Enumerable.Range(180, 90))).Count);

        // 40 stored items, all newer than the 40 unseen ones: they use none of the 30 that are left.
        var stored = await FetchAsync([.. Enumerable.Range(230, 40), .. Enumerable.Range(-40, 40)]);
        Assert.Equal(300, stored.Count);
        Assert.Equal(Enumerable.Range(-30, 30), stored.Where(n => n < 0).Order()); // the newest of the unseen

        Assert.Equal(300, (await FetchAsync(Enumerable.Range(1000, 200))).Count);

        // 24 hours after the first fetch, its 90 items no longer count.
        h.Clock!.SetUtcNow(_t.AddHours(24));
        Assert.Equal(390, (await FetchAsync(Enumerable.Range(2000, 200))).Count);

        // Another feed has its own 300: the full one takes nothing from it. The full one is due again too, so the new one
        // has its own host.
        h.NamesPort = server.Port;
        var other = await h.AddFeedAsync("http://other.example/feed");
        Assert.True(await h.RunOnceAsync());
        Assert.Equal(200, (await h.ItemsAsync(other)).Count);
    }

    [Fact]
    public async Task A_first_read_as_large_as_one_fetch_stores_does_not_stop_the_feed_for_a_day()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var count = 200;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(
            FeedXml.Rss([.. Enumerable.Range(0, count).Select(n => ($"{n}", $"Item {n}", _t.AddDays(-3).AddSeconds(n)))]), Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));
        Assert.True(await h.RunOnceAsync());

        count = 201;
        h.Clock!.Advance(TimeSpan.FromHours(1));
        await h.MakeDueAsync();
        Assert.True(await h.RunOnceAsync());

        Assert.Equal(201, (await h.ItemsAsync(id)).Count);
    }

    [Fact]
    public async Task Posts_that_the_daily_limit_left_out_come_when_there_is_room_again()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var count = 200;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            var etag = $"\"{count}\"";
            if (ctx.Request.Headers.IfNoneMatch.ToString() == etag)
            {
                ctx.Response.StatusCode = 304;
                return Task.CompletedTask;
            }

            ctx.Response.Headers.ETag = etag;
            return ctx.Response.WriteAsync(
                FeedXml.Rss([.. Enumerable.Range(0, count).Select(n => ($"{n}", $"Item {n}", _t.AddDays(-3).AddSeconds(n)))]), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        async Task<int> FetchAsync()
        {
            await h.MakeDueAsync();
            Assert.True(await h.RunOnceAsync());
            return (await h.ItemsAsync(id)).Count;
        }

        Assert.Equal(200, await FetchAsync());
        count = 350; // 150 new posts on the first day, and then the feed is quiet
        h.Clock!.Advance(TimeSpan.FromHours(1));
        Assert.Equal(300, await FetchAsync());
        Assert.Null((await h.FeedAsync(id)).Etag); // the next read must bring the whole list again

        h.Clock.SetUtcNow(_t.AddHours(25));
        Assert.Equal(350, await FetchAsync());
        Assert.Equal("\"350\"", (await h.FeedAsync(id)).Etag); // nothing is left out now, so the next read can be a 304
    }

    [Fact]
    public async Task A_second_fetch_sends_the_stored_validators_and_a_304_adds_nothing()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var seen = new List<(string? NoneMatch, string? Since)>();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            var noneMatch = ctx.Request.Headers.IfNoneMatch.ToString();
            var since = ctx.Request.Headers.IfModifiedSince.ToString();
            lock (seen)
            {
                seen.Add((noneMatch, since));
            }

            if (noneMatch.Length > 0)
            {
                ctx.Response.StatusCode = 304;
                return Task.CompletedTask;
            }

            ctx.Response.Headers.ETag = "\"v1\"";
            ctx.Response.Headers.LastModified = "Mon, 21 Dec 2026 11:00:00 GMT";
            return ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));
        await h.RunOnceAsync();
        var firstNext = (await h.FeedAsync(id)).NextFetchAt;

        h.Clock!.SetUtcNow(firstNext);
        await h.RunOnceAsync();

        Assert.Equal(("", ""), seen[0]);
        Assert.Equal(("\"v1\"", "Mon, 21 Dec 2026 11:00:00 GMT"), seen[1]);
        Assert.Single(await h.ItemsAsync(id));
        var feed = await h.FeedAsync(id);
        Assert.Equal(firstNext, feed.LastFetchedAt);
        Assert.Equal(firstNext.AddHours(1), feed.NextFetchAt);
        Assert.Equal("\"v1\"", feed.Etag);
        Assert.Equal("Test feed", feed.Title);
        Assert.Equal(0, feed.ConsecutiveErrors);
    }

    [Fact]
    public async Task A_changed_feed_adds_only_new_items_and_the_same_content_twice_adds_none()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var body = FeedXml.Rss(("a", "Alpha", _t.AddHours(-3)), ("b", "Beta", _t.AddHours(-2)));
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(body, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));
        await h.RunOnceAsync();
        var original = await h.ItemsAsync(id);

        await h.AdvanceToNextFetchAsync(id);
        await h.RunOnceAsync(); // the server ignores validators and sends the same content
        Assert.Equal(original.Select(i => i.Id), (await h.ItemsAsync(id)).Select(i => i.Id));
        var second = await h.FeedAsync(id);
        Assert.Null(second.LastErrorKind); // a refused duplicate insert would be saved as an error
        Assert.Equal(0, second.ConsecutiveErrors);

        body = FeedXml.Rss(("c", "Gamma", _t.AddHours(-1)), ("a", "Alpha, retitled", _t.AddHours(-3)), ("b", "Beta", _t.AddHours(-2)));
        await h.AdvanceToNextFetchAsync(id);
        await h.RunOnceAsync();

        var after = await h.ItemsAsync(id);
        Assert.Equal(["a", "b", "c"], after.Select(i => i.Guid));
        Assert.Equal("Alpha", after[0].Title); // an existing item is never updated
    }

    [Fact]
    public async Task A_410_marks_the_feed_gone_and_it_is_never_fetched_again()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            ctx.Response.StatusCode = 410;
            return Task.CompletedTask;
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal(FeedStatus.Gone, feed.Status);
        Assert.Equal("http_410", feed.LastErrorKind);
        Assert.Equal(1, feed.ConsecutiveErrors);
        Assert.Null(feed.LastFetchedAt);
        Assert.Null(feed.LockedUntil);

        h.Clock!.Advance(TimeSpan.FromDays(3));
        Assert.False(await h.RunOnceAsync());
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Errors_back_off_from_1_to_24_hours_and_the_feed_is_failing_from_the_tenth()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var healthy = false;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            if (healthy)
            {
                return ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct);
            }

            ctx.Response.StatusCode = 500;
            return Task.CompletedTask;
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        var delays = new List<double>();
        for (var n = 1; n <= 10; n++)
        {
            var before = h.Clock!.GetUtcNow();
            await h.RunOnceAsync();
            var feed = await h.FeedAsync(id);
            delays.Add((feed.NextFetchAt - before).TotalHours);
            Assert.Equal(n, feed.ConsecutiveErrors);
            Assert.Equal("http_500", feed.LastErrorKind);
            Assert.Equal(n >= 10 ? FeedStatus.Failing : FeedStatus.Active, feed.Status);
            Assert.Null(feed.LastFetchedAt); // an error never sets it
            await h.AdvanceToNextFetchAsync(id);
        }

        Assert.Equal([1, 2, 4, 8, 16, 24, 24, 24, 24, 24], delays);

        // A failing feed is still fetched, and a healthy answer clears everything.
        healthy = true;
        await h.RunOnceAsync();
        var recovered = await h.FeedAsync(id);
        Assert.Equal(FeedStatus.Active, recovered.Status);
        Assert.Equal(0, recovered.ConsecutiveErrors);
        Assert.Null(recovered.LastErrorKind);
        Assert.Equal(h.Clock!.GetUtcNow(), recovered.LastFetchedAt);
    }

    [Theory]
    [InlineData(7200, 2)]
    [InlineData(259_200, 24)]
    public async Task A_429_waits_for_retry_after_but_never_more_than_24_hours(int retryAfter, int expectedHours)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            ctx.Response.StatusCode = 429;
            ctx.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal("http_429", feed.LastErrorKind);
        Assert.Equal(_t.AddHours(expectedHours), feed.NextFetchAt);
    }

    [Fact]
    public async Task Cache_control_max_age_raises_the_interval()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            ctx.Response.Headers.CacheControl = "public, max-age=7200";
            return ctx.Response.WriteAsync(
                FeedXml.Rss(("a", "A", _t.AddMinutes(-30)), ("b", "B", _t.AddMinutes(-60)), ("c", "C", _t.AddMinutes(-90))), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal(TimeSpan.FromHours(2), feed.FetchInterval);
        Assert.Equal(_t.AddHours(2), feed.NextFetchAt);
    }

    [Theory]
    [InlineData("not_found", "http_404")]
    [InlineData("html", "parse")]
    [InlineData("ftp", "invalid_url")]
    [InlineData("closed", "network")]
    [InlineData("private", "blocked")]
    public async Task Each_kind_of_failure_is_stored_as_its_kind(string scenario, string expectedKind)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/404", ctx =>
            {
                ctx.Response.StatusCode = 404;
                return Task.CompletedTask;
            });
            app.MapGet("/html", ctx =>
            {
                ctx.Response.ContentType = "text/html";
                return ctx.Response.WriteAsync("<html><body>Not a feed</body></html>", Ct);
            });
        });
        string url;
        switch (scenario)
        {
            case "not_found":
                url = Canonical(server, "/404");
                break;
            case "html":
                url = Canonical(server, "/html");
                break;
            case "ftp":
                url = "ftp://x.example/f";
                break;
            case "private":
                url = "http://10.0.0.1/feed";
                break;
            default:
                await using (var gone = await LocalHttpServer.StartAsync(_ => { }))
                {
                    url = Canonical(gone, "/feed");
                }

                break;
        }

        var id = await h.AddFeedAsync(url);

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal(expectedKind, feed.LastErrorKind);
        Assert.Equal(1, feed.ConsecutiveErrors);
        if (scenario == "ftp")
        {
            Assert.Equal(0, server.Requests);
        }
    }

    [Fact]
    public async Task The_feed_title_and_site_are_updated_when_given_and_kept_when_not()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var body = "";
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(body, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"), configure: f =>
        {
            f.Title = "Stored title";
            f.SiteUrl = "https://stored.example/";
        });

        // No title, and a channel link that is not a web address: both stored values stay.
        body = """<?xml version="1.0"?><rss version="2.0"><channel><link>javascript:alert(1)</link><item><title>x</title></item></channel></rss>""";
        await h.RunOnceAsync();
        var kept = await h.FeedAsync(id);
        Assert.Equal("Stored title", kept.Title);
        Assert.Equal("https://stored.example/", kept.SiteUrl);

        body = """<?xml version="1.0"?><rss version="2.0"><channel><title>Tom &amp; Jerry &lt;b&gt;News&lt;/b&gt;</title><link>https://new.example/home</link><item><title>x</title></item></channel></rss>""";
        await h.AdvanceToNextFetchAsync(id);
        await h.RunOnceAsync();
        var updated = await h.FeedAsync(id);
        Assert.Equal("Tom & Jerry News", updated.Title);
        Assert.Equal("https://new.example/home", updated.SiteUrl);
    }

    [Fact]
    public async Task A_result_saved_after_its_lease_expired_is_discarded()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var release = new TaskCompletionSource();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", async ctx =>
        {
            await release.Task;
            ctx.Response.Headers.ETag = "\"v1\"";
            await ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"), configure: f => f.Etag = "\"stored\"");
        var before = await h.FeedAsync(id);

        var run = h.RunOnceAsync();
        while (server.Requests == 0)
        {
            await Task.Delay(10, Ct);
        }

        // Another worker now owns the row: the lease holds another value.
        var taken = (await h.FeedAsync(id)).LockedUntil!.Value.AddMinutes(10);
        await h.SqlAsync($"UPDATE feeds SET locked_until = {taken} WHERE id = {id}");
        var other = (await h.FeedAsync(id)).LockedUntil;
        release.SetResult();
        await run;

        Assert.Empty(await h.ItemsAsync(id));
        var after = await h.FeedAsync(id);
        Assert.Equal("\"stored\"", after.Etag);
        Assert.Equal(before.NextFetchAt, after.NextFetchAt);
        Assert.Null(after.LastFetchedAt);
        Assert.Equal(other, after.LockedUntil);
        Assert.Contains(h.Logs.Lines, l => l.Contains($"Discarded the result for feed {id}: its lease expired", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Feeds_that_are_not_worth_fetching_are_never_claimed()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{**path}", ctx => ctx.Response.WriteAsync(FeedXml.Rss(), Ct)));
        await h.AddFeedAsync(Canonical(server, "/nobody"), subscribed: false);
        await h.AddFeedAsync(Canonical(server, "/gone"), status: FeedStatus.Gone);
        await h.AddFeedAsync(Canonical(server, "/later"), due: TimeSpan.FromMinutes(5));
        await h.AddFeedAsync(Canonical(server, "/leased"), configure: f => f.LockedUntil = _t.AddMinutes(1));

        Assert.False(await h.RunOnceAsync());
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task A_revived_feed_sends_its_old_validators_and_a_304_is_an_ordinary_success()
    {
        using var h = await FetchHarness.CreateAsync(db);
        string? noneMatch = null;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            noneMatch = ctx.Request.Headers.IfNoneMatch.ToString();
            ctx.Response.StatusCode = 304;
            return Task.CompletedTask;
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"), status: FeedStatus.Gone, configure: f =>
        {
            f.LastErrorKind = "http_410";
            f.ConsecutiveErrors = 3;
            f.Etag = "\"old\"";
            f.Title = "Old title";
            f.LastFetchedAt = _t.AddDays(-30);
        });
        Assert.False(await h.RunOnceAsync()); // gone: never claimed

        // What Feeds does to bring a feed back: one guarded update.
        await h.SqlAsync(
            $"UPDATE feeds SET status = 'active', next_fetch_at = {_t}, fetch_interval = {TimeSpan.FromHours(1)}, consecutive_errors = 0, last_error_kind = NULL WHERE id = {id} AND status = 'gone'");
        Assert.True(await h.RunOnceAsync());

        Assert.Equal("\"old\"", noneMatch);
        var feed = await h.FeedAsync(id);
        Assert.Equal(FeedStatus.Active, feed.Status);
        Assert.Equal(0, feed.ConsecutiveErrors);
        Assert.Null(feed.LastErrorKind);
        Assert.Equal(_t, feed.LastFetchedAt);
        Assert.Equal("Old title", feed.Title);
        Assert.Equal("\"old\"", feed.Etag);
    }

    [Fact]
    public async Task A_feed_that_was_merged_and_is_revived_merges_again_and_the_target_is_unchanged()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/old", ctx =>
            {
                ctx.Response.StatusCode = 301;
                ctx.Response.Headers.Location = "/target";
                return Task.CompletedTask;
            });
            app.MapGet("/target", ctx => ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct));
        });
        var target = await h.AddFeedAsync(Canonical(server, "/target"), due: TimeSpan.FromDays(1), subscribed: false);
        var old = await h.AddFeedAsync(Canonical(server, "/old"), subscribed: false, configure: f =>
        {
            f.Status = FeedStatus.Gone;
            f.LastErrorKind = "http_301";
            f.ConsecutiveErrors = 1;
        });
        await h.SubscribeAsync(old);
        var targetBefore = await h.FeedAsync(target);
        await h.SqlAsync(
            $"UPDATE feeds SET status = 'active', next_fetch_at = {_t}, fetch_interval = {TimeSpan.FromHours(1)}, consecutive_errors = 0, last_error_kind = NULL WHERE id = {old} AND status = 'gone'");

        await h.RunOnceAsync();

        Assert.Equal([target], await h.FollowedAsync());
        var merged = await h.FeedAsync(old);
        Assert.Equal(FeedStatus.Gone, merged.Status);
        Assert.Equal("http_301", merged.LastErrorKind);
        Assert.Equal(1, merged.ConsecutiveErrors);
        Assert.Equivalent(targetBefore, await h.FeedAsync(target));
        Assert.Empty(await h.ItemsAsync(target));
    }

    [Fact]
    public async Task A_new_address_that_another_writer_takes_before_the_save_is_merged()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/old", ctx =>
            {
                ctx.Response.StatusCode = 301;
                ctx.Response.Headers.Location = "/target";
                return Task.CompletedTask;
            });
            app.MapGet("/target", ctx => ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct));
        });
        var writer = new TakesTheAddress(db, Canonical(server, "/target"));
        using var h = await FetchHarness.CreateAsync(db, services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(writer)));
        var old = await h.AddFeedAsync(Canonical(server, "/old"), subscribed: false);
        await h.SubscribeAsync(old);
        writer.Armed = true;

        await h.RunOnceAsync();

        var taken = Assert.NotNull(writer.FeedId);
        Assert.Equal(1, writer.Transactions); // one try: the save saw the other writer's feed
        Assert.Equal([taken], await h.FollowedAsync());
        var feed = await h.FeedAsync(old);
        Assert.Equal((FeedStatus.Gone, ErrorKinds.Merged), (feed.Status, feed.LastErrorKind));
    }

    /// <summary>Once armed, stores a feed with the address just before the next transaction starts.</summary>
    private sealed class TakesTheAddress(TestDb db, string url) : DbTransactionInterceptor
    {
        public bool Armed { get; set; }

        public long? FeedId { get; private set; }

        public int Transactions { get; private set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Transactions++;
                if (FeedId is null)
                {
                    await using var context = db.NewContext();
                    var feed = new Feed { Url = url, NextFetchAt = _t.AddDays(1), FetchInterval = TimeSpan.FromHours(1), CreatedAt = _t };
                    context.Feeds.Add(feed);
                    await context.SaveChangesAsync(cancellationToken);
                    FeedId = feed.Id;
                }
            }

            return result;
        }
    }

    [Fact]
    public async Task A_nul_character_in_any_field_is_removed_and_the_item_is_stored()
    {
        using var h = await FetchHarness.CreateAsync(db);
        const string json = """
            {"version":"https://jsonfeed.org/version/1.1","title":"Fee\u0000d","home_page_url":"https://site.example/",
             "items":[{"id":"i\u0000d","url":"https://site.example/a\u0000b","title":"Ti\u0000tle","authors":[{"name":"Au\u0000thor"}],
                       "content_html":"<p>Bo\u0000dy</p>"}]}
            """;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(json, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        var item = Assert.Single(await h.ItemsAsync(id));
        Assert.All(new[] { item.Guid, item.Url, item.CanonicalUrl, item.Title, item.Author, item.Text }, v => Assert.DoesNotContain('\0', v ?? ""));
        Assert.Equal("Title", item.Title);
        Assert.Equal("Author", item.Author);
        Assert.Equal("Body", item.Text);
        Assert.Equal("Feed", (await h.FeedAsync(id)).Title);
    }

    [Fact]
    public async Task A_numeric_entity_for_a_surrogate_stays_text_and_the_item_is_stored()
    {
        using var h = await FetchHarness.CreateAsync(db);
        const string rss = """<?xml version="1.0"?><rss version="2.0"><channel><title>T</title><item><title>x</title><guid>g</guid><description>bad &amp;#xD800; here</description></item></channel></rss>""";
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(rss, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        // WebUtility leaves an entity for a surrogate as text, so no broken surrogate reaches the database from here.
        // DbText still guards the column (SmallPartsTests, ItemMapperTests).
        Assert.Equal("bad &#xD800; here", Assert.Single(await h.ItemsAsync(id)).Text);
    }

    [Fact]
    public async Task One_feed_that_makes_the_code_throw_is_recorded_as_internal_and_the_others_are_saved()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true, services: s => s.AddSingleton<FeedParse>((body, type, baseUrl) =>
            System.Text.Encoding.UTF8.GetString(body.Span).Contains("POISON", StringComparison.Ordinal)
                ? throw new InvalidOperationException("boom https://secret.example/?token=1")
                : FeedParser.Parse(body, type, baseUrl)));
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", (string name, HttpContext ctx) =>
            ctx.Response.WriteAsync(FeedXml.Rss(("a", name == "bad" ? "POISON" : "Alpha", _t.AddHours(-1))), Ct)));
        h.NamesPort = server.Port;
        var good1 = await h.AddFeedAsync("http://one.example/one");
        var bad = await h.AddFeedAsync("http://bad.example/bad");
        var good2 = await h.AddFeedAsync("http://two.example/two");

        Assert.True(await h.RunOnceAsync());

        var feed = await h.FeedAsync(bad);
        Assert.Equal("internal", feed.LastErrorKind);
        Assert.Equal(1, feed.ConsecutiveErrors);
        Assert.Equal(_t.AddHours(1), feed.NextFetchAt);
        Assert.Null(feed.LockedUntil);
        Assert.Empty(await h.ItemsAsync(bad));
        foreach (var good in new[] { good1, good2 })
        {
            Assert.Single(await h.ItemsAsync(good));
            Assert.Equal(0, (await h.FeedAsync(good)).ConsecutiveErrors);
        }

        Assert.Contains(h.Logs.Lines, l => l.Contains($"Feed {bad} failed in fetch: InvalidOperationException", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains("boom", StringComparison.Ordinal) || l.Contains("secret.example", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)] // the database refuses the data: that is recorded
    [InlineData(true)] // disk full says nothing about the feed: nothing is written, and the lease stays
    public async Task A_feed_the_database_does_not_store_costs_no_other_feed(bool diskFull)
    {
        const string message = "refused: secret.example";
        var error = diskFull ? DbFaults.DiskFull(message) : DbFaults.Refused(message);
        long bad = 0;
        // Every item insert of the one feed fails.
        var refuse = new DbFault("items", () => error)
        {
            Only = command => command.Parameters.Cast<DbParameter>().Any(p => p.Value is long id && id == bad),
        };
        using var h = await FetchHarness.CreateAsync(
            db, names: true, services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(refuse)));
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", ctx =>
            ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct)));
        h.NamesPort = server.Port;
        var good = await h.AddFeedAsync("http://one.example/one");
        bad = await h.AddFeedAsync("http://bad.example/bad");

        Assert.True(await h.RunOnceAsync());

        Assert.True(refuse.Happened);
        var feed = await h.FeedAsync(bad);
        var expected = diskFull
            ? (null, 0, _t.AddMinutes(-1), _t.AddMinutes(5))
            : ("internal", 1, _t.AddHours(1), (DateTimeOffset?)null);
        Assert.Equal(expected, (feed.LastErrorKind, feed.ConsecutiveErrors, feed.NextFetchAt, feed.LockedUntil));
        Assert.Empty(await h.ItemsAsync(bad));
        Assert.Single(await h.ItemsAsync(good));
        Assert.Contains(h.Logs.Lines, l => l.Contains(
            $"Feed {bad} failed in save: {error.GetType().Name} {DbErrors.Code(error)}", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains("secret.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_item_with_a_malformed_host_loses_its_link_and_the_feed_is_still_read()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var rss = FeedXml.Rss(("a", "Alpha", _t.AddHours(-3)), ("b", "Beta", _t.AddHours(-2)), ("c", "Gamma", _t.AddHours(-1)))
            .Replace("https://site.example/b", "https://\u00AD.example/b", StringComparison.Ordinal);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(rss, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        Assert.Null((await h.FeedAsync(id)).LastErrorKind);
        var items = await h.ItemsAsync(id);
        Assert.Equal(["https://site.example/a", null, "https://site.example/c"], items.Select(i => i.Url));
        Assert.Equal(["https://site.example/a", null, "https://site.example/c"], items.Select(i => i.CanonicalUrl));
    }

    [Fact]
    public async Task Log_lines_name_the_feed_by_id_and_never_hold_a_url_or_item_text()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var rss = FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))).Replace("Text of a", "SECRET-ITEM-TEXT", StringComparison.Ordinal);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(rss, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed?token=s3cr3t"));

        await h.RunOnceAsync();

        var ours = h.Logs.Lines.Where(l => l.Contains("Fetch", StringComparison.Ordinal)).ToList();
        Assert.Contains(ours, l => l.Contains($"Fetched feed {id}: ok, HTTP 200, 1 new items", StringComparison.Ordinal));
        // EF Core names the database server in this category: at debug for each connection, which no host has on, and at
        // error when the database cannot be reached, which every host writes.
        var lines = h.Logs.Lines.Where(l => !l.StartsWith("Microsoft.EntityFrameworkCore.Database.Connection", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("s3cr3t", StringComparison.Ordinal) ||
                                                l.Contains("SECRET-ITEM-TEXT", StringComparison.Ordinal) ||
                                                l.Contains("127.0.0.1", StringComparison.Ordinal));
    }
}
