using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Infrastructure;

/// <summary>The tools that other tests rely on to make a write fail.</summary>
public sealed class DbFaultTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Only_the_nth_write_of_the_table_fails_and_nothing_of_it_is_stored()
    {
        var fault = new DbFault("feeds", () => DbFaults.Unique(), nth: 2);
        var options = new DbContextOptionsBuilder<TokamaDbContext>(TestDb.Options(db.ConnectionString)).AddInterceptors(fault).Options;
        async Task AddAsync(int n)
        {
            await using var context = new TokamaDbContext(options);
            context.Feeds.Add(new Feed { Url = $"https://{n}.example/", FetchInterval = TimeSpan.FromHours(1) });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AddAsync(1);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(2));
        await AddAsync(3);

        Assert.True(fault.Happened);
        Assert.True(DbErrors.IsUniqueViolation(error));
        await using var read = db.NewContext();
        Assert.Equal(2, await read.Feeds.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_fault_that_stays_fails_every_write_that_it_picks_and_no_other()
    {
        const string marked = "https://marked.example/";
        var fault = new DbFault("feeds", () => DbFaults.Refused())
        {
            Only = command => command.Parameters.Cast<DbParameter>().Any(p => Equals(p.Value, marked)),
            Stays = true,
        };
        var options = new DbContextOptionsBuilder<TokamaDbContext>(TestDb.Options(db.ConnectionString)).AddInterceptors(fault).Options;
        async Task AddAsync(string url)
        {
            await using var context = new TokamaDbContext(options);
            context.Feeds.Add(new Feed { Url = url, FetchInterval = TimeSpan.FromHours(1) });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await AddAsync("https://before.example/");
        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(marked));
        await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(marked));
        await AddAsync("https://after.example/");
    }

    [Fact]
    public async Task A_column_that_a_write_only_looks_at_is_not_one_that_it_sets()
    {
        var fault = new DbFault("feeds", () => DbFaults.Refused()) { Setting = "title" };
        var options = new DbContextOptionsBuilder<TokamaDbContext>(TestDb.Options(db.ConnectionString)).AddInterceptors(fault).Options;
        await using var context = new TokamaDbContext(options);

        await context.Feeds.Where(f => f.Title == "old")
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.SiteUrl, "https://site.example/"), TestContext.Current.CancellationToken);
        Assert.False(fault.Happened);

        await Assert.ThrowsAnyAsync<Exception>(() => context.Feeds.Where(f => f.Title == "old")
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.Title, "new"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Everything_stored_holds_the_values_of_bytes_and_lists_too()
    {
        await using (var context = db.NewContext())
        {
            context.ApiKeys.Add(new ApiKey { Ciphertext = "text-in-bytes"u8.ToArray() });
            context.ChosenTags.Add(new ChosenTag { Key = "key", Feeds = ["text-in-a-list"] });
            context.Schedules.Add(new Schedule { TimeZone = "UTC", Days = [3, 5], Times = [new TimeOnly(7, 45)] });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var (_, values) = await db.EverythingStoredAsync();

        Assert.Contains("text-in-bytes", values);
        // A list is one value: its JSON.
        Assert.Contains(values, value => value.Contains("text-in-a-list", StringComparison.Ordinal));
        Assert.Contains("[3,5]", values);
        Assert.Contains(values, value => value.Contains("07:45", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_error_is_read_by_the_app_as_what_it_is_called()
    {
        Assert.True(DbErrors.IsUniqueViolation(DbFaults.Unique()));
        Assert.True(DbErrors.IsRefused(DbFaults.Refused()));
        Assert.False(DbErrors.IsUniqueViolation(DbFaults.Refused()));
        Assert.False(DbErrors.IsRefused(DbFaults.Transient()));
        Assert.False(DbErrors.IsRefused(DbFaults.DiskFull()));
    }
}
