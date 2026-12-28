using System.Collections;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tokama.Shared.Data;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Class fixture: one migrated database per test, because the database belongs to one person.
/// <see cref="ConnectionString"/> makes it when a test first asks for it and drops the one of the test before; tests of
/// one class run one after another. It is the <c>postgres</c> superuser: tests seed and assert with it.
/// </summary>
public sealed class TestDb(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly Lock _gate = new();
    private string? _test;
    private string? _database;

    public string ConnectionString
    {
        get
        {
            // A read without a current test (class setup, a background thread) never switches the database.
            var test = TestContext.Current.Test?.UniqueID;
            lock (_gate)
            {
                if (_database is null || (test is not null && _test is not null && _test != test))
                {
                    var before = _database;
                    _database = Task.Run(async () =>
                    {
                        if (before is not null)
                        {
                            await DropAsync(before);
                        }

                        return await postgres.CreateDatabaseAsync();
                    }).GetAwaiter().GetResult();
                }

                _test = test ?? _test;
                return _database;
            }
        }
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await DropAsync(_database);
        }
    }

    private async Task DropAsync(string database)
    {
        await postgres.DropDatabaseAsync(database);
        var folder = TestDataFolder.For(database);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Returns when <paramref name="count"/> writers wait for a transaction that the test holds. <paramref name="work"/>
    /// must not end before.
    /// </summary>
    public Task WaitForWritersAsync(int count, Task? work = null) => WaitingWriters.Of(ConnectionString).ReachAsync(count, work);

    /// <summary>
    /// Deletes all rows of these tables, in this order. Rows that point at them go or lose the link, as the foreign key says.
    /// </summary>
    public async Task EmptyAsync(params string[] tables)
    {
        await using var context = NewContext();
#pragma warning disable EF1002 // Table names from the tests.
        foreach (var table in tables)
        {
            await context.Database.ExecuteSqlRawAsync($"DELETE FROM {table}", TestContext.Current.CancellationToken);
        }
#pragma warning restore EF1002
    }

    /// <summary>Closes this database to everybody, its open connections too, or opens it again.</summary>
    public async Task AllowConnectionsAsync(bool allow)
    {
        var database = new NpgsqlConnectionStringBuilder(ConnectionString).Database!;
        var server = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "postgres", Pooling = false };
        await using var connection = new NpgsqlConnection(server.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"ALTER DATABASE \"{database}\" ALLOW_CONNECTIONS {(allow ? "true" : "false")}";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        if (!allow)
        {
            command.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @database";
            command.Parameters.AddWithValue("database", database);
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>A context as the <c>postgres</c> superuser, for seeding, asserting and migrating.</summary>
    public TokamaDbContext NewContext() => new(Options(ConnectionString));

    /// <summary>The options of every context that the tests make themselves: the one place that names the provider.</summary>
    public static DbContextOptions<TokamaDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<TokamaDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(WaitingWriters.Of(connectionString))
            .Options;

    /// <summary>Every value of every table that the app maps, as text, and how many tables were read.</summary>
    public async Task<(int Tables, List<string> Values)> EverythingStoredAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = NewContext();
        var tables = context.Model.GetEntityTypes().Select(t => t.GetTableName()).OfType<string>().Distinct().ToList();
        await context.Database.OpenConnectionAsync(ct);
        var values = new List<string>();
        foreach (var table in tables)
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
#pragma warning disable CA2100 // Table names from the model.
            command.CommandText = $"SELECT * FROM {table}";
#pragma warning restore CA2100
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    values.Add(AsText(reader.GetValue(i)));
                }
            }
        }

        return (tables.Count, values);
    }

    private static string AsText(object value) => value switch
    {
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        string text => text,
        IEnumerable list => string.Join(' ', list.Cast<object>().Select(AsText)),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };
}

/// <summary>Contexts for a store or worker that a test builds by hand.</summary>
internal sealed class TestContexts(string connectionString) : IDbContextFactory<TokamaDbContext>
{
    public TokamaDbContext CreateDbContext() => new(TestDb.Options(connectionString));
}
