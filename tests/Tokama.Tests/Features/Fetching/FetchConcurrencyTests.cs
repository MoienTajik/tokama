using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

public sealed class FetchConcurrencyTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _t = FetchHarness.Start;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_fetchers_never_fetch_the_same_feed_twice_and_a_second_round_adds_no_duplicates()
    {
        // Two hosts, one database, one clock. Both are created before any feed exists, because creating a harness clears the feeds.
        var settings = new Dictionary<string, string?> { ["Fetching:Parallelism"] = "4" };
        using var first = await FetchHarness.CreateAsync(db, settings: settings, names: true);
        using var second = await FetchHarness.CreateAsync(db, settings: settings, sharedClock: first.Clock, names: true);

        var requests = new ConcurrentDictionary<string, int>();
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed/{n:int}", (int n, HttpContext ctx) =>
        {
            requests.AddOrUpdate(n.ToString(System.Globalization.CultureInfo.InvariantCulture), 1, (_, c) => c + 1);
            return ctx.Response.WriteAsync(FeedXml.Rss(
                ($"a{n}", "A", _t.AddHours(-3)), ($"b{n}", "B", _t.AddHours(-2)), ($"c{n}", "C", _t.AddHours(-1))), Ct);
        }));
        first.NamesPort = second.NamesPort = server.Port;
        for (var n = 0; n < 24; n++)
        {
            await first.AddFeedAsync($"http://f{n}.example/feed/{n}");
        }

        await Task.WhenAll(first.RunUntilIdleAsync(), second.RunUntilIdleAsync());

        Assert.Equal(24, requests.Count);
        Assert.All(requests, r => Assert.Equal(1, r.Value));
        Assert.Equal(72, await ItemCountAsync());

        // 25 hours later every feed is due again; the server sends the same content.
        first.Clock!.Advance(TimeSpan.FromHours(25));
        await Task.WhenAll(first.RunUntilIdleAsync(), second.RunUntilIdleAsync());

        Assert.All(requests, r => Assert.Equal(2, r.Value));
        Assert.Equal(72, await ItemCountAsync());
        await using var context = db.NewContext();
        // A duplicate insert that the database refused would be saved as an error, not as items: it must not have happened.
        Assert.DoesNotContain(await context.Feeds.ToListAsync(Ct), f => f.LastErrorKind is not null || f.ConsecutiveErrors != 0);
        Assert.Equal(0, await context.Items.GroupBy(i => new { i.FeedId, i.Guid }).CountAsync(g => g.Count() > 1, Ct));
    }

    private async Task<int> ItemCountAsync()
    {
        await using var context = db.NewContext();
        return await context.Items.CountAsync(Ct);
    }
}
