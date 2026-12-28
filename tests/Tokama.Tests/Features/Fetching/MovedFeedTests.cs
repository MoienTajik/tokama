using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching;

/// <summary>
/// A feed that moved for good to the address of a feed Tokama has already: the follow goes there, once, or nothing
/// changes.
/// </summary>
public sealed class MovedFeedTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _t = FetchHarness.Start;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, -5)]
    [InlineData(true, -3)]
    public async Task The_follow_moves_once_keeps_its_date_and_other_feeds_keep_theirs(bool followsTheTargetToo, int date)
    {
        using var h = await FetchHarness.CreateAsync(db);
        await using var server = await Server(new() { ["/old"] = "/target" });
        var old = await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/old")), subscribed: false);
        var target = await AddWaitingAsync(h, server, "/target");
        var other = await AddWaitingAsync(h, server, "/other");
        await FollowAsync((old, -5), (other, -2));
        if (followsTheTargetToo)
        {
            await FollowAsync((target, -3));
        }

        await h.RunOnceAsync();

        Assert.Equal([(target, date), (other, -2)], await FollowsAsync());
    }

    [Fact]
    public async Task A_feed_that_moves_again_keeps_the_follow()
    {
        using var h = await FetchHarness.CreateAsync(db);
        var moves = new Dictionary<string, string> { ["/a"] = "/b" };
        await using var server = await Server(moves);
        var first = await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/a")), subscribed: false);
        var second = await AddWaitingAsync(h, server, "/b");
        var third = await AddWaitingAsync(h, server, "/c");
        await FollowAsync((first, -5));

        await h.RunOnceAsync();
        Assert.Equal([(second, -5)], await FollowsAsync());

        moves["/b"] = "/c";
        h.Clock!.Advance(TimeSpan.FromDays(2));
        await h.RunUntilIdleAsync();

        Assert.Equal([(third, -5)], await FollowsAsync());
        Assert.Equal(FeedStatus.Gone, (await h.FeedAsync(second)).Status);
    }

    [Fact]
    public async Task Two_feeds_that_move_to_one_address_at_once_leave_one_follow()
    {
        // Both saves are inside their transaction before either one copies a follower.
        var both = new BothBeforeTheCopy();
        using var h = await FetchHarness.CreateAsync(
            db, names: true, services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(both)));
        await using var server = await Server(new()
        {
            ["/one"] = "http://three.example/target",
            ["/two"] = "http://three.example/target",
        });
        h.NamesPort = server.Port;
        var one = await h.AddFeedAsync("http://one.example/one", subscribed: false);
        var two = await h.AddFeedAsync("http://two.example/two", subscribed: false);
        var target = await h.AddFeedAsync("http://three.example/target", due: TimeSpan.FromDays(1), subscribed: false);
        await FollowAsync((one, -5), (two, -5));

        await h.RunUntilIdleAsync();

        Assert.Equal(2, both.Copies);
        Assert.Equal([(target, -5)], await FollowsAsync());
        Assert.Equal(FeedStatus.Gone, (await h.FeedAsync(one)).Status);
        Assert.Equal(FeedStatus.Gone, (await h.FeedAsync(two)).Status);
    }

    [Fact]
    public async Task A_move_that_fails_halfway_changes_nothing_and_the_next_fetch_completes_it()
    {
        var failure = new FailsTheFirstDelete();
        using var h = await FetchHarness.CreateAsync(db, services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(failure)));
        await using var server = await Server(new() { ["/old"] = "/target" });
        var old = await h.AddFeedAsync(FetchHarness.Canonical(server.Url("/old")), subscribed: false);
        var target = await AddWaitingAsync(h, server, "/target");
        await FollowAsync((old, -5));

        await h.RunOnceAsync();

        Assert.True(failure.Failed);
        Assert.Equal([(old, -5)], await FollowsAsync());
        Assert.Equal(FeedStatus.Active, (await h.FeedAsync(old)).Status);

        h.Clock!.Advance(TimeSpan.FromMinutes(10)); // past the lease
        await h.RunOnceAsync();

        Assert.Equal([(target, -5)], await FollowsAsync());
        Assert.Equal(FeedStatus.Gone, (await h.FeedAsync(old)).Status);
    }

    /// <summary>A path in <paramref name="moves"/> answers 301; any other path is a feed.</summary>
    private static Task<LocalHttpServer> Server(Dictionary<string, string> moves) =>
        LocalHttpServer.StartAsync(app => app.MapGet("/{name}", ctx =>
        {
            if (moves.TryGetValue(ctx.Request.Path.Value!, out var to))
            {
                ctx.Response.StatusCode = 301;
                ctx.Response.Headers.Location = to;
                return Task.CompletedTask;
            }

            return ctx.Response.WriteAsync(FeedXml.Rss(("a", "Alpha", _t.AddHours(-1))), Ct);
        }));

    /// <summary>A feed that is not due.</summary>
    private static Task<long> AddWaitingAsync(FetchHarness h, LocalHttpServer server, string path) =>
        h.AddFeedAsync(FetchHarness.Canonical(server.Url(path)), due: TimeSpan.FromDays(1), subscribed: false);

    private async Task FollowAsync(params (long Feed, int Days)[] follows)
    {
        await using var context = db.NewContext();
        context.Subscriptions.AddRange(follows.Select(f => new Subscription { FeedId = f.Feed, CreatedAt = _t.AddDays(f.Days) }));
        await context.SaveChangesAsync(Ct);
    }

    private async Task<List<(long, int)>> FollowsAsync()
    {
        await using var context = db.NewContext();
        var rows = await context.Subscriptions.OrderBy(s => s.FeedId).ToListAsync(Ct);
        return [.. rows.Select(s => (s.FeedId, (s.CreatedAt - _t).Days))];
    }

    private sealed class BothBeforeTheCopy : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _copies;

        public int Copies => _copies;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("INSERT INTO subscriptions", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _copies) == 2)
                {
                    _both.SetResult();
                }

                await _both.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }

    private sealed class FailsTheFirstDelete : DbCommandInterceptor
    {
        public bool Failed { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Failed && command.CommandText.Contains("DELETE FROM subscriptions", StringComparison.Ordinal))
            {
                Failed = true;
                throw new TimeoutException("the database went away");
            }

            return ValueTask.FromResult(result);
        }
    }
}
