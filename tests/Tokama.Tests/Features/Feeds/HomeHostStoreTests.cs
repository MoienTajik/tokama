using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Feeds;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Feeds;

/// <summary>What the slice writes when the owner allows a feed on their own network, and takes it back.</summary>
public sealed class HomeHostStoreTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly HomeHost _nas = new("nas.example", 8080);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, FeedStatus.Active)]
    [InlineData(false, FeedStatus.Gone)]
    [InlineData(true, FeedStatus.Active)]
    [InlineData(true, FeedStatus.Failing)]
    [InlineData(true, FeedStatus.Gone)]
    public async Task Allowing_links_the_feed_and_makes_it_due_at_once(bool followed, FeedStatus status)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var feed = await SeedAsync("http://nas.example:8080/feed", status, followed: followed);
        await using (var context = db.NewContext())
        {
            await context.Feeds.ExecuteUpdateAsync(
                change => change.SetProperty(f => f.LockedUntil, _now.AddMinutes(5)).SetProperty(f => f.NextFetchAt, _now.AddDays(1))
                    .SetProperty(f => f.FetchInterval, TimeSpan.FromHours(24)),
                Ct);
        }

        var result = await StoreAsync(factory, store => store.SubscribeAsync(feed, _nas, Ct));

        Assert.Equal(followed ? SubscribeResult.AlreadyFollowing : SubscribeResult.Added, result);
        var row = await FeedAsync(feed);
        var host = Assert.Single(await HostsAsync(factory));
        Assert.Equal("nas.example:8080", host.Address);
        Assert.Equal(host.Id, row.AllowedHomeHostId);
        Assert.Equal((FeedStatus.Active, 0, null), (row.Status, row.ConsecutiveErrors, row.LastErrorKind));
        Assert.Equal((_now, TimeSpan.FromHours(1), null), (row.NextFetchAt, row.FetchInterval, row.LockedUntil));
        await using var after = db.NewContext();
        Assert.Equal(1, await after.Subscriptions.CountAsync(Ct));
    }

    [Theory]
    [InlineData("http://public.example/feed")]
    [InlineData("http://nas.example:9999/feed")]
    public async Task A_permission_for_another_address_than_the_feeds_is_refused(string url)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var feed = await SeedAsync(url, followed: false);
        await using var context = db.NewContext();
        var hosts = await context.AllowedHomeHosts.CountAsync(Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => StoreAsync(factory, store => store.SubscribeAsync(feed, _nas, Ct)));

        Assert.Equal(hosts, await context.AllowedHomeHosts.CountAsync(Ct));
        Assert.False(await context.Subscriptions.AnyAsync(s => s.FeedId == feed, Ct));
        Assert.Null((await FeedAsync(feed)).AllowedHomeHostId);
    }

    [Fact]
    public async Task At_the_cap_nothing_is_stored_and_a_followed_feed_can_still_be_allowed()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Feeds:Max"] = "1" });
        var followed = await SeedAsync("http://nas.example:8080/one");
        var other = await SeedAsync("http://nas.example:8080/two", followed: false);

        Assert.Equal(SubscribeResult.AtCap, await StoreAsync(factory, store => store.SubscribeAsync(other, _nas, Ct)));

        Assert.Empty(await HostsAsync(factory));
        Assert.Null((await FeedAsync(other)).AllowedHomeHostId);
        Assert.Equal(SubscribeResult.AlreadyFollowing, await StoreAsync(factory, store => store.SubscribeAsync(followed, _nas, Ct)));
        Assert.Single(await HostsAsync(factory));
    }

    [Fact]
    public async Task Nothing_but_allowing_sets_or_changes_the_link()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var one = await SeedAsync("http://nas.example:8080/one", followed: false);
        var two = await SeedAsync("http://nas.example:8080/two", followed: false);
        await StoreAsync(factory, store => store.SubscribeAsync(one, _nas, Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(two, _nas, Ct));
        var host = Assert.Single(await HostsAsync(factory));

        // Unfollowed and followed again, as Undo does, and as a tag does.
        await StoreAsync(factory, store => store.RemoveAsync(one, Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(one, Ct));
        await StoreAsync(factory, store => store.ImportAsync(["http://nas.example:8080/one", "http://nas.example:8080/three"], Ct));

        Assert.Equal(host.Id, (await FeedAsync(one)).AllowedHomeHostId);
        Assert.Equal(host.Id, (await FeedAsync(two)).AllowedHomeHostId);
        await using var context = db.NewContext();
        Assert.Null((await context.Feeds.SingleAsync(f => f.Url == "http://nas.example:8080/three", Ct)).AllowedHomeHostId);
    }

    [Fact]
    public async Task Taking_it_back_says_at_once_that_its_feeds_cannot_be_read_and_allowing_again_brings_them_back()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var feed = await SeedAsync("http://nas.example:8080/feed", title: "At home");
        var gone = await SeedAsync("http://nas.example:8080/gone", FeedStatus.Gone);
        var elsewhere = await SeedAsync("http://b.example:80/feed");
        var second = await SeedAsync("http://a.example:9000/feed");
        var third = await SeedAsync("http://a.example/feed");
        await StoreAsync(factory, store => store.SubscribeAsync(feed, _nas, Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(gone, _nas, Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(elsewhere, new HomeHost("b.example", 80), Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(second, new HomeHost("a.example", 9000), Ct));
        await StoreAsync(factory, store => store.SubscribeAsync(third, new HomeHost("a.example", 80), Ct));
        await using (var context = db.NewContext())
        {
            await context.Feeds.Where(f => f.Id == gone).ExecuteUpdateAsync(change => change.SetProperty(f => f.Status, FeedStatus.Gone), Ct);
            await context.Feeds.Where(f => f.Id == feed)
                .ExecuteUpdateAsync(change => change.SetProperty(f => f.LockedUntil, _now.AddMinutes(5)), Ct);
        }

        var hosts = await HostsAsync(factory);
        Assert.Equal(["a.example:80", "a.example:9000", "b.example:80", "nas.example:8080"], hosts.Select(h => h.Address));
        var nas = hosts[^1].Id;

        using var client = factory.CreateSignedInClient();
        Assert.DoesNotContain("Can’t read", await PageAsync(client), StringComparison.Ordinal);

        Assert.True(await StoreAsync(factory, store => store.DisallowAsync(nas, Ct)));
        Assert.False(await StoreAsync(factory, store => store.DisallowAsync(nas, Ct)));

        var row = await FeedAsync(feed);
        Assert.Equal((FeedStatus.Failing, "blocked", 10, null), (row.Status, row.LastErrorKind, row.ConsecutiveErrors, row.LockedUntil));
        Assert.Null(row.AllowedHomeHostId);
        Assert.Equal(FeedStatus.Gone, (await FeedAsync(gone)).Status);
        Assert.Null((await FeedAsync(gone)).AllowedHomeHostId);
        Assert.Equal(FeedStatus.Active, (await FeedAsync(elsewhere)).Status);
        Assert.NotNull((await FeedAsync(elsewhere)).AllowedHomeHostId);
        Assert.Contains("Can’t read", await PageAsync(client), StringComparison.Ordinal);

        await StoreAsync(factory, store => store.SubscribeAsync(feed, _nas, Ct));

        row = await FeedAsync(feed);
        Assert.Equal((FeedStatus.Active, null, 0), (row.Status, row.LastErrorKind, row.ConsecutiveErrors));
        Assert.NotNull(row.AllowedHomeHostId);
    }

    private static async Task<string> PageAsync(HttpClient client) =>
        System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/feeds", Ct));

    // Held between reading the host and linking the feed to it: a removal has to wait, or the link would be to a host
    // that is gone.
    [Fact]
    public async Task A_removal_waits_for_a_feed_that_is_being_allowed()
    {
        var held = new HeldStatement(sql => sql.StartsWith("UPDATE feeds", StringComparison.Ordinal)
            && sql.Contains("allowed_home_host_id = ", StringComparison.Ordinal));
        await using var factory = Holding(held);
        var (first, second, host) = await TwoAtOneHostAsync(factory);
        held.Armed = true;

        var allow = StoreAsync(factory, store => store.SubscribeAsync(second, _nas, Ct));
        await held.ReachedAsync();
        // Off this thread: SQLite waits for the write lock without yielding.
        var remove = Task.Run(() => StoreAsync(factory, store => store.DisallowAsync(host, Ct)), Ct);
        await db.WaitForWritersAsync(1, remove);
        held.Release();

        Assert.Equal(SubscribeResult.Added, await allow);
        Assert.True(await remove);
        foreach (var feed in new[] { first, second })
        {
            var row = await FeedAsync(feed);
            Assert.Equal((FeedStatus.Failing, "blocked", null), (row.Status, row.LastErrorKind, row.AllowedHomeHostId));
        }
    }

    // Held between marking the feeds and deleting the host: a feed that is allowed now has to wait, or it would be linked
    // to the host after the marking and left without it, with nothing to say so.
    [Fact]
    public async Task A_feed_is_allowed_only_after_a_removal_that_is_under_way()
    {
        var held = new HeldStatement(sql => sql.StartsWith("DELETE FROM allowed_home_hosts", StringComparison.Ordinal));
        await using var factory = Holding(held);
        var (first, second, host) = await TwoAtOneHostAsync(factory);
        held.Armed = true;

        var remove = StoreAsync(factory, store => store.DisallowAsync(host, Ct));
        await held.ReachedAsync();
        var allow = Task.Run(() => StoreAsync(factory, store => store.SubscribeAsync(second, _nas, Ct)), Ct);
        await db.WaitForWritersAsync(1, allow);
        held.Release();

        Assert.True(await remove);
        Assert.Equal(SubscribeResult.Added, await allow);
        var allowed = Assert.Single(await HostsAsync(factory));
        Assert.Equal(allowed.Id, (await FeedAsync(second)).AllowedHomeHostId);
        Assert.Equal(FeedStatus.Failing, (await FeedAsync(first)).Status);
    }

    private TokamaWebFactory Holding(HeldStatement held)
    {
        var factory = new TokamaWebFactory(
            db.ConnectionString, testServices: services => services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(held)));
        _ = factory.Services; // started before a statement is held
        return factory;
    }

    /// <summary>A feed that is allowed, a second one at the same host that is not yet, and the host's row.</summary>
    private async Task<(long First, long Second, long Host)> TwoAtOneHostAsync(TokamaWebFactory factory)
    {
        await using (var context = db.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM subscriptions; DELETE FROM feeds; DELETE FROM allowed_home_hosts", Ct);
        }

        var first = await SeedAsync("http://nas.example:8080/first", followed: false);
        var second = await SeedAsync("http://nas.example:8080/second", followed: false);
        await StoreAsync(factory, store => store.SubscribeAsync(first, _nas, Ct));
        return (first, second, Assert.Single(await HostsAsync(factory)).Id);
    }

    private static async Task<T> StoreAsync<T>(TokamaWebFactory factory, Func<FeedStore, Task<T>> act)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<FeedStore>());
    }

    private static Task<IReadOnlyList<HomeHostRow>> HostsAsync(TokamaWebFactory factory) =>
        StoreAsync(factory, store => store.HomeHostsAsync(Ct));

    private async Task<long> SeedAsync(string url, FeedStatus status = FeedStatus.Active, bool followed = true, string? title = null)
    {
        var id = await FeedsHarness.SeedFeedAsync(
            db, url, _now, title, status: status, lastErrorKind: status == FeedStatus.Active ? null : "network",
            consecutiveErrors: status == FeedStatus.Active ? 0 : 12);
        if (followed)
        {
            await using var context = db.NewContext();
            context.Subscriptions.Add(new Subscription { FeedId = id, CreatedAt = _now });
            await context.SaveChangesAsync(Ct);
        }

        return id;
    }

    private async Task<Feed> FeedAsync(long id)
    {
        await using var context = db.NewContext();
        return await context.Feeds.AsNoTracking().SingleAsync(f => f.Id == id, Ct);
    }
}
