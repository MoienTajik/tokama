using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Pruning;

/// <summary>The night: the copy, then the pass, then the free pages go back to the disk.</summary>
public sealed class NightlyCopyTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Backups => Path.Combine(TestDataFolder.For(db.ConnectionString), "backups");

    private string[] Kept() => Directory.Exists(Backups)
        ? [.. Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)]
        : [];

    [Fact]
    public async Task One_copy_for_each_day_from_the_time_of_the_pass_on_also_after_a_restart()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 3, 0, 0, TimeSpan.Zero));
        await using var first = await PruneHarness.CreateAsync(db, clock);

        await first.Runner.RunIfDueAsync(Ct);
        await first.Runner.RunIfDueAsync(Ct);
        clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1));
        await using var restarted = await PruneHarness.CreateAsync(db, clock);
        await restarted.Runner.RunIfDueAsync(Ct);

        Assert.Equal(["tokama-2027-01-20.db"], Kept());
        Assert.Single(first.Logs.Lines.Concat(restarted.Logs.Lines), l => l.Contains("Nightly copy written: tokama-2027-01-20.db", StringComparison.Ordinal));
    }

    // A machine that is only on between midnight and 03:00 UTC.
    [Fact]
    public async Task A_machine_that_is_never_on_at_the_time_of_the_pass_gets_a_copy_each_day()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 0, 10, 0, TimeSpan.Zero));
        for (var day = 0; day < 3; day++)
        {
            await using var h = await PruneHarness.CreateAsync(db, clock);
            await h.Runner.RunIfDueAsync(Ct);
            clock.Advance(TimeSpan.FromMinutes(165)); // 02:55
            await h.Runner.RunIfDueAsync(Ct);
            clock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromMinutes(165));
        }

        Assert.Equal(["tokama-2027-01-19.db", "tokama-2027-01-20.db", "tokama-2027-01-21.db"], Kept());
    }

    [Fact]
    public async Task The_copy_holds_what_the_same_night_deletes()
    {
        await using var h = await PruneHarness.CreateAsync(db);
        await h.AddFeedAsync(followed: false, orphaned: TimeSpan.FromDays(40));

        await h.Runner.RunIfDueAsync(Ct);

        Assert.Equal(0, await h.CountAsync<Feed>());
        var copy = Path.Combine(Backups, Assert.Single(Kept()));
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(copy, pooling: false));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM feeds";
        Assert.Equal(1L, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task On_a_full_disk_the_pass_runs_without_a_copy()
    {
        await using var h = await PruneHarness.CreateAsync(db, freeSpace: _ => 0);
        await h.AddFeedAsync(followed: false, orphaned: TimeSpan.FromDays(40));

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Runner.RunIfDueAsync(Ct));

        Assert.Equal(0, await h.CountAsync<Feed>());
        Assert.Empty(Kept());
    }

    [Fact]
    public async Task A_copy_that_fails_for_another_reason_leaves_everything_and_is_tried_again()
    {
        await using var h = await PruneHarness.CreateAsync(db);
        await h.AddFeedAsync(followed: false, orphaned: TimeSpan.FromDays(40));
        await File.WriteAllTextAsync(Backups, "in the way", Ct);

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Runner.RunIfDueAsync(Ct));

        Assert.Equal("The nightly copy failed.", failed.Message);
        Assert.Null(failed.InnerException);
        Assert.Equal(1, await h.CountAsync<Feed>());
        Assert.Contains(h.Logs.Lines, l => l.Contains("The nightly copy failed: IOException", StringComparison.Ordinal));

        File.Delete(Backups);
        await h.Runner.RunIfDueAsync(Ct);

        Assert.Single(Kept());
        Assert.Equal(0, await h.CountAsync<Feed>());
    }

    [Fact]
    public async Task The_space_that_a_pass_frees_goes_back_to_the_disk()
    {
        await using var h = await PruneHarness.CreateAsync(db);
        var feed = await h.AddFeedAsync(followed: false, orphaned: TimeSpan.FromDays(40));
        var at = h.Now - TimeSpan.FromDays(70);
        await h.AddAsync([.. Enumerable.Range(0, 4000).Select(_ => new Item
        {
            FeedId = feed,
            Guid = Guid.NewGuid().ToString(),
            Title = "t",
            Text = new string('x', 3000),
            PublishedAt = at,
            FirstSeenAt = at,
            ContentHash = [1],
        })]);
        var file = Path.Combine(TestDataFolder.For(db.ConnectionString), "tokama.db");
        async Task<long> LengthAsync()
        {
            await h.ReadAsync(c => c.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)", Ct));
            return new FileInfo(file).Length;
        }

        var before = await LengthAsync();

        await h.Runner.RunIfDueAsync(Ct);

        var free = await h.ReadAsync(async c =>
            (await c.Database.SqlQueryRaw<long>("SELECT freelist_count AS \"Value\" FROM pragma_freelist_count").ToListAsync(Ct))[0]);
        Assert.InRange(free, 0, 1000);
        Assert.True(await LengthAsync() < before - (8 * 1024 * 1024));
    }
}
