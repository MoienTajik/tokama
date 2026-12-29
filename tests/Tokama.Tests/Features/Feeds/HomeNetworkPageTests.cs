using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>
/// Adding a feed on the owner's own network, over the page: the question, the permission and the list. The address guard
/// is as in production; names come from a made-up resolver, and a connection that passed every rule goes to a server on
/// loopback. <c>public.example</c> is out on the internet, <c>nas.example</c> and <c>other.example</c> are at home.
/// </summary>
public sealed class HomeNetworkPageTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _question = "Allow Tokama to read from nas.example:80?";
    private const string _refused = "Tokama can’t read that address.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("nas.example/feed.xml", "nas.example:80")]
    [InlineData("http://nas.example/feed.xml", "nas.example:80")]
    [InlineData("nas.example:8080/feed.xml", "nas.example:8080")]
    [InlineData("https://nas.example/feed.xml", "nas.example:443")]
    [InlineData("192.168.1.20:8080", "192.168.1.20:8080")]
    public async Task An_address_at_home_is_asked_about_and_nothing_is_requested_or_stored(string address, string host)
    {
        await using var site = await StartAsync();

        var html = await site.PostAsync("/feeds", ("url", address));

        Assert.Contains($"Allow Tokama to read from {host}?", Text(html), StringComparison.Ordinal);
        Assert.Contains($"value=\"{address}\"", html, StringComparison.Ordinal);
        // With no feed yet the box is far down the page: the focus brings it and the question into view.
        Assert.Contains("autofocus", html, StringComparison.Ordinal);
        // The two buttons lead where the tests below post to.
        Assert.Contains("formaction=\"/feeds?handler=allow\"", html, StringComparison.Ordinal);
        Assert.Contains("formaction=\"/feeds?handler=keep\"", html, StringComparison.Ordinal);
        Assert.Empty(site.Asked);
        await AssertNothingStoredAsync();
    }

    [Fact]
    public async Task Allow_stores_the_permission_with_the_feed_and_a_second_feed_there_is_not_asked_about()
    {
        await using var site = await StartAsync();

        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));

        var feed = await FindFeedAsync(db, "http://nas.example/feed.xml");
        Assert.NotNull(feed?.AllowedHomeHostId);
        Assert.Equal([feed.Id], await SubscribedFeedIdsAsync(db));
        Assert.Equal(["nas.example/feed.xml"], site.Asked);

        var page = Text(await site.PostAsync("/feeds", ("url", "nas.example/other.xml")));

        Assert.DoesNotContain("Allow Tokama", page, StringComparison.Ordinal);
        Assert.Equal(feed.AllowedHomeHostId, (await FindFeedAsync(db, "http://nas.example/other.xml"))?.AllowedHomeHostId);
        page = Text(await site.Client.GetStringAsync("/feeds", Ct));
        Assert.Contains("Allowed on your network nas.example:80 Remove", page, StringComparison.Ordinal);
        Assert.DoesNotContain(
            site.Factory.Logs.Lines,
            l => l.Contains("nas.example", StringComparison.Ordinal) || l.Contains("192.168.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancel_keeps_the_address_in_the_box_and_stores_nothing()
    {
        await using var site = await StartAsync();

        var html = await site.PostAsync("/feeds?handler=keep", ("url", "nas.example/feed.xml"));

        Assert.Contains("value=\"nas.example/feed.xml\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Allow Tokama", Text(html), StringComparison.Ordinal);
        await AssertNothingStoredAsync();
    }

    [Theory]
    [InlineData("localhost:9000/feed", "It belongs to the machine Tokama runs on.")]
    [InlineData("http://127.0.0.1/", "It belongs to the machine Tokama runs on.")]
    [InlineData("http://169.254.169.254/latest/", "It leads back to this machine, or to a part of the network that holds no feeds.")]
    [InlineData("http://[fe80::1]/", "It leads back to this machine, or to a part of the network that holds no feeds.")]
    public async Task An_address_that_is_never_read_gets_a_sentence_and_no_question(string address, string sentence)
    {
        await using var site = await StartAsync();

        foreach (var path in new[] { "/feeds", "/feeds?handler=allow" })
        {
            var page = Text(await site.PostAsync(path, ("url", address)));

            Assert.Contains("Tokama never reads from this address. " + sentence, page, StringComparison.Ordinal);
            Assert.DoesNotContain("Allow Tokama", page, StringComparison.Ordinal);
        }

        Assert.Empty(site.Connections);
        await AssertNothingStoredAsync();
    }

    [Fact]
    public async Task Allow_needs_the_antiforgery_token()
    {
        await using var site = await StartAsync();

        using var response = await site.Client.PostAsync(
            "/feeds?handler=allow", new FormUrlEncodedContent([new("url", "nas.example/feed.xml")]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(site.Asked);
        await AssertNothingStoredAsync();
    }

    [Theory]
    [InlineData("nas.example/missing", null)]
    [InlineData("http://public.example/feed.xml", null)] // public by now: read as any other feed, no permission
    [InlineData("nas.example/feed.xml", "1")] // at the cap
    public async Task Allow_stores_no_permission_without_a_feed_read_from_there(string address, string? max)
    {
        await using var site = await StartAsync(max);
        if (max is not null)
        {
            await SeedSubscriptionAsync(db, await SeedFeedAsync(db, "https://full.example/feed", Now), Now);
        }

        await site.PostAsync("/feeds?handler=allow", ("url", address));

        await using var context = db.NewContext();
        Assert.Equal(0, await context.AllowedHomeHosts.CountAsync(Ct));
        Assert.Equal(0, await context.Feeds.CountAsync(f => f.AllowedHomeHostId != null, Ct));
    }

    [Fact]
    public async Task Remove_takes_the_permission_back_and_adding_the_address_asks_again()
    {
        await using var site = await StartAsync();
        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));
        long host;
        await using (var context = db.NewContext())
        {
            host = (await context.AllowedHomeHosts.SingleAsync(Ct)).Id;
        }

        using var unknown = await PostFormAsync(site.Client, "/feeds?handler=disallow", ("hostId", "999999"));
        using var removed = await PostFormAsync(
            site.Client, "/feeds?handler=disallow", ("hostId", host.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("/feeds", removed.Headers.Location?.OriginalString);
        var page = Text(await site.Client.GetStringAsync("/feeds", Ct));
        Assert.DoesNotContain("Allowed on your network", page, StringComparison.Ordinal);
        Assert.Contains("Can’t read", page, StringComparison.Ordinal);
        Assert.Contains(_question, Text(await site.PostAsync("/feeds", ("url", "nas.example/feed.xml"))), StringComparison.Ordinal);

        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));

        var feed = await FindFeedAsync(db, "http://nas.example/feed.xml");
        Assert.NotNull(feed?.AllowedHomeHostId);
        Assert.Equal((FeedStatus.Active, null), (feed.Status, feed.LastErrorKind));
    }

    [Fact]
    public async Task At_the_cap_a_followed_feed_at_home_can_be_allowed_again_without_a_scheme()
    {
        await using var site = await StartAsync("1");
        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));
        await using (var context = db.NewContext())
        {
            var host = (await context.AllowedHomeHosts.SingleAsync(Ct)).Id;
            using var removed = await PostFormAsync(
                site.Client, "/feeds?handler=disallow", ("hostId", host.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Contains(_question, Text(await site.PostAsync("/feeds", ("url", "nas.example/feed.xml"))), StringComparison.Ordinal);
        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));

        Assert.NotNull((await FindFeedAsync(db, "http://nas.example/feed.xml"))?.AllowedHomeHostId);
    }

    [Theory]
    [InlineData("http://public.example/to?u=http://nas.example/secret.xml")] // a redirect
    [InlineData("http://public.example/links?u=http://nas.example/secret.xml")] // the only feed of a page
    [InlineData("nas.example/to?u=http://public.example/links?u=http://nas.example/secret.xml")] // there and back
    [InlineData("nas.example/to?u=http://public.example/links?u=http://nas.example/secret.xml%26u=http://public.example/feed.xml")]
    [InlineData("nas.example/to?u=http://public.example/links?u=http://nas.example/secret.xml%26u=http://public.example/a.xml%26u=http://public.example/b.xml")]
    public async Task Nothing_but_the_typed_address_gets_the_permission(string address)
    {
        await using var site = await StartAsync();
        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));

        var html = await site.PostAsync("/feeds?handler=allow", ("url", address));

        // Not offered to choose either: a choice from the typed host would be read with its permission.
        Assert.DoesNotContain("value=\"http://nas.example/secret.xml\"", html, StringComparison.Ordinal);
        // It got as far as the step before.
        Assert.Contains(site.Asked, a => a is "public.example/to" or "public.example/links");
        Assert.DoesNotContain("nas.example/secret.xml", site.Asked);
        Assert.Null(await FindFeedAsync(db, "http://nas.example/secret.xml"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_public_page_that_lists_an_address_at_home_gets_a_refusal_when_it_is_chosen(bool knownThere)
    {
        await using var site = await StartAsync();
        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/feed.xml"));
        if (knownThere)
        {
            // A feed that was read with a permission, and is followed no more: choosing it must not start that again.
            await site.PostAsync("/feeds", ("url", "nas.example/secret.xml"));
            await using var context = db.NewContext();
            var id = (await context.Feeds.SingleAsync(f => f.Url == "http://nas.example/secret.xml", Ct)).Id;
            await context.Subscriptions.Where(s => s.FeedId == id).ExecuteDeleteAsync(Ct);
            site.Asked.Clear();
        }

        var before = await SubscribedFeedIdsAsync(db);
        const string Typed = "http://public.example/links?u=http://nas.example/secret.xml&u=http://public.example/feed.xml";
        var html = await site.PostAsync("/feeds", ("url", Typed));
        Assert.Contains("Which one?", Text(html), StringComparison.Ordinal);

        var refusal = await site.PostAsync(
            "/feeds?handler=choose", ("url", Typed), ("allowed", "true"), ("feedUrl", "http://nas.example/secret.xml"));
        Assert.Contains(_refused, Text(refusal), StringComparison.Ordinal);

        // "Add feed" once more, with what the box holds now.
        var box = System.Text.RegularExpressions.Regex.Match(refusal, "id=\"feed-url\"[^>]*value=\"([^\"]*)\"");
        Assert.Equal(Typed, WebUtility.HtmlDecode(box.Groups[1].Value));
        await site.PostAsync("/feeds", ("url", WebUtility.HtmlDecode(box.Groups[1].Value)));

        Assert.DoesNotContain("nas.example/secret.xml", site.Asked);
        Assert.Equal(before, await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task A_page_at_home_with_several_feeds_reads_the_chosen_one_from_its_own_host_only()
    {
        await using var site = await StartAsync();
        const string Typed = "nas.example/links?u=/a.xml&u=http://other.example/b.xml&u=http://public.example/feed.xml";
        // The other host is allowed too, and its feed was followed once: neither lets this page bring it back.
        await site.PostAsync("/feeds?handler=allow", ("url", "other.example/b.xml"));
        await using (var context = db.NewContext())
        {
            await context.Subscriptions.ExecuteDeleteAsync(Ct);
        }

        site.Asked.Clear();

        var html = await site.PostAsync("/feeds?handler=allow", ("url", Typed));
        Assert.Contains("Which one?", Text(html), StringComparison.Ordinal);
        Assert.Contains("name=\"allowed\" value=\"true\"", html, StringComparison.Ordinal);

        var other = Text(await site.PostAsync(
            "/feeds?handler=choose", ("url", Typed), ("allowed", "true"), ("feedUrl", "http://other.example/b.xml")));
        Assert.Contains(_refused, other, StringComparison.Ordinal);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
        await site.PostAsync("/feeds?handler=choose", ("url", Typed), ("allowed", "true"), ("feedUrl", "http://nas.example/a.xml"));
        await site.PostAsync("/feeds?handler=choose", ("url", Typed), ("allowed", "true"), ("feedUrl", "http://public.example/feed.xml"));

        Assert.NotNull((await FindFeedAsync(db, "http://nas.example/a.xml"))?.AllowedHomeHostId);
        Assert.Null((await FindFeedAsync(db, "http://public.example/feed.xml"))?.AllowedHomeHostId);
        Assert.DoesNotContain("other.example/b.xml", site.Asked);
    }

    [Fact]
    public async Task A_page_at_home_that_links_a_public_feed_stores_no_permission()
    {
        await using var site = await StartAsync();

        await site.PostAsync("/feeds?handler=allow", ("url", "nas.example/links?u=http://public.example/feed.xml"));

        await using var context = db.NewContext();
        Assert.Equal(0, await context.AllowedHomeHosts.CountAsync(Ct));
        var feed = await context.Feeds.SingleAsync(Ct);
        Assert.Equal("http://public.example/feed.xml", feed.Url);
        Assert.Equal([feed.Id], await SubscribedFeedIdsAsync(db));
    }

    private static DateTimeOffset Now => new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private async Task AssertNothingStoredAsync()
    {
        await using var context = db.NewContext();
        Assert.Equal(0, await context.AllowedHomeHosts.CountAsync(Ct));
        Assert.Equal(0, await context.Feeds.CountAsync(Ct));
    }

    private async Task<Site> StartAsync(string? max = null)
    {
        // The tests of one class share a database.
        await using (var context = db.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM subscriptions; DELETE FROM feeds; DELETE FROM allowed_home_hosts", Ct);
        }

        var site = new Site();
        site.Server = await LocalHttpServer.StartAsync(app => app.Run(site.AnswerAsync));
        site.Factory = new TokamaWebFactory(
            db.ConnectionString,
            max is null ? null : new Dictionary<string, string?> { ["Feeds:Max"] = max },
            testServices: services =>
            {
                services.AddSingleton<IDnsResolver>(site);
                services.AddSingleton(new SafeHttpTestOptions
                {
                    RouteForTests = to =>
                    {
                        site.Connections.Enqueue(to);
                        return new IPEndPoint(IPAddress.Loopback, site.Server.Port);
                    },
                });
            });
        site.Factory.ClientOptions.AllowAutoRedirect = false;
        site.Client = site.Factory.CreateSignedInClient();
        return site;
    }

    /// <summary>
    /// Every path ending in <c>.xml</c> is a feed, <c>/to?u=</c> redirects, and <c>/links?u=…&amp;u=…</c> is a page that
    /// links those feeds. What was asked is in <see cref="Asked"/> as <c>host/path</c>.
    /// </summary>
    private sealed class Site : IDnsResolver, IAsyncDisposable
    {
        public LocalHttpServer Server { get; set; } = null!;

        public TokamaWebFactory Factory { get; set; } = null!;

        public HttpClient Client { get; set; } = null!;

        public ConcurrentQueue<string> Asked { get; } = new();

        public ConcurrentQueue<IPEndPoint> Connections { get; } = new();

        public async Task<string> PostAsync(string path, params (string Name, string Value)[] fields)
        {
            using var response = await PostFormAsync(Client, path, fields);
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            return await BodyAsync(response);
        }

        public async Task AnswerAsync(HttpContext context)
        {
            var path = context.Request.Path.Value!;
            Asked.Enqueue(context.Request.Host.Host + path);
            if (path == "/to")
            {
                context.Response.Redirect(context.Request.Query["u"].ToString());
            }
            else if (path == "/links")
            {
                context.Response.ContentType = "text/html";
                await context.Response.WriteAsync("<html><head>" + string.Concat(context.Request.Query["u"].Select(u =>
                    $"<link rel=\"alternate\" type=\"application/rss+xml\" href=\"{WebUtility.HtmlEncode(u)}\">")) + "</head></html>");
            }
            else if (path.EndsWith(".xml", StringComparison.Ordinal))
            {
                context.Response.ContentType = "application/rss+xml";
                await context.Response.WriteAsync(Fixture("rss2.xml"));
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) => Task.FromResult<IPAddress[]>(host switch
        {
            "public.example" => [IPAddress.Parse("93.184.216.34")],
            "nas.example" or "other.example" => [IPAddress.Parse("192.168.1.20")],
            _ => throw new SocketException((int)SocketError.HostNotFound),
        });

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
            await Server.DisposeAsync();
        }
    }
}
