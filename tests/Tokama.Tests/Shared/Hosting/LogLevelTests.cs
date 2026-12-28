using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;
using Tokama.Tests.ErrorProbe;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Shared.Hosting;

/// <summary>The hosts' default log levels: the framework's routine lines are left out, and configuration can ask for them.</summary>
public sealed class LogLevelTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _sql = "Microsoft.EntityFrameworkCore.Database.Command";
    private const string _aspNet = "Microsoft.AspNetCore";

    // The setting is what Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Information gives.
    [Theory]
    [InlineData(null, false)]
    [InlineData("Information", true)]
    public async Task A_successful_command_is_logged_only_when_configuration_asks_and_a_failed_one_always(string? level, bool logged)
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new CapturingLoggerProvider();
        using var host = TestHosts.BuildFetcher(db.ConnectionString, Level(_sql, level), s => s.AddLogging(b => b.AddProvider(logs)));
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TokamaDbContext>().Database;

        await database.ExecuteSqlRawAsync("SELECT 'it works'", ct);
        await Assert.ThrowsAnyAsync<DbException>(() => database.ExecuteSqlRawAsync("SELECT * FROM no_such_table", ct));

        Assert.Equal(logged, logs.Lines.Any(l => l.StartsWith(_sql, StringComparison.Ordinal) && l.Contains("it works", StringComparison.Ordinal)));
        Assert.Contains(
            logs.Lines.Zip(logs.Levels),
            x => x.Second == LogLevel.Error && x.First.StartsWith(_sql, StringComparison.Ordinal) && x.First.Contains("no_such_table", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Information", true)]
    public async Task A_request_is_logged_only_when_configuration_asks_and_an_unhandled_exception_always(string? level, bool logged)
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new CapturingLoggerProvider();
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString, Level(_aspNet, level), new ErrorProbeFeature(), new CaptureFeature(logs));
        using var client = TestHosts.Client(app, signedIn: true);

        using var page = await client.GetAsync("/error/403", ct);
        using var missing = await client.GetAsync("/no-such-page", ct);
        var routine = logs.Categories.Zip(logs.Levels)
            .Any(x => x.First.StartsWith(_aspNet, StringComparison.Ordinal) && x.Second < LogLevel.Warning);
        using var failed = await client.GetAsync("/probe/fail", ct);

        Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(logged, routine);
        Assert.Contains(
            logs.Categories.Zip(logs.Levels),
            x => x.Second == LogLevel.Error && x.First == "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware");
        // The lines for start and stop are not cut with the rest.
        Assert.True(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.Hosting.Lifetime").IsEnabled(LogLevel.Information));
    }

    private static Dictionary<string, string?>? Level(string category, string? level) =>
        level is null ? null : new Dictionary<string, string?> { [$"Logging:LogLevel:{category}"] = level };

    private sealed class CaptureFeature(CapturingLoggerProvider logs) : IFeature
    {
        public void AddServices(FeatureContext context) => context.Services.AddLogging(b => b.AddProvider(logs));

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
        }
    }
}
