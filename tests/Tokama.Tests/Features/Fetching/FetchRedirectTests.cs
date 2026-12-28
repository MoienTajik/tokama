using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>Permanent and temporary redirects, merges, and redirects to places the fetcher must not go.</summary>
public sealed class FetchRedirectTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _t = FetchHarness.Start;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Canonical(LocalHttpServer server, string path) => FetchHarness.Canonical(server.Url(path));

    private static Task Redirect(HttpContext ctx, int status, string location)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.Headers.Location = location;
        return Task.CompletedTask;
    }

    private static Task<LocalHttpServer> Server(Action<WebApplication>? more = null) => LocalHttpServer.StartAsync(app =>
    {
        app.MapGet("/new", ctx => ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct));
        app.MapGet("/301", ctx => Redirect(ctx, 301, "/new"));
        app.MapGet("/308", ctx => Redirect(ctx, 308, "/new"));
        app.MapGet("/302", ctx => Redirect(ctx, 302, "/new"));
        app.MapGet("/301-302", ctx => Redirect(ctx, 301, "/302"));
        app.MapGet("/301-404", ctx => Redirect(ctx, 301, "/missing"));
        app.MapGet("/missing", ctx =>
        {
            ctx.Response.StatusCode = 404;
            return Task.CompletedTask;
        });
        more?.Invoke(app);
    });

    [Theory]
    [InlineData("/301")]
    [InlineData("/308")]
    [InlineData("/301-302")] // the leading permanent hop counts, the later temporary one does not undo it
    public async Task A_permanent_redirect_moves_the_feed_address_and_the_items_are_stored(string start)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server();
        var target = start == "/301-302" ? "/302" : "/new";
        var id = await h.AddFeedAsync(Canonical(server, start));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal(Canonical(server, target), feed.Url);
        Assert.Single(await h.ItemsAsync(id));
        Assert.Equal(FeedStatus.Active, feed.Status);

        // The next fetch asks the new address directly.
        var requestsBefore = server.Requests;
        await h.AdvanceToNextFetchAsync(id);
        await h.RunOnceAsync();
        Assert.True(server.Requests - requestsBefore <= (target == "/302" ? 2 : 1));
    }

    [Fact]
    public async Task A_temporary_redirect_keeps_the_address_and_stores_the_items()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server();
        var id = await h.AddFeedAsync(Canonical(server, "/302"));

        await h.RunOnceAsync();

        Assert.Equal(Canonical(server, "/302"), (await h.FeedAsync(id)).Url);
        Assert.Single(await h.ItemsAsync(id));
    }

    [Fact]
    public async Task A_permanent_redirect_to_a_failure_keeps_the_address()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server();
        var id = await h.AddFeedAsync(Canonical(server, "/301-404"));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal(Canonical(server, "/301-404"), feed.Url);
        Assert.Equal("http_404", feed.LastErrorKind);
    }

    [Fact]
    public async Task A_permanent_redirect_to_an_existing_feed_merges_the_follow_and_ends_the_old_feed()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server();
        var old = await h.AddFeedAsync(Canonical(server, "/301"), subscribed: false);
        var target = await h.AddFeedAsync(Canonical(server, "/new"), subscribed: false, due: TimeSpan.FromDays(1));
        await h.SubscribeAsync(old);
        await h.SubscribeAsync(target);
        var targetBefore = await h.FeedAsync(target);

        await h.RunOnceAsync();

        Assert.Equal([target], await h.FollowedAsync());
        var merged = await h.FeedAsync(old);
        Assert.Equal(FeedStatus.Gone, merged.Status);
        Assert.Equal("http_301", merged.LastErrorKind);
        Assert.Equal(1, merged.ConsecutiveErrors);
        Assert.Null(merged.LockedUntil);
        Assert.Empty(await h.ItemsAsync(old));
        Assert.Empty(await h.ItemsAsync(target));
        Assert.Equivalent(targetBefore, await h.FeedAsync(target));
        Assert.Contains(h.Logs.Lines, l => l.Contains($"Feed {old} moved permanently and was merged into feed {target}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_permanent_redirect_to_a_gone_feed_is_neither_renamed_nor_merged()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server();
        var old = await h.AddFeedAsync(Canonical(server, "/301"));
        await h.AddFeedAsync(Canonical(server, "/new"), subscribed: false, status: FeedStatus.Gone);

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(old);
        Assert.Equal(Canonical(server, "/301"), feed.Url);
        Assert.Equal(FeedStatus.Active, feed.Status);
        Assert.Single(await h.ItemsAsync(old));
    }

    [Theory]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://localhost/")]
    public async Task A_redirect_to_a_private_address_is_blocked_and_the_address_stays(string location)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server(app => app.MapGet("/private", ctx => Redirect(ctx, 301, location)));
        var id = await h.AddFeedAsync(Canonical(server, "/private"));

        await h.RunOnceAsync();

        var feed = await h.FeedAsync(id);
        Assert.Equal("blocked", feed.LastErrorKind);
        Assert.Equal(Canonical(server, "/private"), feed.Url);
    }

    [Fact]
    public async Task Six_redirects_are_too_many()
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server(app => app.MapGet("/hop/{n:int}", (int n, HttpContext ctx) => Redirect(ctx, 302, $"/hop/{n + 1}")));
        var id = await h.AddFeedAsync(Canonical(server, "/hop/0"));

        await h.RunOnceAsync();

        Assert.Equal("too_many_redirects", (await h.FeedAsync(id)).LastErrorKind);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    public async Task A_redirect_to_another_scheme_is_an_invalid_url(string location)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server(app => app.MapGet("/odd", ctx => Redirect(ctx, 302, location)));
        var id = await h.AddFeedAsync(Canonical(server, "/odd"));

        await h.RunOnceAsync();

        Assert.Equal("invalid_url", (await h.FeedAsync(id)).LastErrorKind);
    }

    [Fact]
    public async Task A_permanent_redirect_to_another_host_never_renames_the_row_and_the_new_address_gets_a_clean_row()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var redirect = false;
        var published = false;
        await using var other = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(published
            ? FeedXml.Rss("Popular", ("real-1", "Real one", _t), ("future-post", "REAL future post", _t.AddHours(3)))
            : FeedXml.Rss("Popular", ("real-1", "Real one", _t)), Ct)));
        await using var first = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            if (redirect)
            {
                return Redirect(ctx, 301, other.Url("/feed").AbsoluteUri);
            }

            return ctx.Response.WriteAsync(FeedXml.Rss("Attacker", ("phish-1", "ATTACKER phish", _t.AddMinutes(-5)), ("future-post", "ATTACKER fake", _t.AddMinutes(-4))), Ct);
        }));
        var id = await h.AddFeedAsync(Canonical(first, "/feed"));
        await h.RunOnceAsync();
        redirect = true;
        await h.AdvanceToNextFetchAsync(id);

        await h.RunOnceAsync();

        // Another port is another site: the row keeps its address, and no row has the other server's address.
        Assert.Equal(Canonical(first, "/feed"), (await h.FeedAsync(id)).Url);
        await using (var context = db.NewContext())
        {
            Assert.DoesNotContain(await context.Feeds.Select(f => f.Url).ToListAsync(Ct), u => u == Canonical(other, "/feed"));
        }

        // Somebody adds the new address (what Feeds does): its own row, and the next fetch merges the old row into it.
        var clean = await h.AddFeedAsync(Canonical(other, "/feed"), subscribed: false);
        await h.AdvanceToNextFetchAsync(id);
        await h.RunOnceAsync();

        Assert.DoesNotContain(await h.ItemsAsync(clean), i => i.Title.StartsWith("ATTACKER", StringComparison.Ordinal));
        var old = await h.FeedAsync(id);
        Assert.Equal(FeedStatus.Gone, old.Status);
        Assert.Equal("http_301", old.LastErrorKind);

        published = true;
        await h.AdvanceToNextFetchAsync(clean);
        await h.RunOnceAsync();
        Assert.Equal("REAL future post", Assert.Single(await h.ItemsAsync(clean), i => i.Guid == "future-post").Title);
    }
}
