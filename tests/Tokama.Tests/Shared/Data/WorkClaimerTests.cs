using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

public sealed class WorkClaimerTests : IClassFixture<TestDb>, IAsyncLifetime
{
    private static readonly TimeSpan _lease = TimeSpan.FromMinutes(5);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly TestContexts _contexts;
    private readonly WorkClaimer _claimer;
    private readonly string _table = $"claim_{Guid.NewGuid():N}";

    public WorkClaimerTests(TestDb db)
    {
        _contexts = new TestContexts(db.ConnectionString);
        _claimer = new WorkClaimer(_contexts, _clock);
    }

    private ClaimSpec Spec(string? filter = null) => new(_table, "id", "due_at", "lease_until", filter);

    public async ValueTask InitializeAsync() =>
        await ExecuteAsync($"CREATE TABLE {_table} (id bigint PRIMARY KEY, due_at timestamptz NOT NULL, lease_until timestamptz, kind text NOT NULL DEFAULT 'a')");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Parallel_claimers_never_get_the_same_row()
    {
        var rows = string.Join(", ", Enumerable.Range(1, 200).Select(id => $"({id}, {{0}})"));
        await ExecuteAsync($"INSERT INTO {_table} (id, due_at) VALUES {rows}", _clock.GetUtcNow().AddMinutes(-1));

        var claimed = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            var ids = new List<long>();
            while (await _claimer.ClaimAsync(Spec(), 7, _lease, CancellationToken.None) is { Count: > 0 } batch)
            {
                ids.AddRange(batch.Select(c => c.Id));
            }

            return ids;
        })));

        var all = claimed.SelectMany(ids => ids).ToList();
        Assert.Equal(200, all.Count);
        Assert.Equal(200, all.Distinct().Count());
    }

    [Fact]
    public async Task Rows_that_are_not_due_or_are_leased_are_skipped_and_an_expired_lease_is_claimed_again()
    {
        var now = _clock.GetUtcNow();
        await ExecuteAsync($"INSERT INTO {_table} (id, due_at, lease_until) VALUES (1, {{0}}, NULL), (2, {{1}}, {{2}}), (3, {{1}}, {{3}}), (4, {{1}}, NULL)",
            now.AddMinutes(1), now.AddMinutes(-10), now.AddMinutes(1), now.AddSeconds(-1));

        var first = await _claimer.ClaimAsync(Spec(), 10, _lease, TestContext.Current.CancellationToken);

        Assert.Equal([3L, 4L], first.Select(c => c.Id).Order());
        Assert.All(first, c => Assert.Equal(now + _lease, c.LeaseUntil));

        // The leases from the first call are live, so nothing is left until they expire.
        Assert.Empty(await _claimer.ClaimAsync(Spec(), 10, _lease, TestContext.Current.CancellationToken));

        _clock.Advance(_lease + TimeSpan.FromSeconds(1));
        var again = await _claimer.ClaimAsync(Spec(), 10, _lease, TestContext.Current.CancellationToken);

        // All four leases have expired and row 1 is due now.
        Assert.Equal([1L, 2L, 3L, 4L], again.Select(c => c.Id).Order());
    }

    /// <summary>A result is saved <c>WHERE lease = @leaseUntil</c>: a lease that differs from the stored one drops it.</summary>
    [Fact]
    public async Task The_lease_is_the_stored_one_also_when_the_clock_is_finer_than_the_database()
    {
        _clock.Advance(TimeSpan.FromTicks(7));
        await ExecuteAsync($"INSERT INTO {_table} (id, due_at) VALUES (1, {{0}})", _clock.GetUtcNow().AddMinutes(-1));

        var claim = Assert.Single(await _claimer.ClaimAsync(Spec(), 1, _lease, TestContext.Current.CancellationToken));

        Assert.Equal(0, claim.LeaseUntil.Ticks % TimeSpan.TicksPerMicrosecond);
        await using var db = _contexts.CreateDbContext();
        var sql = $"SELECT id AS \"Value\" FROM {_table} WHERE lease_until = {{0}}";
        var saved = await db.Database.SqlQueryRaw<long>(sql, claim.LeaseUntil).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([1L], saved);
    }

    [Fact]
    public async Task Filter_is_applied_and_the_limit_is_respected()
    {
        var now = _clock.GetUtcNow().AddMinutes(-1);
        await ExecuteAsync($"INSERT INTO {_table} (id, due_at, kind) VALUES (1, {{0}}, 'a'), (2, {{0}}, 'b'), (3, {{0}}, 'b'), (4, {{0}}, 'b')", now);

        var claims = await _claimer.ClaimAsync(Spec("kind = 'b'"), 2, _lease, TestContext.Current.CancellationToken);

        Assert.Equal(2, claims.Count);
        Assert.DoesNotContain(claims, c => c.Id == 1);
    }

    [Theory]
    [InlineData("Users")]
    [InlineData("users; DROP TABLE users")]
    [InlineData("1users")]
    [InlineData("a.b")]
    [InlineData("")]
    public void Invalid_identifier_is_rejected(string identifier)
    {
        Assert.Throws<ArgumentException>(() => new ClaimSpec(identifier, "id", "due_at", "lease_until"));
        Assert.Throws<ArgumentException>(() => new ClaimSpec("t", identifier, "due_at", "lease_until"));
        Assert.Throws<ArgumentException>(() => new ClaimSpec("t", "id", identifier, "lease_until"));
        Assert.Throws<ArgumentException>(() => new ClaimSpec("t", "id", "due_at", identifier));
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var db = _contexts.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(sql, parameters);
    }
}
