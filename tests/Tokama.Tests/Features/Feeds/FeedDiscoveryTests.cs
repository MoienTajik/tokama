using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Tokama.Features.Feeds.Discovery;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.SafeHttp;

namespace Tokama.Tests.Features.Feeds;

public sealed class FeedDiscoveryTests
{
    private static readonly FeedDiscovery _discovery = new(SafeHttpHarness.Create(allowLoopback: true));

    private static Task<DiscoveryResult> DiscoverAsync(Uri url) => _discovery.DiscoverAsync(url, null, TestContext.Current.CancellationToken);

    private static Task Html(HttpContext context, string html) => Serve(context, "text/html", html);

    private static async Task Serve(HttpContext context, string contentType, string body)
    {
        context.Response.ContentType = contentType;
        await context.Response.WriteAsync(body, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_relative_link_resolves_against_the_base_element()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/site/", c => Html(c, FeedsHarness.Fixture("page-one-link-base.html")));
            app.MapGet("/blog/feed.xml", c => Serve(c, "application/rss+xml", FeedsHarness.Fixture("rss2.xml")));
        });

        var result = await DiscoverAsync(server.Url("/site/"));

        Assert.Equal(DiscoveryKind.Found, result.Kind);
        Assert.Equal(server.Url("/blog/feed.xml"), result.Feed!.Url);
        Assert.Equal("Slow Miles", result.Feed.Title);
        Assert.Equal(2, result.Requests);
    }

    [Fact]
    public async Task Several_feeds_are_listed_in_order_without_a_second_request()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/", c => Html(c, FeedsHarness.Fixture("page-three-links.html"))));

        var result = await DiscoverAsync(server.BaseUrl);

        Assert.Equal(DiscoveryKind.Several, result.Kind);
        Assert.Equal(
            [server.Url("/feed.xml"), server.Url("/training/feed"), server.Url("/comments/feed")],
            result.Candidates.Select(c => c.Url));
        Assert.Equal(["Slow Miles", "Slow Miles: Training", "Slow Miles: Comments"], result.Candidates.Select(c => c.Title));
        Assert.Equal(1, result.Requests);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task A_page_with_no_links_falls_back_to_a_well_known_path()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", c => Html(c, FeedsHarness.Fixture("page-no-links.html")));
            app.MapGet("/feed", c => Serve(c, "text/html", FeedsHarness.Fixture("rss2.xml")));
        });

        var result = await DiscoverAsync(server.BaseUrl);

        Assert.Equal(DiscoveryKind.Found, result.Kind);
        Assert.Equal(server.Url("/feed"), result.Feed!.Url);
        Assert.Equal(2, result.Requests);
    }

    [Fact]
    public async Task When_nothing_is_a_feed_the_request_cap_holds()
    {
        var paths = new ConcurrentQueue<string>();
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.Use((context, next) =>
            {
                paths.Enqueue(context.Request.Path);
                return next(context);
            });
            app.MapFallback(c => Html(c, FeedsHarness.Fixture("page-no-links.html")));
        });

        var result = await DiscoverAsync(server.BaseUrl);

        Assert.Equal(DiscoveryKind.NotFound, result.Kind);
        Assert.Equal(6, result.Requests);
        Assert.Equal(6, server.Requests);
        Assert.Equal(["/", "/feed", "/feed.xml", "/rss.xml", "/atom.xml", "/index.xml"], paths);
    }

    [Fact]
    public async Task No_more_than_ten_candidates_are_listed()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/", c => Html(c, FeedsHarness.Fixture("page-twelve-links.html"))));

        var result = await DiscoverAsync(server.BaseUrl);

        Assert.Equal(DiscoveryKind.Several, result.Kind);
        Assert.Equal(10, result.Candidates.Count);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task An_address_that_is_a_feed_is_used_as_it_is()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/rss", c => Serve(c, "text/html", FeedsHarness.Fixture("rss2.xml")));
            app.MapGet("/old", c =>
            {
                c.Response.Redirect("/rss");
                return Task.CompletedTask;
            });
        });

        var direct = await DiscoverAsync(server.Url("/rss"));
        var redirected = await DiscoverAsync(server.Url("/old"));

        Assert.Equal(DiscoveryKind.Found, direct.Kind);
        Assert.Equal("Slow Miles", direct.Feed!.Title);
        Assert.Equal(1, direct.Requests);
        // A 302 is temporary: the feed's address is the one that was asked for.
        Assert.Equal(server.Url("/old"), redirected.Feed!.Url);
    }

    [Fact]
    public async Task A_link_to_a_private_address_is_refused_after_the_page()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/", c => Html(c, "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"http://10.0.0.1/feed.xml\"></head></html>")));

        var result = await DiscoverAsync(server.BaseUrl);

        Assert.Equal(DiscoveryKind.Refused, result.Kind);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task A_site_that_answers_with_an_error_is_not_found_and_one_that_does_not_answer_is_unreachable()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapFallback(c =>
        {
            c.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }));
        var closed = await LocalHttpServer.StartAsync(_ => { });
        var closedUrl = closed.BaseUrl;
        await closed.DisposeAsync();

        var missing = await DiscoverAsync(server.BaseUrl);
        var unreachable = await DiscoverAsync(closedUrl);

        Assert.Equal(DiscoveryKind.NotFound, missing.Kind);
        Assert.Equal(1, missing.Requests);
        Assert.Equal(DiscoveryKind.Unreachable, unreachable.Kind);
    }

    [Fact]
    public async Task Fetching_a_chosen_feed_makes_one_request_and_needs_a_feed()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/feed.xml", c => Serve(c, "application/rss+xml", FeedsHarness.Fixture("rss2.xml")));
            app.MapGet("/", c => Html(c, FeedsHarness.Fixture("page-three-links.html")));
        });

        var feed = await _discovery.FetchFeedAsync(server.Url("/feed.xml"), null, TestContext.Current.CancellationToken);
        var page = await _discovery.FetchFeedAsync(server.BaseUrl, null, TestContext.Current.CancellationToken);

        Assert.Equal(DiscoveryKind.Found, feed.Kind);
        Assert.Equal(DiscoveryKind.NotFound, page.Kind);
        Assert.Equal(1, page.Requests);
        Assert.Equal(2, server.Requests);
    }
}
