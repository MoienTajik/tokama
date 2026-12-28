using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Icons;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.Fetching;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Icons;

/// <summary>The app with the fetching workers only, against a real server on loopback. The clock is fake.</summary>
public sealed class IconWorkerTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TimeSpan Days(int days) => TimeSpan.FromDays(days);

    [Theory]
    [InlineData(FeedIconFormat.Png)]
    [InlineData(FeedIconFormat.Jpeg)]
    public async Task A_sites_icon_is_stored_with_its_format_and_version_and_checked_again_in_30_days(FeedIconFormat format)
    {
        var file = format == FeedIconFormat.Png ? IconBytes.Png() : IconBytes.Jpeg();
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", () => Page("<link rel=icon href=/i>"));
            app.MapGet("/i", () => Results.Bytes(file, "text/plain")); // the site's type says nothing
        });
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);

        await RunAsync(h);

        var icon = await IconAsync(feed);
        Assert.Equal(file, icon.Content);
        Assert.Equal(format, icon.Format);
        Assert.Matches("^[0-9a-f]{16}$", icon.Version);
        Assert.Equal(h.Now + Days(30), icon.NextCheckAt);
        Assert.Null(icon.LockedUntil);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task A_version_is_the_feeds_own_and_stays_until_the_bytes_change()
    {
        var file = IconBytes.Ico();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/favicon.ico", () => Results.Bytes(file)));
        using var h = await FetchHarness.CreateAsync(db);
        var one = await AddAsync(h, server);
        var two = await h.AddFeedAsync(server.Url("/other").AbsoluteUri, configure: f =>
        {
            f.SiteUrl = server.Url("/").AbsoluteUri;
            f.LastFetchedAt = h.Now;
        });
        await RunAsync(h);
        var first = (await IconAsync(one)).Version;
        Assert.NotEqual(first, (await IconAsync(two)).Version);

        h.Clock!.Advance(Days(31));
        await RunAsync(h);
        Assert.Equal(first, (await IconAsync(one)).Version);

        file = IconBytes.Png();
        h.Clock!.Advance(Days(31));
        await RunAsync(h);
        Assert.NotEqual(first, (await IconAsync(one)).Version);
    }

    [Fact]
    public async Task A_site_with_only_an_svg_is_asked_again_in_7_days()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", () => Page("<link rel=icon href=/i.svg>"));
            app.MapGet("/favicon.ico", () => Results.Bytes(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'>" + new string(' ', 100) + "</svg>")));
        });
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);

        await RunAsync(h);

        var icon = await IconAsync(feed);
        Assert.Null(icon.Content);
        Assert.Null(icon.Format);
        Assert.Null(icon.Version);
        Assert.Equal(h.Now + Days(7), icon.NextCheckAt);
        Assert.Null(icon.LockedUntil);
    }

    [Fact]
    public async Task A_refresh_that_fails_keeps_the_stored_icon_for_another_30_days()
    {
        var broken = false;
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/favicon.ico", () => broken ? Results.StatusCode(500) : Results.Bytes(IconBytes.Ico())));
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);
        await RunAsync(h);
        var stored = await IconAsync(feed);
        broken = true;
        h.Clock!.Advance(Days(31));

        await RunAsync(h);

        var icon = await IconAsync(feed);
        Assert.Equal(IconBytes.Ico(), icon.Content);
        Assert.Equal(stored.Version, icon.Version);
        Assert.Equal(h.Now + Days(30), icon.NextCheckAt);
    }

    [Theory]
    [InlineData(600 * 1024, "/i.png")] // more than is read: the link near the start counts, the better one at the end does not
    [InlineData(6 * 1024 * 1024, "/favicon.ico")] // more than is downloaded
    public async Task A_large_page_is_read_at_its_start_and_a_larger_one_not_at_all(int size, string expected)
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", () => Page("<link rel=icon href=/i.png>" + new string('a', size) + "<link rel=apple-touch-icon href=/late.png>"));
            app.MapGet("/i.png", () => Results.Bytes(IconBytes.Png()));
            app.MapGet("/favicon.ico", () => Results.Bytes(IconBytes.Ico()));
        });
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);

        await RunAsync(h);

        Assert.Equal(expected == "/i.png" ? FeedIconFormat.Png : FeedIconFormat.Ico, (await IconAsync(feed)).Format);
    }

    [Fact]
    public async Task A_link_to_a_private_address_is_refused()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/", () => Page("<link rel=icon href='http://10.0.0.1/x.png'>")));
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);

        await RunAsync(h);

        Assert.Null((await IconAsync(feed)).Content);
        Assert.Contains(h.Logs.Lines, l => l.Contains($"Icon of feed {feed}: none, 3 requests", StringComparison.Ordinal));
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task A_feed_gets_20_seconds_in_all_and_the_next_one_is_handled()
    {
        using var arrived = new SemaphoreSlim(0);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task HangAsync(HttpContext context)
        {
            arrived.Release();
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }

        await using var slow = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", async () =>
            {
                arrived.Release();
                await release.Task;
                return Page("<link rel=icon href=/i.png>");
            });
            app.MapGet("/i.png", HangAsync);
            app.MapGet("/favicon.ico", HangAsync);
        });
        await using var fine = await LocalHttpServer.StartAsync(app => app.MapGet("/favicon.ico", () => Results.Bytes(IconBytes.Ico())));
        using var h = await FetchHarness.CreateAsync(db);
        var hanging = await AddAsync(h, slow);
        var other = await AddAsync(h, fine);

        var run = RunAsync(h);

        // The page answers after 9 s, the link hangs for 10, and favicon.ico gets the second that is left.
        foreach (var seconds in new[] { 9, 10, 1 })
        {
            Assert.True(await arrived.WaitAsync(_wait, Ct));
            h.Clock!.Advance(TimeSpan.FromSeconds(seconds));
            release.TrySetResult();
        }

        await run.WaitAsync(_wait, Ct);
        Assert.Null((await IconAsync(hanging)).Content);
        Assert.NotNull((await IconAsync(other)).Content);
    }

    [Fact]
    public async Task Only_a_fetched_feed_that_somebody_follows_is_asked()
    {
        await using var server = await LocalHttpServer.StartAsync(_ => { });
        using var h = await FetchHarness.CreateAsync(db);
        var neverFetched = await h.AddFeedAsync(server.Url("/a").AbsoluteUri);
        var unfollowed = await h.AddFeedAsync(server.Url("/b").AbsoluteUri, subscribed: false, configure: f => f.LastFetchedAt = h.Now);
        var left = await h.AddFeedAsync(server.Url("/c").AbsoluteUri, subscribed: false, configure: f => f.LastFetchedAt = h.Now);
        await h.SqlAsync($"INSERT INTO feed_icons (feed_id, next_check_at) VALUES ({left}, {new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)})");

        await RunAsync(h);

        await using var context = db.NewContext();
        var rows = await context.FeedIcons.Where(i => i.FeedId == neverFetched || i.FeedId == unfollowed || i.FeedId == left)
            .Select(i => i.FeedId).ToListAsync(Ct);
        Assert.Equal([left], rows);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task A_feed_without_a_site_address_is_asked_at_its_origin_only()
    {
        var asked = new List<string>();
        await using var server = await LocalHttpServer.StartAsync(app => app.Use((HttpContext context, RequestDelegate next) =>
        {
            asked.Add(context.Request.Path + context.Request.QueryString);
            return next(context);
        }));
        using var h = await FetchHarness.CreateAsync(db);
        await h.AddFeedAsync(server.Url("/private/token123/feed?key=abc").AbsoluteUri, configure: f => f.LastFetchedAt = h.Now);

        await RunAsync(h);

        Assert.Equal(["/", "/favicon.ico"], asked);
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains($"127.0.0.1:{server.Port}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_claimed_feed_is_not_taken_twice_and_a_result_after_the_lease_is_gone_is_dropped(bool leaseLost)
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", async () =>
            {
                arrived.TrySetResult();
                await release.Task;
                return Results.NotFound();
            });
            app.MapGet("/favicon.ico", () => Results.Bytes(IconBytes.Ico()));
        });
        using var h = await FetchHarness.CreateAsync(db);
        var feed = await AddAsync(h, server);
        var first = RunAsync(h);
        await arrived.Task.WaitAsync(_wait, Ct);

        if (leaseLost)
        {
            DateTimeOffset taken;
            await using (var context = db.NewContext())
            {
                taken = (await context.FeedIcons.AsNoTracking().SingleAsync(i => i.FeedId == feed, Ct)).LockedUntil!.Value.AddHours(1);
            }

            await h.SqlAsync($"UPDATE feed_icons SET locked_until = {taken} WHERE feed_id = {feed}");
        }
        else
        {
            await RunAsync(h).WaitAsync(_wait, Ct);
            Assert.Equal(1, server.Requests);
        }

        release.SetResult();
        await first.WaitAsync(_wait, Ct);

        var icon = await IconAsync(feed);
        Assert.Equal(leaseLost, icon.Content is null);
        Assert.Equal(leaseLost, icon.LockedUntil is not null);
        Assert.Contains(h.Logs.Lines, l => l.Contains($"Icon of feed {feed}: {(leaseLost ? "discarded" : "stored")},", StringComparison.Ordinal));
    }

    private static Task RunAsync(FetchHarness h) => h.Host.Services.GetRequiredService<IconRunner>().RunOnceAsync(Ct);

    private static Task<long> AddAsync(FetchHarness h, LocalHttpServer server) =>
        h.AddFeedAsync(server.Url("/feed").AbsoluteUri, configure: f =>
        {
            f.SiteUrl = server.Url("/").AbsoluteUri;
            f.LastFetchedAt = h.Now;
        });

    private async Task<FeedIcon> IconAsync(long feedId)
    {
        await using var context = db.NewContext();
        return await context.FeedIcons.AsNoTracking().SingleAsync(i => i.FeedId == feedId, Ct);
    }

    private static IResult Page(string body) => Results.Text("<!doctype html><head>" + body, "text/html");
}
