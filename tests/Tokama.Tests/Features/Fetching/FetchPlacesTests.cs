using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Fetching;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>Each fetch has a place of its own, and a busy host's feeds go back.</summary>
public sealed class FetchPlacesTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _t = FetchHarness.Start;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Xml() => FeedXml.Rss(("a", "Alpha", _t.AddHours(-1)));

    [Fact]
    public async Task A_slow_host_holds_back_no_other_host()
    {
        using var h = await FetchHarness.CreateAsync(db, names: true);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new ConcurrentQueue<string>();
        int active = 0, mostAtOnce = 0, slowActive = 0;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", async (string name, HttpContext ctx) =>
        {
            requests.Enqueue(name);
            Interlocked.Increment(ref active);
            var slow = ctx.Request.Host.Host == "slow.example";
            if (slow)
            {
                mostAtOnce = Math.Max(mostAtOnce, Interlocked.Increment(ref slowActive));
                await release.Task;
            }

            await ctx.Response.WriteAsync(Xml(), Ct);
            if (slow)
            {
                Interlocked.Decrement(ref slowActive);
            }

            Interlocked.Decrement(ref active);
        }));
        h.NamesPort = server.Port;
        var slow = new List<long>();
        for (var i = 0; i < 9; i++)
        {
            // The last one added is the longest due: the order of the rows is not the order of the queue.
            slow.Add(await h.AddFeedAsync($"http://slow.example/{i}", due: TimeSpan.FromMinutes(-12 - i)));
        }

        var quick = await h.AddFeedAsync("http://quick.example/q");

        await h.Host.StartAsync(Ct);

        // The clock does not move: the quick feed needs nothing but a free place.
        await UntilAsync(async () => (await h.FeedAsync(quick)).LastFetchedAt is not null && requests.Contains("8")
            && await AllAsync(h, slow.Take(8), f => f.LockedUntil is null && f.NextFetchAt > _t));
        Assert.Equal(["8", "q"], requests.Order());
        for (var i = 0; i < 8; i++)
        {
            var feed = await h.FeedAsync(slow[i]);
            Assert.Equal(_t.AddSeconds(5 * (8 - i)), feed.NextFetchAt);
            Assert.Null(feed.LockedUntil);
            Assert.Null(feed.LastFetchedAt);
            Assert.Equal((0, (string?)null), (feed.ConsecutiveErrors, feed.LastErrorKind));
        }

        release.SetResult();
        await UntilAsync(
            () => AllAsync(h, slow, f => f.LastFetchedAt is not null),
            tick: () =>
            {
                // Never while a request is open: its time-out would run on this clock.
                if (Volatile.Read(ref active) == 0)
                {
                    h.Clock!.Advance(TimeSpan.FromSeconds(5));
                }
            });

        Assert.Equal(["0", "1", "2", "3", "4", "5", "6", "7", "8", "q"], requests.Order());
        Assert.Equal(1, mostAtOnce);
        await h.Host.StopAsync(Ct);
    }

    [Fact]
    public async Task The_next_feed_of_a_host_waits_for_the_rest_of_the_gap()
    {
        var gap = TimeSpan.FromSeconds(2);
        var clock = new WaitsClock(_t, gap);
        using var h = await FetchHarness.CreateAsync(
            db, settings: new() { ["Fetching:MinHostGap"] = "00:00:02" }, sharedClock: clock);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", ctx => ctx.Response.WriteAsync(Xml(), Ct)));
        await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/one")));
        await h.RunOnceAsync();
        await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/two")));

        var run = h.RunOnceAsync();
        await UntilAsync(() => Task.FromResult(clock.Waits.Count == 1));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, server.Requests);
        Assert.False(run.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await run;

        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task A_give_back_after_the_lease_was_lost_changes_nothing()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var id = await h.AddFeedAsync("http://a.example/f", configure: f => f.LockedUntil = _t.AddMinutes(5));
        var before = await h.FeedAsync(id);

        await h.Host.Services.GetRequiredService<FeedStore>().GiveBackAsync([(id, _t.AddSeconds(5))], _t.AddMinutes(4), Ct);

        Assert.Equivalent(before, await h.FeedAsync(id));
    }

    [Theory]
    [InlineData(200, 4800)] // 20 s of request and 4 s of parse
    [InlineData(500, 4000)] // the request only: nothing is parsed
    public async Task A_slow_feed_comes_back_after_200_times_what_it_took(int status, int afterSeconds)
    {
        FetchHarness? harness = null;
        using var h = await FetchHarness.CreateAsync(db, services: s => s.AddSingleton<FeedParse>((body, type, baseUrl) =>
        {
            harness!.Clock!.Advance(TimeSpan.FromSeconds(4));
            return FeedParser.Parse(body, type, baseUrl);
        }));
        harness = h;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", ctx =>
        {
            h.Clock!.Advance(TimeSpan.FromSeconds(20));
            ctx.Response.StatusCode = status;
            return ctx.Response.WriteAsync(Xml(), Ct);
        }));
        var id = await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/feed")));

        await h.RunOnceAsync();

        Assert.Equal(_t.AddSeconds(20 + afterSeconds), (await h.FeedAsync(id)).NextFetchAt);
    }

    [Fact]
    public async Task A_stop_during_a_request_writes_nothing_and_the_feed_is_read_after_its_lease()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", async ctx =>
        {
            await release.Task;
            await ctx.Response.WriteAsync(Xml(), Ct);
        }));
        var id = await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/feed")));
        var before = await h.FeedAsync(id);
        await h.Host.StartAsync(Ct);
        await UntilAsync(() => Task.FromResult(server.Requests == 1));

        await h.Host.StopAsync(Ct);

        Assert.True(h.Runner.DrainAsync().IsCompleted);
        var stopped = await h.FeedAsync(id);
        Assert.Equal(_t.AddMinutes(5), stopped.LockedUntil);
        stopped.LockedUntil = before.LockedUntil;
        Assert.Equivalent(before, stopped);

        release.SetResult();
        Assert.False(await h.RunOnceAsync());
        h.Clock!.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        Assert.True(await h.RunOnceAsync());
        Assert.NotNull((await h.FeedAsync(id)).LastFetchedAt);
    }

    [Fact]
    public async Task When_every_place_hangs_for_a_lease_the_runner_fails_until_one_is_free()
    {
        using var entered = new SemaphoreSlim(0);
        using var release = new ManualResetEventSlim();
        using var h = await FetchHarness.CreateAsync(
            db, settings: new() { ["Fetching:Parallelism"] = "1" },
            services: s => s.AddSingleton<FeedParse>((body, type, baseUrl) =>
            {
                entered.Release();
                release.Wait(Ct);
                return FeedParser.Parse(body, type, baseUrl);
            }));
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", ctx => ctx.Response.WriteAsync(Xml(), Ct)));
        await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/one")));
        Assert.Equal(1, await h.Runner.StartDueAsync(Ct));
        await entered.WaitAsync(Ct);

        h.Clock!.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(0, await h.Runner.StartDueAsync(Ct));
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Runner.StartDueAsync(Ct));

        release.Set();
        await h.Runner.DrainAsync();
        await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/two")));
        Assert.Equal(1, await h.Runner.StartDueAsync(Ct));
        await h.Runner.DrainAsync();
    }

    private static async Task<bool> AllAsync(FetchHarness h, IEnumerable<long> ids, Func<Feed, bool> holds)
    {
        foreach (var id in ids)
        {
            if (!holds(await h.FeedAsync(id)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Waits for <paramref name="done"/>, running <paramref name="tick"/> every half second.</summary>
    private static async Task UntilAsync(Func<Task<bool>> done, Action? tick = null)
    {
        for (var i = 0; i < 3000; i++)
        {
            if (await done())
            {
                return;
            }

            if (i % 50 == 49)
            {
                tick?.Invoke();
            }

            await Task.Delay(10, Ct);
        }

        Assert.Fail("It did not happen.");
    }
}
