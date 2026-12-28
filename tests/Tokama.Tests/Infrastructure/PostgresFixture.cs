using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Tokama.Shared.Data;
using Tokama.Shared.Versioning;

[assembly: AssemblyFixture(typeof(Tokama.Tests.Infrastructure.PostgresFixture))]

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// One migrated database file per test run. Each test gets a copy of it in a folder of its own (see
/// <see cref="TestDb"/>).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    /// <summary>An unmistakable value: tests check that no message holds it.</summary>
    public const string Password = "test-db-Zq7";

    private readonly string _root = Directory.CreateTempSubdirectory("tokama-tests-").FullName;

    private readonly NoLockedDatabase _locked = new();

    private string Template => Path.Combine(_root, "template", "tokama.db");

    public async ValueTask InitializeAsync()
    {
        var folder = Path.GetDirectoryName(Template)!;
        Directory.CreateDirectory(folder);

        // As the app's first start does it, which also proves Initial.
        var database = new DatabaseFile(folder, Open, AppVersion.Running, TimeProvider.System, NullLogger<DatabaseFile>.Instance);
        await database.PrepareAsync(CancellationToken.None);
        await using var context = Open(DatabaseFile.ConnectionString(Template, pooling: false));
        await TestAccount.SetAsync(context);
    }

    private static TokamaDbContext Open(string connectionString) =>
        new(new DbContextOptionsBuilder<TokamaDbContext>().UseTokamaSqlite(connectionString).Options);

    public ValueTask DisposeAsync()
    {
        Directory.Delete(_root, recursive: true);
        _locked.Dispose(); // throws, and so fails the run, when SQLite said "database is locked"
        return ValueTask.CompletedTask;
    }

    /// <summary>Creates a folder with a copy of the template and returns the connection string of the copy.</summary>
    public Task<string> CreateDatabaseAsync()
    {
        var folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "tokama.db");
        File.Copy(Template, file);
        return Task.FromResult(DatabaseFile.ConnectionString(file));
    }

    /// <summary>
    /// Removes the database and its folder. Fails when a column of numbers holds anything else: a time written as text
    /// gives no error, the row is only never found.
    /// </summary>
    public static async Task DropDatabaseAsync(string connectionString)
    {
        var file = new SqliteConnectionStringBuilder(connectionString).DataSource;
        await using (var connection = new SqliteConnection(connectionString))
        {
            SqliteConnection.ClearPool(connection);
        }

        var wrong = File.Exists(file) ? await TextInNumberColumnsAsync(file) : [];
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        Assert.True(wrong.Count == 0, $"Not a number in: {string.Join(", ", wrong)}");
    }

    private static async Task<List<string>> TextInNumberColumnsAsync(string file)
    {
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(file, pooling: false));
        await connection.OpenAsync();
        var columns = new List<(string Table, string Column)>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText =
                "SELECT m.name, c.name FROM sqlite_master m, pragma_table_info(m.name) c WHERE m.type = 'table' AND c.type = 'INTEGER'";
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var wrong = new List<string>();
        foreach (var (table, column) in columns)
        {
            await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Names from the database that the migrations made.
            command.CommandText = $"SELECT EXISTS (SELECT 1 FROM \"{table}\" WHERE typeof(\"{column}\") NOT IN ('integer', 'null'))";
#pragma warning restore CA2100
            if ((long)(await command.ExecuteScalarAsync())! == 1)
            {
                wrong.Add($"{table}.{column}");
            }
        }

        return wrong;
    }
}
