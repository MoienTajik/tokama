using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>
/// Size caps and time-outs. These use the system clock: under a fake clock SafeHttp's time-out never fires. Feeds are due
/// relative to the real time.
/// </summary>
public sealed class FetchLimitTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Canonical(LocalHttpServer server, string path) => FetchHarness.Canonical(server.Url(path));

    [Theory]
    [InlineData("content_length")]
    [InlineData("chunked")]
    [InlineData("gzip_bomb")]
    public async Task A_body_over_the_cap_is_too_large(string how)
    {
        // Only the cap: with a short time-out, a busy machine reports "timeout" before the body reaches the cap.
        using var h = await FetchHarness.CreateAsync(
            db, systemClock: true, settings: new Dictionary<string, string?> { ["Fetching:MaxBodyBytes"] = "1048576" });
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", async ctx =>
        {
            var big = new byte[2 * 1024 * 1024];
            switch (how)
            {
                case "content_length":
                    ctx.Response.ContentLength = big.Length;
                    await ctx.Response.Body.WriteAsync(big, Ct);
                    break;
                case "chunked":
                    for (var i = 0; i < 4; i++)
                    {
                        await ctx.Response.Body.WriteAsync(big.AsMemory(0, 512 * 1024), Ct);
                        await ctx.Response.Body.FlushAsync(Ct);
                    }

                    break;
                default:
                    using (var zipped = new MemoryStream())
                    {
                        using (var gzip = new GZipStream(zipped, CompressionLevel.SmallestSize, leaveOpen: true))
                        {
                            gzip.Write(new byte[10 * 1024 * 1024]);
                        }

                        ctx.Response.Headers.ContentEncoding = "gzip";
                        await ctx.Response.Body.WriteAsync(zipped.ToArray(), Ct);
                    }

                    break;
            }
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        Assert.Equal("too_large", (await h.FeedAsync(id)).LastErrorKind);
    }

    [Fact]
    public async Task Headers_followed_by_a_stalled_body_time_out()
    {
        using var h = await FetchHarness.CreateAsync(
            db, systemClock: true, settings: new Dictionary<string, string?> { ["Fetching:RequestTimeout"] = "00:00:01" });
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", async ctx =>
        {
            ctx.Response.ContentLength = 100_000;
            await ctx.Response.Body.FlushAsync(Ct);
            await Task.Delay(Timeout.Infinite, ctx.RequestAborted);
        }));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        var watch = Stopwatch.StartNew();
        await h.RunOnceAsync();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
        Assert.Equal("timeout", (await h.FeedAsync(id)).LastErrorKind);
    }

    [Fact]
    public async Task A_body_just_under_the_default_cap_is_read()
    {
        using var h = await FetchHarness.CreateAsync(db, systemClock: true);
        var date = h.Now.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var text = new string('a', (8 * 1024 * 1024 / 4) - 1024);
        var body = "<?xml version=\"1.0\"?><rss version=\"2.0\"><channel><title>Big</title>"
            + string.Concat(Enumerable.Range(0, 4).Select(i => $"<item><guid>g{i}</guid><pubDate>{date}</pubDate><description>{text}</description></item>"))
            + "</channel></rss>";
        Assert.InRange(body.Length, (8 * 1024 * 1024) - (8 * 1024), 8 * 1024 * 1024);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(body, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        await h.RunOnceAsync();

        Assert.Null((await h.FeedAsync(id)).LastErrorKind);
        Assert.Equal(4, (await h.ItemsAsync(id)).Count);
    }

    [Fact]
    public async Task A_feed_of_50000_items_stores_the_200_newest()
    {
        using var h = await FetchHarness.CreateAsync(db, systemClock: true);
        var now = h.Now;
        var rss = new StringBuilder("""<?xml version="1.0"?><rss version="2.0"><channel><title>Big</title>""");
        for (var i = 0; i < 50_000; i++)
        {
            rss.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"<item><title>t{i}</title><guid>g{i}</guid><pubDate>{now.AddMinutes(-i).ToString("R", System.Globalization.CultureInfo.InvariantCulture)}</pubDate></item>");
        }

        var body = rss.Append("</channel></rss>").ToString();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx => ctx.Response.WriteAsync(body, Ct)));
        var id = await h.AddFeedAsync(Canonical(server, "/feed"));

        var watch = Stopwatch.StartNew();
        await h.RunOnceAsync();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        var items = await h.ItemsAsync(id);
        Assert.Equal(200, items.Count);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"g{i}").Order(StringComparer.Ordinal), items.Select(i => i.Guid).Order(StringComparer.Ordinal));
    }
}
