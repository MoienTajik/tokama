using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;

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
    public async Task Reset_password_without_a_database_makes_none_and_exits_with_1()
    {
        var folder = Directory.CreateTempSubdirectory("tokama-test-");
        try
        {
            var (exitCode, output, error) = await RunProgramInAsync(folder.FullName, ["reset-password"]);

            Assert.Equal(1, exitCode);
            Assert.Equal("", output);
            Assert.Equal("Start Tokama once before you reset the password.", error.TrimEnd());
            Assert.False(File.Exists(Path.Combine(folder.FullName, "tokama.db")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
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
        RunProgramInAsync(TestDataFolder.For(connectionString), args);

    private static async Task<(int ExitCode, string Output, string Error)> RunProgramInAsync(string dataFolder, string[] args)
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
        start.Environment["Shared__DataFolder"] = dataFolder;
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

        // A data folder inside the app's own files is refused at start.
        var exitCode = TokamaHost.Run(
            () => TestHosts.BuildFetcher(db.ConnectionString, new Dictionary<string, string?> { ["Shared:DataFolder"] = AppContext.BaseDirectory }),
            error);

        Assert.Equal(1, exitCode);
        Assert.Contains("data folder", error.ToString(), StringComparison.Ordinal);
    }
}
