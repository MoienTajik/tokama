using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Fetching;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;
using Tokama.Tests.Shared.SafeHttp;

namespace Tokama.Tests.Features.Fetching;

/// <summary>
/// The app with the fetching workers only. Most tests never start it and call <see cref="RunOnceAsync"/>.
/// Loopback addresses are allowed. All feeds on 127.0.0.1 are one host: a test with several due feeds gives each its own
/// name (<c>names</c>). Two clock traps: under a <see cref="FakeTimeProvider"/> SafeHttp's timeout never fires, so
/// the tests of time-outs and size caps use the system clock; and the per-host gap is 0 unless a test sets it, because
/// most test feeds are on 127.0.0.1.
/// </summary>
internal sealed class FetchHarness : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly TestDb _db;
    private StrongBox<int> _namesPort = new();

    private FetchHarness(TestDb db, IHost host, FakeTimeProvider? clock, CapturingLoggerProvider logs)
    {
        _db = db;
        Host = host;
        Clock = clock;
        Logs = logs;
    }

    public IHost Host { get; }

    /// <summary>Null when the test runs on the system clock.</summary>
    public FakeTimeProvider? Clock { get; }

    public CapturingLoggerProvider Logs { get; }

    public TimeProvider Time => Clock ?? TimeProvider.System;

    public DateTimeOffset Now => Time.GetUtcNow();

    /// <summary>With <c>names</c>: the test server's port, where every name on port 80 goes.</summary>
    public int NamesPort { set => _namesPort.Value = value; }

    public FetchRunner Runner => Host.Services.GetRequiredService<FetchRunner>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<FetchHarness> CreateAsync(
        TestDb db, bool systemClock = false, Dictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null,
        FakeTimeProvider? sharedClock = null, bool names = false)
    {
        // The tests of one class share a database. A feed another test left due would take a claim slot.
        await using (var context = db.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM subscriptions; DELETE FROM feeds", Ct);
        }

        var clock = systemClock ? null : sharedClock ?? new FakeTimeProvider(Start);
        var logs = new CapturingLoggerProvider();
        var all = new Dictionary<string, string?> { ["Fetching:MinHostGap"] = "00:00:00" };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }

        var namesPort = new StrongBox<int>();
        var host = TestHosts.BuildFetcher(db.ConnectionString, all, s =>
        {
            s.AddSingleton(new SafeHttpTestOptions { AllowLoopbackForTests = true });
            if (clock is not null)
            {
                s.AddSingleton<TimeProvider>(clock);
            }

            s.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
            if (names)
            {
                s.AddHttpClient(SafeHttpClient.ClientName).ConfigurePrimaryHttpMessageHandler(() => SafeConnector.CreateHandler(
                    new SafeConnector(
                        new FakeDnsResolver(FakeDnsResolver.Ips("127.0.0.1")), allowLoopback: true,
                        connect: (socket, address, ct) => socket.ConnectAsync(
                            address.Port == 80 ? new IPEndPoint(IPAddress.Loopback, namesPort.Value) : address, ct))));
            }

            services?.Invoke(s);
        });
        return new FetchHarness(db, host, clock, logs) { _namesPort = namesPort };
    }

    public void Dispose() => Host.Dispose();

    /// <summary>One claim and the end of its fetches.</summary>
    /// <returns>true when anything was claimed.</returns>
    public async Task<bool> RunOnceAsync()
    {
        var claimed = await Runner.StartDueAsync(Ct);
        await Runner.DrainAsync();
        return claimed > 0;
    }

    /// <summary>Runs until a claim comes back empty.</summary>
    public async Task RunUntilIdleAsync()
    {
        for (var i = 0; i < 50 && await RunOnceAsync(); i++)
        {
        }
    }

    /// <summary>Seeds a feed (as the superuser) followed, so that it is fetched.</summary>
    public async Task<long> AddFeedAsync(
        string url, bool subscribed = true, FeedStatus status = FeedStatus.Active, TimeSpan? due = null, Action<Feed>? configure = null)
    {
        await using var context = _db.NewContext();
        var now = Now;
        var feed = new Feed
        {
            Url = url,
            Status = status,
            NextFetchAt = now + (due ?? TimeSpan.FromMinutes(-1)),
            FetchInterval = TimeSpan.FromHours(1),
            CreatedAt = now,
        };
        configure?.Invoke(feed);
        context.Feeds.Add(feed);
        await context.SaveChangesAsync(Ct);
        if (subscribed)
        {
            context.Subscriptions.Add(new Subscription { FeedId = feed.Id, CreatedAt = now });
            await context.SaveChangesAsync(Ct);
        }

        return feed.Id;
    }

    public async Task SubscribeAsync(long feedId)
    {
        await using var context = _db.NewContext();
        context.Subscriptions.Add(new Subscription { FeedId = feedId, CreatedAt = Now });
        await context.SaveChangesAsync(Ct);
    }

    public async Task<Feed> FeedAsync(long id)
    {
        await using var context = _db.NewContext();
        return await context.Feeds.AsNoTracking().SingleAsync(f => f.Id == id, Ct);
    }

    public async Task<List<Item>> ItemsAsync(long feedId)
    {
        await using var context = _db.NewContext();
        return await context.Items.AsNoTracking().Where(i => i.FeedId == feedId).OrderBy(i => i.Guid).ToListAsync(Ct);
    }

    public async Task<List<long>> FollowedAsync()
    {
        await using var context = _db.NewContext();
        return await context.Subscriptions.AsNoTracking().Select(s => s.FeedId).Order().ToListAsync(Ct);
    }

    /// <summary>Runs SQL as the superuser, for setting a row to a state a test needs.</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var context = _db.NewContext();
        await context.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    /// <summary>As <see cref="ExecuteAsync"/>, with every value as a parameter: a time is never written as text.</summary>
    public async Task SqlAsync(FormattableString sql)
    {
        await using var context = _db.NewContext();
        await context.Database.ExecuteSqlAsync(sql, Ct);
    }

    /// <summary>Makes every feed due.</summary>
    public async Task MakeDueAsync()
    {
        await using var context = _db.NewContext();
        var longAgo = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await context.Feeds.ExecuteUpdateAsync(set => set.SetProperty(f => f.NextFetchAt, longAgo), Ct);
    }

    /// <summary>The canonical form of a test server's address, as <c>feeds.url</c> holds it.</summary>
    public static string Canonical(Uri url) => CanonicalUrl.ForFeed(url);

    /// <summary>Moves the fake clock to the feed's <c>next_fetch_at</c>.</summary>
    public async Task AdvanceToNextFetchAsync(long feedId)
    {
        var next = (await FeedAsync(feedId)).NextFetchAt;
        if (next > Clock!.GetUtcNow())
        {
            Clock.SetUtcNow(next);
        }
    }
}
