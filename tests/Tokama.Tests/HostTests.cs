using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;

namespace Tokama.Tests;

/// <summary>
/// The app builds, starts and stops. Building proves <c>ValidateOnBuild</c> (every registration can be resolved);
/// starting proves the options validation.
/// </summary>
public sealed class HostTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public void The_app_has_exactly_these_workers_each_once()
    {
        var builder = Tokama.Web.Program.CreateBuilder([]);

        var workers = builder.Services
            .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.IsAssignableTo(typeof(LoopWorker)) == true)
            .Select(d => d.ImplementationType!.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "BookWorker", "DigestWorker", "FetchWorker", "IconWorker", "KindleWorker",
                "NotificationWorker", "PageWorker", "PruningWorker", "SaveNoteWorker",
                "UpdateWorker",
            ],
            workers);
    }

    [Fact]
    public async Task The_app_starts_and_stops_with_every_worker()
    {
        using var host = TestHosts.BuildWithAllWorkers(db.ConnectionString);

        Assert.Equal(10, host.Services.GetServices<IHostedService>().OfType<LoopWorker>().Count());
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_test_web_host_runs_no_worker()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);

        Assert.Empty(factory.Services.GetServices<IHostedService>().OfType<LoopWorker>());
    }

    [Fact]
    public async Task The_fetching_host_starts_and_stops()
    {
        using var host = TestHosts.BuildFetcher(db.ConnectionString);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_digesting_host_starts_and_stops()
    {
        using var host = TestHosts.BuildDigest(db.ConnectionString);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Host_without_a_connection_string_fails_at_start()
    {
        using var host = TestHosts.BuildFetcher("");

        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("ConnectionStrings:Tokama", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Include Error Detail", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production", "Include Error Detail=true")]
    [InlineData("Production", "IncludeErrorDetail=True")]
    [InlineData("Production", "INCLUDEERRORDETAIL=TRUE")]
    [InlineData("Production", " include error detail = true ")]
    [InlineData("Staging", "Include Error Detail=true")]
    public async Task Include_error_detail_is_refused_outside_development(string environment, string setting)
    {
        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => TestHosts.StartWebAsync(
            environment, db.ConnectionString, WithSetting(setting), new ProbeFeature()));

        Assert.Contains("Include Error Detail", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PostgresFixture.Password, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Include_error_detail_false_is_accepted_outside_development()
    {
        await using var app = await TestHosts.StartWebAsync(
            Environments.Production, db.ConnectionString, WithSetting("Include Error Detail=false"), new ProbeFeature());
    }

    [Fact]
    public async Task Include_error_detail_is_allowed_in_development()
    {
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString, WithSetting("Include Error Detail=true"), new ProbeFeature());
    }

    [Fact]
    public async Task Include_error_detail_is_refused_by_a_host_with_workers()
    {
        using var host = TestHosts.BuildFetcher(Environments.Production, db.ConnectionString, new Dictionary<string, string?>
        {
            ["ConnectionStrings:Tokama"] = db.ConnectionString + ";Include Error Detail=true",
        });

        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains(
            "Connection string 'ConnectionStrings:Tokama' must not set 'Include Error Detail' outside Development",
            ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PostgresFixture.Password, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password=Zq7MarkA;Zq7MarkB=Zq7MarkC")]
    [InlineData("Password=Zq7MarkA;Zq7MarkB;Database=d")]
    [InlineData("Port=Zq7MarkP")]
    [InlineData("Include Error Detail=Zq7MarkX")]
    public async Task A_malformed_connection_string_fails_the_start_without_its_text(string setting)
    {
        var error = new StringWriter();
        var ct = TestContext.Current.CancellationToken;

        // Bounded: if the malformed validator is lost, validation passes and Run blocks in host.Run() for ever.
        // On a timeout the host is stopped, so it cannot outlive the test and change the exit code of the run.
        IHost? built = null;
        var run = Task.Run(
            () => TokamaHost.Run(() => built = TestHosts.BuildFetcher(Environments.Production, db.ConnectionString, WithSetting(setting)), error),
            ct);
        int exitCode;
        try
        {
            exitCode = await run.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
        catch (TimeoutException)
        {
            // On a busy machine the host may not be built yet. Wait for it, so that it can be stopped.
            while (built is null && !run.IsCompleted)
            {
                await Task.Delay(100, ct);
            }

            if (!run.IsCompleted)
            {
                await built!.StopAsync(ct);
            }

            await run;
            throw new TimeoutException("The start took longer than 30 s, so the host did not refuse the connection string in time.");
        }

        var output = error.ToString();
        Assert.Equal(1, exitCode);
        Assert.Contains("is malformed", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Zq7Mark", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PostgresFixture.Password, output, StringComparison.Ordinal);
    }

    /// <summary>
    /// Settings whose connection string is the database's plus <paramref name="setting"/>, spelled as given.
    /// </summary>
    private Dictionary<string, string?> WithSetting(string setting) => new()
    {
        ["ConnectionStrings:Tokama"] = db.ConnectionString + ";" + setting,
    };

    [Theory]
    [InlineData("reset-pasword")]
    [InlineData("reset-password", "now")]
    [InlineData("help")]
    public async Task A_word_that_is_no_command_prints_one_line_and_exits_with_2(params string[] args)
    {
        var (exitCode, output, error) = await RunProgramAsync(db.ConnectionString, args);

        Assert.Equal(2, exitCode);
        Assert.Equal("", output);
        Assert.Equal("Unknown command. Usage: tokama [reset-password]", error.TrimEnd());
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public async Task Asking_for_help_prints_the_usage_and_starts_nothing(string word)
    {
        var (exitCode, output, error) = await RunProgramAsync(db.ConnectionString, word);

        Assert.Equal("", error);
        Assert.Equal("Usage: tokama [reset-password]", output.TrimEnd());
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task The_program_runs_reset_password_says_one_thing_and_ends()
    {
        var (exitCode, output, error) = await RunProgramAsync(db.ConnectionString, "reset-password");

        Assert.Equal("", error);
        Assert.Equal(Tokama.Features.Auth.PasswordReset.Done, output.TrimEnd());
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task A_command_that_fails_exits_with_1_and_quotes_no_setting()
    {
        // Nothing listens on port 1.
        var (exitCode, output, error) = await RunProgramAsync(
            "Host=127.0.0.1;Port=1;Database=Zq7MarkD;Username=Zq7MarkU;Password=Zq7MarkP", db.ConnectionString, ["reset-password"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("The command failed (NpgsqlException).", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Zq7Mark", output + error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_command_starts_nothing_of_the_app()
    {
        var started = false;
        using var host = TestHosts.BuildFetcher(db.ConnectionString);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        using var registration = lifetime.ApplicationStarted.Register(() => started = true);

        var exitCode = TokamaHost.RunCommand(() => host, _ => Task.FromResult("done"), TextWriter.Null);

        Assert.Equal(0, exitCode);
        Assert.False(started);
    }

    /// <summary>The built program as a process of its own, in Production, which is how a container runs it.</summary>
    private static Task<(int ExitCode, string Output, string Error)> RunProgramAsync(string connectionString, params string[] args) =>
        RunProgramAsync(connectionString, connectionString, args);

    private static async Task<(int ExitCode, string Output, string Error)> RunProgramAsync(string connectionString, string dataOf, string[] args)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Tokama.Web.dll"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ConnectionStrings__Tokama"] = connectionString;
        start.Environment["Shared__DataFolder"] = TestDataFolder.For(dataOf);
        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(); // it started a server instead of ending
            }
        }
    }

    [Fact]
    public void Run_returns_1_and_reports_when_the_host_cannot_be_created()
    {
        var error = new StringWriter();

        var exitCode = TokamaHost.Run(() => throw new InvalidOperationException("no host today"), error);

        Assert.Equal(1, exitCode);
        Assert.Contains("no host today", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Run_returns_1_when_the_host_fails_to_start()
    {
        var error = new StringWriter();

        var exitCode = TokamaHost.Run(() => TestHosts.BuildFetcher(""), error);

        Assert.Equal(1, exitCode);
        Assert.Contains("ConnectionStrings:Tokama", error.ToString(), StringComparison.Ordinal);
    }
}
