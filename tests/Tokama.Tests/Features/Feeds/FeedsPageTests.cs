using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Feeds;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

public sealed class FeedsPageTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _notFound = "Tokama couldn’t find a feed at this address. Try the site’s home page, or paste the feed address if you know it.";
    private const string _refused = "Tokama can’t read that address.";

    private static string Slug() => Guid.NewGuid().ToString("N");

    /// <summary>A site whose page links one feed, under a path of its own so tests never share a feed address.</summary>
    internal static void MapSite(WebApplication app, string id, string feed = "rss2.xml")
    {
        app.MapGet($"/{id}/", c => Write(c, "text/html", "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" title=\"Slow Miles\" href=\"feed.xml\"></head></html>"));
        app.MapGet($"/{id}/feed.xml", c => Write(c, "application/rss+xml", Fixture(feed)));
    }

    internal static Task Write(HttpContext context, string contentType, string body)
    {
        context.Response.ContentType = contentType;
        return context.Response.WriteAsync(body, TestContext.Current.CancellationToken);
    }

    private async Task<int> AllFeedsAsync()
    {
        await using var context = db.NewContext();
        return await context.Feeds.CountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Adding_a_site_follows_the_feed_it_links_to()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => MapSite(app, id));
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        using var client = factory.CreateSignedInClient();

        var response = await PostFormAsync(client, "/feeds", ("url", server.Url($"/{id}/").AbsoluteUri));

        var feedUrl = server.Url($"/{id}/feed.xml").AbsoluteUri;
        var feed = await FindFeedAsync(db, feedUrl);
        Assert.NotNull(feed);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/feeds?added={feed.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(FeedStatus.Active, feed.Status);
        Assert.Equal(now, feed.NextFetchAt);
        Assert.Equal(TimeSpan.FromHours(1), feed.FetchInterval);
        Assert.Equal(0, feed.ConsecutiveErrors);
        Assert.Equal(now, feed.CreatedAt);
        Assert.Equal("Slow Miles", feed.Title);
        Assert.Equal("https://slowmiles.example/", feed.SiteUrl);
        Assert.Null(feed.LastFetchedAt);
        Assert.Equal([feed.Id], await SubscribedFeedIdsAsync(db));
        var page = Text(await client.GetStringAsync(response.Headers.Location, TestContext.Current.CancellationToken));
        Assert.Contains("Added Slow Miles . Its newest posts will be in your next digest.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_post_needs_the_antiforgery_token()
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();

        foreach (var path in new[] { "/feeds", "/feeds?handler=choose", "/feeds?handler=remove", "/feeds?handler=undo", "/feeds/import" })
        {
            var response = await client.PostAsync(
                path, new FormUrlEncodedContent([new("url", "https://a.example/"), new("feedId", "1"), new("token", "x")]), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(before, await AllFeedsAsync());
        Assert.Empty(await SubscribedFeedIdsAsync(db));
    }

    [Theory]
    [InlineData(200, "200 of 200")]
    [InlineData(180, "180 of 200")]
    [InlineData(179, "179")]
    public async Task The_count_shows_the_cap_from_180_up(int seeded, string expected)
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, seeded, now);
        using var client = factory.CreateSignedInClient();

        var html = await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken);

        Assert.Contains($"<span class=\"feeds__count\">{expected}</span>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/feeds/import\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/feeds/export.opml\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_the_cap_an_add_makes_no_request_and_adds_nothing()
    {
        await using var server = await LocalHttpServer.StartAsync(app => MapSite(app, "x"));
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 200, now);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();

        var response = await PostFormAsync(client, "/feeds", ("url", server.Url("/x/").AbsoluteUri));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("You follow 200 feeds, the most allowed. Remove one to add another.", Text(await BodyAsync(response)), StringComparison.Ordinal);
        Assert.Equal(0, server.Requests);
        Assert.Equal(before, await AllFeedsAsync());
        Assert.Equal(200, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task The_cap_comes_from_the_options()
    {
        await using var factory = Factory(db, settings: new Dictionary<string, string?> { ["Feeds:Max"] = "3" });
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 2, now);
        var spare = await SeedFeedAsync(db, $"https://spare-{Slug()}.example/feed", now);
        var spare2 = await SeedFeedAsync(db, $"https://spare-{Slug()}.example/feed", now);
        using var client = factory.CreateSignedInClient();

        Assert.Contains("<span class=\"feeds__count\">2 of 3</span>", await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken), StringComparison.Ordinal);
        var third = await PostFormAsync(client, "/feeds", ("url", (await FeedUrlAsync(spare))));
        var fourth = await PostFormAsync(client, "/feeds", ("url", (await FeedUrlAsync(spare2))));

        Assert.Equal(HttpStatusCode.Redirect, third.StatusCode);
        Assert.Contains("You follow 3 feeds, the most allowed.", Text(await BodyAsync(fourth)), StringComparison.Ordinal);
        Assert.Equal(3, (await SubscribedFeedIdsAsync(db)).Count);
    }

    private async Task<string> FeedUrlAsync(long feedId)
    {
        await using var context = db.NewContext();
        return await context.Feeds.Where(f => f.Id == feedId).Select(f => f.Url).SingleAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Two_adds_at_199_feeds_cannot_both_pass_the_cap()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 199, now);

        async Task<T> InScopeAsync<T>(Func<FeedStore, Task<T>> action)
        {
            using var scope = factory.Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<FeedStore>());
        }

        // The two do not always meet: five rounds.
        for (var round = 0; round < 5; round++)
        {
            var first = await SeedFeedAsync(db, $"https://race-{Slug()}.example/feed", now);
            var second = await SeedFeedAsync(db, $"https://race-{Slug()}.example/feed", now);
            Task<SubscribeResult> SubscribeAsync(long feedId) =>
                InScopeAsync(store => store.SubscribeAsync(feedId, TestContext.Current.CancellationToken));

            var results = await Task.WhenAll(SubscribeAsync(first), SubscribeAsync(second));

            Assert.Single(results, SubscribeResult.Added);
            Assert.Single(results, SubscribeResult.AtCap);
            Assert.Equal(200, (await SubscribedFeedIdsAsync(db)).Count);
            await InScopeAsync(store => store.RemoveAsync(
                results[0] == SubscribeResult.Added ? first : second, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task An_import_and_an_add_at_199_feeds_cannot_both_pass_the_cap()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 199, now);
        var addFeed = await SeedFeedAsync(db, $"https://race-{Slug()}.example/feed", now);
        var importUrl = $"https://race-{Slug()}.example/feed";

        async Task<T> InScopeAsync<T>(Func<FeedStore, Task<T>> action)
        {
            using var scope = factory.Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<FeedStore>());
        }

        var add = InScopeAsync(store => store.SubscribeAsync(addFeed, TestContext.Current.CancellationToken));
        var import = InScopeAsync(store => store.ImportAsync([importUrl], TestContext.Current.CancellationToken));
        await Task.WhenAll(add, import);

        Assert.Equal(200, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task A_dropped_import_follows_nothing_and_can_be_run_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var urls = Enumerable.Range(0, 3).Select(_ => $"https://drop-{Slug()}.example/feed").ToArray();

        async Task<ImportCounts> ImportAsync(CancellationToken aborted)
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<FeedStore>().ImportAsync(urls, aborted);
        }

        // Another writer of the same address holds the first import at its insert.
        await using var other = db.NewContext();
        await using var held = await other.Database.BeginTransactionAsync(ct);
        other.Feeds.Add(new Feed { Url = urls[0], NextFetchAt = now, FetchInterval = TimeSpan.FromHours(1), CreatedAt = now });
        await other.SaveChangesAsync(ct);
        using var pressed = new CancellationTokenSource();
        var first = ImportAsync(pressed.Token);
        // Not on the holding connection: inside a transaction the view keeps the list of connections of its first read.
        await using var watch = db.NewContext();
        while (await watch.Database
                   .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")
                   .SingleAsync(ct) == 0)
        {
            await Task.Delay(20, ct);
        }

        await pressed.CancelAsync(); // the browser drops the request
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await held.RollbackAsync(ct);
        Assert.Empty(await SubscribedFeedIdsAsync(db));

        await ImportAsync(ct);
        Assert.Equal(3, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task Two_imports_at_the_same_moment_follow_each_address_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();

        async Task<ImportCounts> ImportAsync(string[] urls)
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<FeedStore>().ImportAsync(urls, ct);
        }

        for (var round = 0; round < 10; round++)
        {
            var site = $"https://order-{Slug()}.example/";
            string[] urls = [site + "a", site + "m", site + "z"];

            // A third transaction holds the middle address, so both imports are under way at the same time: one waits for
            // that address, the other for its turn. Then it lets go.
            await using var gate = db.NewContext();
            await using var transaction = await gate.Database.BeginTransactionAsync(ct);
            gate.Feeds.Add(new Feed { Url = urls[1], Status = FeedStatus.Active, NextFetchAt = now, FetchInterval = TimeSpan.FromHours(1), CreatedAt = now });
            await gate.SaveChangesAsync(ct);

            var imports = Task.WhenAll(ImportAsync(urls), ImportAsync([.. urls.Reverse()]));
            await using (var watch = db.NewContext())
            {
                while (await watch.Database
                    .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")
                    .SingleAsync(ct) < 2)
                {
                    Assert.False(imports.IsCompleted, "The imports never waited.");
                    await Task.Delay(10, ct);
                }
            }

            await transaction.RollbackAsync(ct);

            Assert.Equal(
                [new ImportCounts(0, 3, 0), new ImportCounts(3, 0, 0)], (await imports).OrderBy(c => c.Added));
        }

        Assert.Equal(30, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task A_new_feed_added_with_a_fragment_is_stored_without_it()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => MapSite(app, id));
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var feedUrl = server.Url($"/{id}/feed.xml").AbsoluteUri;

        await PostFormAsync(client, "/feeds", ("url", feedUrl + "#top"));

        Assert.NotNull(await FindFeedAsync(db, feedUrl));
        Assert.Null(await FindFeedAsync(db, feedUrl + "#top"));
    }

    /// <summary>This page ended the whole process.</summary>
    [Fact]
    public async Task A_page_that_would_overflow_the_stack_has_no_feed()
    {
        var id = Slug();
        var page = string.Concat(Enumerable.Repeat("</>", 600_000));
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet($"/{id}/", c => Write(c, "text/html", page)));
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        var response = await PostFormAsync(client, "/feeds", ("url", server.Url($"/{id}/").AbsoluteUri));

        Assert.Contains(_notFound, Text(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_typed_address_is_told_that_it_sends_too_much()
    {
        var id = Slug();
        var tooMuch = Fixture("rss2.xml") + new string(' ', (int)FeedsLimits.MaxBodyBytes + 1);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet($"/{id}/big.xml", c => Write(c, "application/rss+xml", tooMuch));
            app.MapGet($"/{id}/", c => Write(c, "text/html", "<link rel=alternate type=application/rss+xml href=big.xml>"));
        });
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var feedsBefore = await AllFeedsAsync();

        var typed = await (await PostFormAsync(client, "/feeds", ("url", server.Url($"/{id}/big.xml").AbsoluteUri)))
            .Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var linked = await PostFormAsync(client, "/feeds", ("url", server.Url($"/{id}/").AbsoluteUri));
        var chosen = await PostFormAsync(client, "/feeds?handler=choose", ("feedUrl", server.Url($"/{id}/big.xml").AbsoluteUri));

        Assert.Contains(
            "That address sends more than 5 MB, which is more than Tokama reads when you add a feed. If it is a feed, put it in an OPML file and import it .",
            Text(typed),
            StringComparison.Ordinal);
        Assert.Contains("<a href=\"/feeds/import\">import it</a>", typed, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"feed-url-error\" aria-invalid=\"true\"", typed, StringComparison.Ordinal);
        foreach (var later in new[] { linked, chosen })
        {
            Assert.Contains(_notFound, Text(await later.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)), StringComparison.Ordinal);
        }

        Assert.Equal(feedsBefore, await AllFeedsAsync());
        Assert.Empty(await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task Several_feeds_are_offered_and_the_chosen_one_is_followed()
    {
        var id = Slug();
        var page = Fixture("page-three-links.html").Replace("href=\"/", $"href=\"/{id}/", StringComparison.Ordinal);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet($"/{id}/", c => Write(c, "text/html", page));
            app.MapGet($"/{id}/training/feed", c => Write(c, "application/atom+xml", Fixture("atom.xml")));
        });
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();

        var offered = await PostFormAsync(client, "/feeds", ("url", server.Url($"/{id}/").AbsoluteUri));

        var html = await BodyAsync(offered);
        Assert.Equal(HttpStatusCode.OK, offered.StatusCode);
        Assert.Equal(3, html.Split("type=\"radio\"").Length - 1);
        Assert.Contains("has 3 feeds. Which one?", Text(html), StringComparison.Ordinal);
        Assert.Equal(before, await AllFeedsAsync());
        Assert.DoesNotContain("shell--moment", html, StringComparison.Ordinal);

        var chosen = server.Url($"/{id}/training/feed").AbsoluteUri;
        var added = await PostFormAsync(client, "/feeds?handler=choose", ("feedUrl", chosen));

        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Equal(1, await FeedCountAsync(db, chosen));
        Assert.Single(await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task The_add_box_still_adds_after_a_failed_choice()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => MapSite(app, id));
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var failed = await PostFormAsync(client, "/feeds?handler=choose", ("feedUrl", "javascript:alert(1)"));
        var feedUrl = server.Url($"/{id}/feed.xml").AbsoluteUri;

        var added = await RenderedForm.SubmitAsync(client, failed, "url", ("url", feedUrl));

        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Equal(1, await FeedCountAsync(db, feedUrl));
        Assert.Single(await SubscribedFeedIdsAsync(db));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://10.0.0.1/f")]
    public async Task A_chosen_address_is_checked_again(string posted)
    {
        await using var factory = Factory(db, allowLoopback: false);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();

        var response = await PostFormAsync(client, "/feeds?handler=choose", ("feedUrl", posted));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(_refused, Text(await BodyAsync(response)), StringComparison.Ordinal);
        Assert.Equal(before, await AllFeedsAsync());
    }

    [Fact]
    public async Task Each_outcome_of_an_add_is_said_in_words_and_the_address_is_kept()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet($"/{id}/about", c =>
        {
            c.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }));
        var closed = await LocalHttpServer.StartAsync(_ => { });
        var closedUrl = closed.Url("/").AbsoluteUri;
        await closed.DisposeAsync();
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var missing = server.Url($"/{id}/about").AbsoluteUri;

        var notFound = await BodyAsync(await PostFormAsync(client, "/feeds", ("url", missing)));
        var requests = server.Requests;
        var refused = await BodyAsync(await PostFormAsync(client, "/feeds", ("url", "javascript:alert(1)")));
        var unreachable = await BodyAsync(await PostFormAsync(client, "/feeds", ("url", closedUrl)));
        var empty = await BodyAsync(await PostFormAsync(client, "/feeds", ("url", "  ")));

        Assert.Contains(_notFound, Text(notFound), StringComparison.Ordinal);
        Assert.Contains("aria-invalid=\"true\"", notFound, StringComparison.Ordinal);
        Assert.Contains($"value=\"{missing}\"", notFound, StringComparison.Ordinal);
        Assert.Contains(_refused, Text(refused), StringComparison.Ordinal);
        Assert.Equal(requests, server.Requests);
        Assert.Contains("Tokama couldn’t reach this site. Check the address, or try again later.", Text(unreachable), StringComparison.Ordinal);
        Assert.Contains("Enter the address of a site or feed.", Text(empty), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_gone_feed_that_answers_again_is_revived_and_followed()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => MapSite(app, id));
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var feedUrl = server.Url($"/{id}/feed.xml").AbsoluteUri;
        var feedId = await SeedFeedAsync(db, feedUrl, now.AddDays(-9), status: FeedStatus.Gone, lastErrorKind: "http_410", consecutiveErrors: 20, fetchInterval: TimeSpan.FromHours(24));
        using var client = factory.CreateSignedInClient();

        var response = await PostFormAsync(client, "/feeds", ("url", feedUrl));

        var feed = await FindFeedAsync(db, feedUrl);
        Assert.Equal(TimeSpan.FromHours(1), feed!.FetchInterval);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(feedId, feed!.Id);
        Assert.Equal(FeedStatus.Active, feed.Status);
        Assert.Equal(now, feed.NextFetchAt);
        Assert.Equal(0, feed.ConsecutiveErrors);
        Assert.Null(feed.LastErrorKind);
        Assert.Equal(1, server.Requests);
        Assert.Equal([feedId], await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task A_gone_feed_that_still_does_not_answer_is_not_followed()
    {
        var id = Slug();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapFallback(c =>
        {
            c.Response.StatusCode = StatusCodes.Status410Gone;
            return Task.CompletedTask;
        }));
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var feedUrl = server.Url($"/{id}/feed.xml").AbsoluteUri;
        await SeedFeedAsync(db, feedUrl, now.AddDays(-9), status: FeedStatus.Gone);
        using var client = factory.CreateSignedInClient();

        var response = await PostFormAsync(client, "/feeds", ("url", feedUrl));

        Assert.Contains(_notFound, Text(await BodyAsync(response)), StringComparison.Ordinal);
        Assert.Equal(FeedStatus.Gone, (await FindFeedAsync(db, feedUrl))!.Status);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task The_list_puts_problems_first_says_what_is_wrong_and_escapes_everything()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var tag = Slug();

        async Task<long> FollowAsync(string title, string? site = null, FeedStatus status = FeedStatus.Active, string? kind = null,
            int errors = 0, DateTimeOffset? fetched = null)
        {
            var feed = await SeedFeedAsync(db, $"https://{tag}-{Guid.NewGuid():N}.example/feed", now, title, site, status, kind, errors, fetched);
            await SeedSubscriptionAsync(db, feed, now);
            return feed;
        }

        await FollowAsync("Gear Weekly", status: FeedStatus.Failing, kind: "timeout", errors: 10, fetched: new DateTimeOffset(2026, 12, 18, 6, 0, 0, TimeSpan.Zero));
        await FollowAsync("Old Loaf", status: FeedStatus.Gone, kind: "http_410", errors: 20);
        var working = await FollowAsync("b feed", "https://b.example/", fetched: now);
        await SeedItemAsync(db, working, now.AddHours(-2), now);
        await FollowAsync("A feed");
        await FollowAsync("Quiet feed", fetched: now);
        await FollowAsync("<script>alert(1)</script>", fetched: now);
        await FollowAsync("Evil site", "javascript:alert(1)", fetched: now);
        await FollowAsync("Never read", kind: "network", errors: 2);
        // A feed that is not followed is not listed.
        await SeedFeedAsync(db, $"https://{tag}-unfollowed.example/feed", now, "Not followed");
        using var client = factory.CreateSignedInClient();

        var html = await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken);

        var titles = new[] { "Gear Weekly", "Never read", "Old Loaf", "&lt;script&gt;alert(1)&lt;/script&gt;", "A feed", "b feed", "Evil site", "Quiet feed" };
        var positions = titles.Select(t => html.IndexOf($"<span class=\"row__title\">{t}</span>", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
        var text = Text(html);
        Assert.Contains("Not updating The site hasn’t answered since 18 December. Tokama keeps trying.", text, StringComparison.Ordinal);
        Assert.Contains("Gone This feed no longer exists.", text, StringComparison.Ordinal);
        Assert.Contains("Not updating The site hasn’t answered yet. Nothing to do: Tokama keeps trying.", text, StringComparison.Ordinal);
        Assert.Contains("b.example Newest post 2 h ago", text, StringComparison.Ordinal);
        Assert.Contains("Reading it for the first time. This takes about a minute.", text, StringComparison.Ordinal);
        Assert.Contains("No new posts in the last 2 months", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"javascript:", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Not followed", html, StringComparison.Ordinal);
        Assert.Contains("rel=\"noopener noreferrer\" target=\"_blank\">b.example</a>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_never_read_feeds_on_one_host_have_different_names()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        foreach (var path in new[] { "Alpha", "Beta" })
        {
            var feed = await SeedFeedAsync(db, $"https://feeds.feedburner.com/{path}", now, lastErrorKind: "http_404", consecutiveErrors: 1);
            await SeedSubscriptionAsync(db, feed, now);
        }

        using var client = factory.CreateSignedInClient();

        var html = await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken);

        Assert.Contains("<span class=\"row__title\">feeds.feedburner.com/Alpha</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"row__title\">feeds.feedburner.com/Beta</span>", html, StringComparison.Ordinal);
        Assert.Equal(2, Text(html).Split("Can’t read Tokama can’t read a feed at this address.").Length - 1);
    }

    [Fact]
    public async Task A_user_with_no_feeds_sees_the_first_run_page_until_the_first_add()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        using var client = factory.CreateSignedInClient();

        var first = await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken);
        var failed = await BodyAsync(await PostFormAsync(client, "/feeds", ("url", "javascript:alert(1)")));
        await SeedSubscriptionAsync(db, await SeedFeedAsync(db, $"https://first-{Slug()}.example/feed", now), now);
        var later = await client.GetStringAsync("/feeds", TestContext.Current.CancellationToken);

        foreach (var html in new[] { first, failed })
        {
            Assert.Contains("Which sites do you", html, StringComparison.Ordinal);
            Assert.Contains("href=\"/feeds/import\"", html, StringComparison.Ordinal);
            Assert.Contains("shell--moment", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Your feeds", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Which sites do you", later, StringComparison.Ordinal);
        Assert.DoesNotContain("shell--moment", later, StringComparison.Ordinal);
        Assert.Contains("Your feeds", later, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_feature_off_no_route_answers()
    {
        await using var factory = Factory(db, settings: new Dictionary<string, string?> { ["Feeds:Enabled"] = "false" });
        using var client = factory.CreateSignedInClient();

        foreach (var path in new[] { "/feeds", "/feeds/import", "/feeds/export.opml" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);
        }
    }
}
