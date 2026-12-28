using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests;

/// <summary>Starts Tokama.Web against a real PostgreSQL. Proves that DI, configuration and the database connection work together.</summary>
public sealed class HealthEndpointTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Health_is_healthy_when_the_database_is_reachable()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_database_is_asked_again_only_after_5_seconds()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        async Task<HttpStatusCode> AskAsync() => (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await AskAsync());

        await db.AllowConnectionsAsync(false);
        try
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(4));
            Assert.Equal(HttpStatusCode.OK, await AskAsync()); // the kept answer: a new question would fail

            factory.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await AskAsync());
        }
        finally
        {
            await db.AllowConnectionsAsync(true);
        }

        factory.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, await AskAsync());
    }

    [Fact]
    public async Task A_worker_that_is_late_makes_the_app_unhealthy_without_naming_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        var pulse = factory.Services.GetRequiredService<WorkerPulse>();
        async Task<(HttpStatusCode, string)> AskAsync()
        {
            using var response = await client.GetAsync("/health", ct);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }

        var idle = TimeSpan.FromMinutes(10);
        pulse.Beat("SomeWorker", idle);
        factory.Clock.Advance(idle + TimeSpan.FromMinutes(45));
        Assert.Equal((HttpStatusCode.OK, "Healthy"), await AskAsync());

        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "Unhealthy"), await AskAsync());

        pulse.Beat("SomeWorker", idle);
        Assert.Equal((HttpStatusCode.OK, "Healthy"), await AskAsync());
    }

    // Not through the web host: with a silent database that test takes 15 seconds longer.
    [Fact]
    public async Task A_database_that_hangs_is_down_within_seconds()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0); // takes a connection and never says a word
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        await using var services = new ServiceCollection()
            .AddDbContext<TokamaDbContext>(options => options.UseNpgsql($"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x"))
            .BuildServiceProvider();
        using var check = new DatabaseHealthCheck(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var context = new HealthCheckContext { Registration = new HealthCheckRegistration("database", check, HealthStatus.Unhealthy, null) };

        // Npgsql gives up after 15 seconds on its own.
        var result = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }
}
