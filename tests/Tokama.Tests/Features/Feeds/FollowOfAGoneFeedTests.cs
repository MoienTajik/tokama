using System.Data.Common;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Features.Fetching;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>
/// A <c>gone</c> feed is never fetched, so every follow of one makes it due again, and the fetcher decides anew. Here its
/// address has moved for good to a feed that Tokama has already.
/// </summary>
public sealed class FollowOfAGoneFeedTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Runs <see cref="Before"/> once, when the next transaction starts.</summary>
    private sealed class BeforeTheTransaction : DbTransactionInterceptor
    {
        public Func<Task>? Before { get; set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Before is { } before)
            {
                Before = null;
                await before();
            }

            return result;
        }
    }

    /// <summary>Stops the first commit after <see cref="Arm"/> until <see cref="Release"/>.</summary>
    private sealed class HoldsTheCommit : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;

        public Task Reached => _reached.Task;

        public void Arm() => _armed = 1;

        public void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                _reached.SetResult();
                await _released.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }

    private static Task<LocalHttpServer> MovedServerAsync() => LocalHttpServer.StartAsync(app =>
    {
        app.MapGet("/old", () => Results.Redirect("/target", permanent: true));
        app.MapGet("/target", () => Results.Content(FeedXml.Rss(("a", "Alpha", FetchHarness.Start.AddHours(-1))), "application/rss+xml"));
    });

    private TokamaWebFactory Factory(FetchHarness fetcher, IInterceptor? before = null)
    {
        var factory = new TokamaWebFactory(db.ConnectionString, testServices: services =>
        {
            services.AddSingleton<TimeProvider>(fetcher.Clock!);
            services.AddSingleton(new SafeHttpTestOptions { AllowLoopbackForTests = true });
            if (before is not null)
            {
                services.ConfigureDbContext<TokamaDbContext>(options => options.AddInterceptors(before));
            }
        });
        factory.ClientOptions.AllowAutoRedirect = false;
        return factory;
    }

    private async Task<(long Old, long Target)> SeedAsync(FetchHarness fetcher, Uri oldUrl, FeedStatus old)
    {
        var target = await SeedFeedAsync(db, FetchHarness.Canonical(new Uri(oldUrl, "/target")), fetcher.Now.AddDays(1), "Target");
        return (await SeedFeedAsync(db, FetchHarness.Canonical(oldUrl), fetcher.Now, "Old", status: old), target);
    }

    private static async Task AssertDueAsync(long feedId, FetchHarness fetcher)
    {
        var feed = await fetcher.FeedAsync(feedId);
        Assert.Equal((FeedStatus.Active, fetcher.Now), (feed.Status, feed.NextFetchAt));
    }

    /// <summary>The next read: the follow goes to the new address and the old row is gone again.</summary>
    private async Task AssertTheFetcherMovesItAsync(FetchHarness fetcher, long old, long target)
    {
        await fetcher.RunOnceAsync();

        Assert.Equal([target], await SubscribedFeedIdsAsync(db));
        Assert.Equal(FeedStatus.Gone, (await fetcher.FeedAsync(old)).Status);
    }

    [Fact]
    public async Task A_feed_that_moves_between_the_look_up_and_the_follow_is_due_and_moves_again()
    {
        using var fetcher = await FetchHarness.CreateAsync(db);
        await using var server = await MovedServerAsync();
        var (old, target) = await SeedAsync(fetcher, server.Url("/old"), FeedStatus.Active);
        await SeedSubscriptionAsync(db, old, fetcher.Now);
        var before = new BeforeTheTransaction();
        await using var factory = Factory(fetcher, before);
        using var client = factory.CreateSignedInClient();
        var token = await TokenAsync(client, "/feeds");
        // The whole first move: the fetcher takes the follow to the target and marks the old row gone.
        before.Before = async () =>
        {
            await fetcher.RunOnceAsync();
            Assert.Equal([target], await SubscribedFeedIdsAsync(db));
        };

        using var form = new FormUrlEncodedContent(
            [new("url", server.Url("/old").AbsoluteUri), new("__RequestVerificationToken", token)]);
        await client.PostAsync("/feeds", form, Ct);

        Assert.Null(before.Before);
        Assert.Equal(new[] { old, target }.Order(), (await SubscribedFeedIdsAsync(db)).Order());
        await AssertDueAsync(old, fetcher);
        await AssertTheFetcherMovesItAsync(fetcher, old, target);
    }

    [Fact]
    public async Task A_follow_that_starts_while_the_move_is_not_committed_waits_and_makes_the_feed_due()
    {
        var move = new HoldsTheCommit();
        using var fetcher = await FetchHarness.CreateAsync(
            db, services: services => services.ConfigureDbContext<TokamaDbContext>(options => options.AddInterceptors(move)));
        await using var server = await MovedServerAsync();
        var (old, target) = await SeedAsync(fetcher, server.Url("/old"), FeedStatus.Active);
        await SeedSubscriptionAsync(db, old, fetcher.Now);
        await using var factory = Factory(fetcher);
        using var client = factory.CreateSignedInClient();
        var token = await TokenAsync(client, "/feeds");

        // The old row is marked gone and the follow is on the target, neither committed.
        move.Arm();
        var fetch = Task.Run(() => fetcher.RunOnceAsync(), Ct);
        await move.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        using var form = new FormUrlEncodedContent(
            [new("url", server.Url("/old").AbsoluteUri), new("__RequestVerificationToken", token)]);
        var follow = Task.Run(() => client.PostAsync("/feeds", form, Ct), Ct);
        await db.WaitForWritersAsync(1, follow);
        move.Release();
        await fetch;
        await follow;

        Assert.Equal(new[] { old, target }.Order(), (await SubscribedFeedIdsAsync(db)).Order());
        await AssertDueAsync(old, fetcher);
        await AssertTheFetcherMovesItAsync(fetcher, old, target);
    }

    [Fact]
    public async Task A_move_that_is_saved_while_a_follow_is_not_committed_waits_and_takes_the_follow()
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fetcher = await FetchHarness.CreateAsync(db);
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/old", () => Results.Redirect("/target", permanent: true));
            app.MapGet("/target", async () =>
            {
                reached.TrySetResult();
                await answer.Task.WaitAsync(TimeSpan.FromSeconds(20));
                return Results.Content(FeedXml.Rss(("a", "Alpha", FetchHarness.Start.AddHours(-1))), "application/rss+xml");
            });
        });
        var (old, target) = await SeedAsync(fetcher, server.Url("/old"), FeedStatus.Active);
        await SeedSubscriptionAsync(db, old, fetcher.Now);
        var follows = new HoldsTheCommit();
        await using var factory = Factory(fetcher, follows);
        using var client = factory.CreateSignedInClient();
        var token = await TokenAsync(client, "/feeds");

        // The fetch has the feed and waits for its answer; then the follow is written and not committed.
        var fetch = Task.Run(() => fetcher.RunOnceAsync(), Ct);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        follows.Arm();
        using var form = new FormUrlEncodedContent(
            [new("url", server.Url("/old").AbsoluteUri), new("__RequestVerificationToken", token)]);
        var follow = Task.Run(() => client.PostAsync("/feeds", form, Ct), Ct);
        await follows.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        answer.SetResult();
        await db.WaitForWritersAsync(1, fetch);
        follows.Release();
        await follow;
        await fetch;

        Assert.Equal([target], await SubscribedFeedIdsAsync(db));
        Assert.Equal(FeedStatus.Gone, (await fetcher.FeedAsync(old)).Status);
    }

    [Fact]
    public async Task An_imported_address_of_a_gone_feed_is_due_again()
    {
        // A file may not hold an IP address, so the fetcher takes this name to the test server.
        using var fetcher = await FetchHarness.CreateAsync(db, names: true);
        await using var server = await MovedServerAsync();
        fetcher.NamesPort = server.Port;
        var oldUrl = new Uri("http://moved.example/old");
        var (old, target) = await SeedAsync(fetcher, oldUrl, FeedStatus.Gone);
        await using var factory = Factory(fetcher);
        using var client = factory.CreateSignedInClient();

        await PostOpmlAsync(client, Opml([oldUrl.AbsoluteUri]));

        Assert.Equal([old], await SubscribedFeedIdsAsync(db));
        await AssertDueAsync(old, fetcher);
        await AssertTheFetcherMovesItAsync(fetcher, old, target);
    }

    // What a starter tag calls.
    [Fact]
    public async Task A_gone_feed_followed_through_the_catalog_is_due_again()
    {
        using var fetcher = await FetchHarness.CreateAsync(db);
        await using var server = await MovedServerAsync();
        var (old, target) = await SeedAsync(fetcher, server.Url("/old"), FeedStatus.Gone);
        await using var factory = Factory(fetcher);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TokamaDbContext>();
            await using var transaction = await context.Database.BeginTransactionAsync(Ct);
            Assert.True(await scope.ServiceProvider.GetRequiredService<IFeedCatalog>().FollowAsync([server.Url("/old")], Ct));
            await transaction.CommitAsync(Ct);
        }

        Assert.Equal([old], await SubscribedFeedIdsAsync(db));
        await AssertDueAsync(old, fetcher);
        await AssertTheFetcherMovesItAsync(fetcher, old, target);
    }

    [Fact]
    public async Task Undo_puts_back_the_follow_of_a_gone_feed_and_it_is_due()
    {
        using var fetcher = await FetchHarness.CreateAsync(db);
        await using var server = await MovedServerAsync();
        var (old, _) = await SeedAsync(fetcher, server.Url("/old"), FeedStatus.Gone);
        await SeedSubscriptionAsync(db, old, fetcher.Now);
        await using var factory = Factory(fetcher);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", old.ToString(CultureInfo.InvariantCulture)));
        var token = WebUtility.UrlDecode(removal.Headers.Location!.OriginalString["/feeds?removed=".Length..]);

        await PostFormAsync(client, "/feeds?handler=undo", ("token", token));

        Assert.Equal([old], await SubscribedFeedIdsAsync(db));
        await AssertDueAsync(old, fetcher);
    }

    [Fact]
    public async Task A_followed_gone_feed_that_is_added_again_and_answers_is_due()
    {
        using var fetcher = await FetchHarness.CreateAsync(db);
        await using var server = await MovedServerAsync();
        var feedId = await SeedFeedAsync(
            db, FetchHarness.Canonical(server.Url("/target")), fetcher.Now.AddDays(1), "Back", status: FeedStatus.Gone);
        await SeedSubscriptionAsync(db, feedId, fetcher.Now);
        await using var factory = Factory(fetcher);
        using var client = factory.CreateSignedInClient();

        var response = await PostFormAsync(client, "/feeds", ("url", server.Url("/target").AbsoluteUri));

        Assert.Equal($"/feeds?already={feedId}", response.Headers.Location?.OriginalString);
        await AssertDueAsync(feedId, fetcher);
    }
}
