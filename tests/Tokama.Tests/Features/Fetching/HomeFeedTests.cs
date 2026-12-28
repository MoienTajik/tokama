using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Feeds;
using Tokama.Features.Icons;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Features.Fetching.Pages;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>
/// Feeds on the owner's own network, read by the real fetcher with the address guard as in production: names come from a
/// made-up resolver, and a connection that passed every rule goes to a server on loopback.
/// </summary>
public sealed class HomeFeedTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _nas = "nas.example";
    private const string _public = "public.example";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_a_feed_that_links_to_the_permission_is_read_from_the_own_network()
    {
        await using var server = await ServerAsync();
        var net = new Net(server.Server.Port);
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        // The same host and port, once before the permission and once after it, as an OPML file brings it.
        var before = await h.AddFeedAsync("http://nas.example/before.xml");
        var host = await AllowAsync(_nas);
        var allowed = await h.AddFeedAsync("http://nas.example/allowed.xml", configure: f => f.AllowedHomeHostId = host);
        var after = await h.AddFeedAsync("http://nas.example/after.xml");

        // One host: the runner puts the later ones off by some seconds.
        for (var i = 0; i < 3; i++)
        {
            await h.RunUntilIdleAsync();
            h.Clock!.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(["nas.example/allowed.xml"], server.Asked);
        Assert.Single(net.Connections);
        Assert.NotEmpty(await h.ItemsAsync(allowed));
        foreach (var id in new[] { before, after })
        {
            Assert.Equal("blocked", (await h.FeedAsync(id)).LastErrorKind);
        }

        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains(_nas, StringComparison.Ordinal) || l.Contains("192.168.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_redirect_reaches_the_own_network_only_from_the_permission_and_never_on_the_way_back()
    {
        await using var server = await ServerAsync();
        var net = new Net(server.Server.Port);
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        var host = await AllowAsync(_nas);
        var outside = await h.AddFeedAsync(To(_public, "http://nas.example/secret.xml"));
        var there = await h.AddFeedAsync(
            To(_nas, To(_public, "http://nas.example/back.xml")), configure: f => f.AllowedHomeHostId = host);
        // A feed at home that has moved out keeps its link; its new address has no way back.
        var moved = await h.AddFeedAsync(To(_public, "http://nas.example/x.xml"), configure: f => f.AllowedHomeHostId = host);

        for (var i = 0; i < 4; i++)
        {
            await h.RunUntilIdleAsync();
            h.Clock!.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(
            ["nas.example/to", "public.example/to", "public.example/to", "public.example/to"],
            server.Asked.Order(StringComparer.Ordinal));
        Assert.Equal("blocked", (await h.FeedAsync(outside)).LastErrorKind);
        Assert.Equal("blocked", (await h.FeedAsync(there)).LastErrorKind);
        Assert.Equal("blocked", (await h.FeedAsync(moved)).LastErrorKind);
    }

    [Fact]
    public async Task What_a_feed_names_is_never_read_with_the_permission_also_for_a_feed_at_home()
    {
        await using var site = await PageSite.StartAsync();
        var net = new Net(site.Port);
        // Teaser feeds: one at home with links to itself, one outside whose articles and icon point home.
        // A second site outside, whose robots.txt redirects home.
        site.Answer = context => context.Request.Host.Host == "robots.example" && context.Request.Path == "/robots.txt"
            ? PageSite.Redirect(context, "http://nas.example/robots.txt")
            : context.Request.Host.Host == _public
            ? context.Request.Path == "/robots.txt" ? PageSite.Status(context, 404)
                : context.Request.Path == "/" ? PageSite.Html(context, "<link rel=icon href=http://nas.example/linked.png>")
                : PageSite.Redirect(context, "http://nas.example" + context.Request.Path)
            : PageSite.Html(context, $"<article><p>{PageSite.Long}</p></article>");
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        var host = await AllowAsync(_nas);
        var home = await h.AddFeedAsync("http://nas.example/feed/a", configure: f =>
        {
            f.AllowedHomeHostId = host;
            f.SiteUrl = "http://nas.example/";
        });
        var outside = await h.AddFeedAsync("http://public.example/feed/b", configure: f => f.SiteUrl = "http://public.example/");
        await h.AddFeedAsync("http://robots.example/feed/c");
        await h.RunUntilIdleAsync();

        await PageSite.RunPagesAsync(h);
        await h.Host.Services.GetRequiredService<IconRunner>().RunOnceAsync(Ct);

        Assert.NotEmpty(await h.ItemsAsync(home));
        Assert.NotEmpty(await h.ItemsAsync(outside));
        // The passes ran, for the feed at home too: its pages have a result and its icon was looked for.
        var homePages = await PageSite.RowsAsync(db, home);
        Assert.NotEmpty(homePages);
        Assert.All(homePages, page => Assert.NotNull(page.State));
        await using (var context = db.NewContext())
        {
            Assert.True(await context.FeedIcons.AnyAsync(i => i.FeedId == home, Ct));
        }

        Assert.Contains(site.Asked, a => a.StartsWith("public.example/p/", StringComparison.Ordinal));
        Assert.Contains("public.example/", site.Asked);
        Assert.Contains("robots.example/robots.txt", site.Asked);
        Assert.DoesNotContain(site.Asked, a => a.StartsWith(_nas, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("nas", "nas", true)]
    [InlineData("nas", null, false)]
    [InlineData(null, "nas", false)]
    [InlineData("nas", "other", false)]
    public async Task A_moved_feed_is_merged_only_into_one_with_the_same_permission(string? from, string? to, bool merged)
    {
        await using var server = await ServerAsync();
        var net = new Net(server.Server.Port);
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        var nas = await AllowAsync(_nas);
        var other = await AllowAsync("other.example");
        long? Link(string? name) => name switch { "nas" => nas, "other" => other, _ => null };
        var name = from is null ? _public : _nas;
        var target = $"http://{name}/new.xml";
        var old = await h.AddFeedAsync(To(name, target), configure: f => f.AllowedHomeHostId = Link(from));
        var existing = await h.AddFeedAsync(target, due: TimeSpan.FromHours(1), configure: f => f.AllowedHomeHostId = Link(to));

        await h.RunOnceAsync();

        var row = await h.FeedAsync(old);
        Assert.Equal(merged ? "http_301" : null, row.LastErrorKind);
        Assert.Equal(To(name, target), row.Url);
        Assert.Equal(merged ? [existing] : new[] { old, existing }, await h.FollowedAsync());
    }

    [Fact]
    public async Task Allowing_while_a_read_without_the_permission_runs_drops_that_read()
    {
        await using var server = await ServerAsync();
        var net = new Net(server.Server.Port) { Hold = new TaskCompletionSource() };
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        var feed = await h.AddFeedAsync("http://nas.example/feed.xml");
        Assert.Equal(1, await h.Runner.StartDueAsync(Ct));
        await net.Held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        await using var web = new TokamaWebFactory(db.ConnectionString, clockStart: h.Now);
        await using (var scope = web.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<FeedStore>().SubscribeAsync(feed, new HomeHost(_nas, 80), Ct);
        }

        net.Hold.SetResult();
        await h.Runner.DrainAsync();

        var row = await h.FeedAsync(feed);
        Assert.Equal((FeedStatus.Active, null, 0), (row.Status, row.LastErrorKind, row.ConsecutiveErrors));
        Assert.Equal(h.Now, row.NextFetchAt);
        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task Taking_the_permission_back_while_a_read_runs_drops_that_read_and_the_next_one_asks_nothing()
    {
        await using var server = await ServerAsync();
        server.Hold = new TaskCompletionSource();
        var net = new Net(server.Server.Port);
        using var h = await FetchHarness.CreateAsync(db, services: net.Register);
        var host = await AllowAsync(_nas);
        var feed = await h.AddFeedAsync("http://nas.example/feed.xml", configure: f => f.AllowedHomeHostId = host);
        Assert.Equal(1, await h.Runner.StartDueAsync(Ct));
        await server.Held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        await using var web = new TokamaWebFactory(db.ConnectionString, clockStart: h.Now);
        await using (var scope = web.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<FeedStore>().DisallowAsync(host, Ct));
        }

        server.Hold.SetResult();
        await h.Runner.DrainAsync();

        var row = await h.FeedAsync(feed);
        Assert.Equal((FeedStatus.Failing, "blocked", 10), (row.Status, row.LastErrorKind, row.ConsecutiveErrors));
        Assert.Empty(await h.ItemsAsync(feed));
        await h.MakeDueAsync();
        await h.RunOnceAsync();
        row = await h.FeedAsync(feed);
        Assert.Equal(("blocked", 11), (row.LastErrorKind, row.ConsecutiveErrors));
        Assert.Single(server.Asked);
    }

    private static string To(string name, string target) => $"http://{name}/to?u={Uri.EscapeDataString(target)}";

    private async Task<long> AllowAsync(string name)
    {
        await using var context = db.NewContext();
        var found = await context.AllowedHomeHosts.SingleOrDefaultAsync(a => a.Host == name && a.Port == 80, Ct);
        if (found is null)
        {
            found = new AllowedHomeHost { Host = name, Port = 80, CreatedAt = FetchHarness.Start };
            context.AllowedHomeHosts.Add(found);
            await context.SaveChangesAsync(Ct);
        }

        return found.Id;
    }

    private static async Task<Feeds> ServerAsync()
    {
        var feeds = new Feeds();
        feeds.Server = await LocalHttpServer.StartAsync(app => app.Run(async context =>
        {
            feeds.Asked.Enqueue(context.Request.Host.Host + context.Request.Path);
            if (context.Request.Path == "/to")
            {
                context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                context.Response.Headers.Location = context.Request.Query["u"].ToString();
                return;
            }

            if (feeds.Hold is { } hold)
            {
                feeds.Held.TrySetResult();
                await hold.Task;
            }

            context.Response.ContentType = "application/rss+xml";
            await context.Response.WriteAsync(FeedXml.Rss(("one", "One", FetchHarness.Start.AddHours(-1))));
        }));
        return feeds;
    }

    /// <summary>What was asked, as <c>host/path</c>. With <see cref="Hold"/>, an answer waits.</summary>
    private sealed class Feeds : IAsyncDisposable
    {
        public LocalHttpServer Server { get; set; } = null!;

        public ConcurrentQueue<string> Asked { get; } = new();

        public TaskCompletionSource? Hold { get; set; }

        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask DisposeAsync() => Server.DisposeAsync();
    }

    /// <summary><c>public.example</c> and <c>robots.example</c> are out on the internet, the other names are at home.</summary>
    private sealed class Net(int port) : IDnsResolver
    {
        public ConcurrentQueue<IPEndPoint> Connections { get; } = new();

        /// <summary>With it, a name is answered only once this is done.</summary>
        public TaskCompletionSource? Hold { get; init; }

        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Register(IServiceCollection services)
        {
            services.AddSingleton<IDnsResolver>(this);
            // Loopback is not opened here, unlike in the other fetch tests.
            services.AddSingleton(new SafeHttpTestOptions
            {
                RouteForTests = to =>
                {
                    Connections.Enqueue(to);
                    return new IPEndPoint(IPAddress.Loopback, port);
                },
            });
        }

        public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
        {
            if (Hold is { } hold)
            {
                Held.TrySetResult();
                await hold.Task.WaitAsync(ct);
            }

            return host switch
            {
                _public or "robots.example" => [IPAddress.Parse("93.184.216.34")],
                _nas or "other.example" => [IPAddress.Parse("192.168.1.20")],
                _ => throw new SocketException((int)SocketError.HostNotFound),
            };
        }
    }
}
