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
    public void Each_error_is_read_by_the_app_as_what_it_is_called()
    {
        Assert.True(DbErrors.IsUniqueViolation(DbFaults.Unique()));
        Assert.True(DbErrors.IsRefused(DbFaults.Refused()));
        Assert.False(DbErrors.IsUniqueViolation(DbFaults.Refused()));
        Assert.False(DbErrors.IsRefused(DbFaults.Transient()));
        Assert.False(DbErrors.IsRefused(DbFaults.DiskFull()));
    }
}
