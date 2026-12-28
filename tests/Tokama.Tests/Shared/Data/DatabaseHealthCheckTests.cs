using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            // CancellationToken.None on purpose; the timeout only keeps a broken test from hanging.
            released.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task A_call_that_blocks_its_thread_is_given_up_after_the_limit()
    {
        using var released = new ManualResetEventSlim();
        await using var services = new ServiceCollection()
            .AddDbContext<TokamaDbContext>(options => options.UseTokamaSqlite(db.ConnectionString).AddInterceptors(new Blocks(released)))
            .BuildServiceProvider();
        using var check = new DatabaseHealthCheck(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var context = new HealthCheckContext { Registration = new HealthCheckRegistration("database", check, HealthStatus.Unhealthy, null) };
        try
        {
            var result = await Task.Run(() => check.CheckHealthAsync(context, Ct), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

            Assert.Equal(HealthStatus.Unhealthy, result.Status);
        }
        finally
        {
            released.Set();
        }
    }
}
