using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;
using Tokama.Shared.Versioning;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Shared.Data;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class DatabaseStartupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tokama-start-").FullName;
    private readonly CapturingLoggerProvider _logs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Live => Path.Combine(_root, "tokama.db");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task The_folder_is_held_from_before_the_first_worker_until_the_host_has_stopped()
    {
        var worker = new Worker(() => File.Exists(Live));
        using var first = Build(worker);
        await first.StartAsync(Ct);
        Assert.True(worker.FoundTheDatabase);

        var second = new Worker(() => true);
        using (var other = Build(second))
        {
            var e = await Assert.ThrowsAsync<DatabaseStartException>(() => other.StartAsync(Ct));
            Assert.Equal("Another Tokama is using this data folder. Stop it first.", e.Message);
        }

        Assert.Null(second.FoundTheDatabase);

        // The app's own connections are pooled: after the stop, everything is in the one file.
        await using (var app = new SqliteConnection(DatabaseFile.ConnectionString(Live)))
        {
            await app.OpenAsync(Ct);
            await using var write = app.CreateCommand();
            write.CommandText = "INSERT INTO feeds (name) VALUES ('c')";
            await write.ExecuteNonQueryAsync(Ct);
        }

        Assert.True(File.Exists(Live + "-wal"));
        await first.StopAsync(Ct);
        Assert.False(File.Exists(Live + "-wal"));
        DataFolderLock.Take(_root).Dispose();
    }

    [Fact]
    public async Task A_failed_start_says_why_in_fixed_words_and_lets_the_folder_go()
    {
        using (var good = Build(new Worker(() => true)))
        {
            await good.StartAsync(Ct);
            await good.StopAsync(Ct);
        }

        var worker = new Worker(() => true);
        using var error = new StringWriter();

        var code = TokamaHost.Run(() => Build(worker, typeof(SmallContext.Bad)), error);

        const string Why =
            "The update of the database failed. Nothing was changed. To go back, set the image line in compose.yaml back to the version you had before, then run  docker compose up -d";
        Assert.Equal(1, code);
        Assert.Equal($"Tokama host failed: {Why}{Environment.NewLine}", error.ToString());
        Assert.Null(worker.FoundTheDatabase);

        // The log has what the framework writes about a failed start, with the exception.
        var log = string.Join('\n', _logs.Lines);
        Assert.Contains(Why, log, StringComparison.Ordinal);
        Assert.Contains("migration 20990101000000_Bad", log, StringComparison.Ordinal);
        foreach (var secret in new[] { "secret_column", "secret_table", _root, "SELECT ", "CREATE TABLE", "   at " })
        {
            Assert.DoesNotContain(secret, log, StringComparison.Ordinal);
        }

        DataFolderLock.Take(_root).Dispose();
    }

    [Fact]
    public async Task A_folder_the_app_cannot_write_to_is_refused_by_the_data_folder_check()
    {
        var root = Path.Combine(_root, "closed");
        Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration["Shared:DataFolder"] = root;
            DataFolder.Add(builder.Services);
            Add(builder.Services, services => services.GetRequiredService<DataFolder>().Root, next: null);
            await using var app = builder.Build();

            var e = await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync(Ct));

            Assert.StartsWith("Tokama can't write to its data folder.", e.Message, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFileSystemEntries(root));
        }
        finally
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private IHost Build(Worker worker, Type? next = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(settings: null);
        builder.Logging.AddProvider(_logs);
        // The worker first: hosted services start in this order, so only a preparation in StartingAsync is before it.
        builder.Services.AddSingleton<IHostedService>(worker);
        Add(builder.Services, _ => _root, next);
        return builder.Build();
    }

    private static void Add(IServiceCollection services, Func<IServiceProvider, string> root, Type? next)
    {
        services.AddSingleton(provider => new DatabaseFile(
            root(provider),
            connectionString => SmallContext.Open(connectionString, next),
            AppVersion.Parse("1.5.0")!,
            TimeProvider.System,
            provider.GetRequiredService<ILogger<DatabaseFile>>()));
        services.AddHostedService<DatabaseStartup>();
    }

    /// <summary>Stands for every worker of the app: it notes what was there when it started.</summary>
    private sealed class Worker(Func<bool> look) : IHostedService
    {
        public bool? FoundTheDatabase { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            FoundTheDatabase = look();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
