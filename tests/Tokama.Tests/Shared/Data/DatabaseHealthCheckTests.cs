using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

/// <summary><c>/health</c> asks for a read, and gives up on one that blocks.</summary>
public sealed class DatabaseHealthCheckTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_database_that_connects_and_cannot_be_read_is_down()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        await using (var context = db.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE account RENAME TO account_away", Ct);
        }

        using var response = await client.GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    /// <summary>Holds the thread that opens a connection, as a call of SQLite does: it gives back no task and reads no token.</summary>
    private sealed class Blocks(ManualResetEventSlim released) : DbConnectionInterceptor
    {
        private int _opened;

        public int Opened => Volatile.Read(ref _opened);

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _opened);
            // CancellationToken.None on purpose; the timeout only keeps a broken test from hanging.
            released.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task A_call_that_blocks_is_given_up_and_no_other_is_sent_while_it_is_out()
    {
        using var released = new ManualResetEventSlim();
        var blocks = new Blocks(released);
        var clock = new FakeTimeProvider();
        await using var services = new ServiceCollection()
            .AddDbContext<TokamaDbContext>(options => options.UseTokamaSqlite(db.ConnectionString).AddInterceptors(blocks))
            .BuildServiceProvider();
        using var check = new DatabaseHealthCheck(services.GetRequiredService<IServiceScopeFactory>(), clock);
        var context = new HealthCheckContext { Registration = new HealthCheckRegistration("database", check, HealthStatus.Unhealthy, null) };

        // Off the test's thread, so that a check that blocks fails here and does not hang.
        async Task<HealthStatus> AskAsync() =>
            (await Task.Run(() => check.CheckHealthAsync(context, Ct), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)).Status;

        try
        {
            Assert.Equal(HealthStatus.Unhealthy, await AskAsync());

            clock.Advance(TimeSpan.FromSeconds(5)); // the answer is old: a new question
            Assert.Equal(HealthStatus.Unhealthy, await AskAsync());
            Assert.Equal(1, blocks.Opened);
        }
        finally
        {
            released.Set();
        }

        // The call that was out has ended: the database is asked again.
        var status = HealthStatus.Unhealthy;
        for (var tries = 0; tries < 100 && status != HealthStatus.Healthy; tries++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
            clock.Advance(TimeSpan.FromSeconds(5));
            status = await AskAsync();
        }

        Assert.Equal(HealthStatus.Healthy, status);
        Assert.Equal(2, blocks.Opened);
    }
}
