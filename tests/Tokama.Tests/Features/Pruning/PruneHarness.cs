using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Pruning;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Features.Pruning;

/// <summary>
/// The digest host on a fake clock, never started: tests call the runner themselves. Seeding and reading go through a
/// context of their own.
/// </summary>
internal sealed class PruneHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly IHost _host;

    private PruneHarness(TestDb db, IHost host, FakeTimeProvider clock, CapturingLoggerProvider logs)
    {
        Db = db;
        _host = host;
        Clock = clock;
        Logs = logs;
    }

    public TestDb Db { get; }

    public FakeTimeProvider Clock { get; }

    public CapturingLoggerProvider Logs { get; }

    public PruneRunner Runner => _host.Services.GetRequiredService<PruneRunner>();

    public DateTimeOffset Now => Clock.GetUtcNow();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<PruneHarness> CreateAsync(
        TestDb db, FakeTimeProvider? clock = null, IInterceptor? interceptor = null, Func<string, long>? freeSpace = null)
    {
        clock ??= new FakeTimeProvider(Start);
        var logs = new CapturingLoggerProvider();
        var host = TestHosts.BuildDigest(db.ConnectionString, configure: builder =>
        {
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddLogging(b => b.AddProvider(logs));
            if (freeSpace is not null)
            {
                builder.Services.AddSingleton(new DatabaseCopies(TestDataFolder.For(db.ConnectionString), freeSpace));
            }

            if (interceptor is not null)
            {
                builder.Services.ConfigureDbContext<TokamaDbContext>(options => options.AddInterceptors(interceptor));
            }
        });
        var harness = new PruneHarness(db, host, clock, logs);
        return harness;
    }

    public ValueTask DisposeAsync()
    {
        _host.Dispose();
        return ValueTask.CompletedTask;
    }

    public Task<PruneResult> PruneAsync() => Runner.RunOnceAsync(Ct);

    /// <param name="followed">Whether the feed is followed.</param>
    /// <param name="orphaned">How long ago <c>orphaned_at</c> was set; null leaves it empty.</param>
    public async Task<long> AddFeedAsync(bool followed = true, TimeSpan? orphaned = null)
    {
        var feed = new Feed
        {
            Url = $"https://example.com/{Guid.NewGuid():N}",
            NextFetchAt = Now,
            FetchInterval = TimeSpan.FromHours(1),
            OrphanedAt = orphaned is { } ago ? Now - ago : null,
            CreatedAt = Now,
        };
        await AddAsync(feed);
        if (followed)
        {
            await SubscribeAsync(feed.Id);
        }

        return feed.Id;
    }

    public Task SubscribeAsync(long feedId) =>
        AddAsync(new Subscription { FeedId = feedId, CreatedAt = Now });

    /// <summary>Items first seen <paramref name="age"/> ago, all at the same instant. Returns their ids, ascending.</summary>
    public async Task<long[]> AddItemsAsync(long feedId, int count, TimeSpan age)
    {
        var at = Now - age;
        var items = Enumerable.Range(0, count)
            .Select(_ => new Item
            {
                FeedId = feedId,
                Guid = Guid.NewGuid().ToString(),
                Title = "t",
                Text = "x",
                PublishedAt = at,
                FirstSeenAt = at,
                ContentHash = [1],
            })
            .ToList();
        await using var context = Db.NewContext();
        context.AddRange(items);
        await context.SaveChangesAsync(Ct);
        return [.. items.Select(i => i.Id).Order()];
    }

    public async Task AddAsync(params object[] rows)
    {
        await using var context = Db.NewContext();
        context.AddRange(rows);
        await context.SaveChangesAsync(Ct);
    }

    public async Task<T> ReadAsync<T>(Func<TokamaDbContext, Task<T>> read)
    {
        await using var context = Db.NewContext();
        return await read(context);
    }

    public Task<int> CountAsync<T>(Expression<Func<T, bool>>? where = null)
        where T : class =>
        ReadAsync(c => c.Set<T>().CountAsync(where ?? (_ => true), Ct));
}
