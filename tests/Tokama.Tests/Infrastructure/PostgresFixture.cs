using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Tokama.Shared.Data;

[assembly: AssemblyFixture(typeof(Tokama.Tests.Infrastructure.PostgresFixture))]

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// One PostgreSQL container per test run, with a migrated template database. Each test clones the template (see
/// <see cref="TestDb"/>).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    /// <summary>The server's password. An unmistakable value: tests check that no message holds it.</summary>
    public const string Password = "test-db-Zq7";

    private const string _template = "tokama_template";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine")
        // Postgres 18 images keep the data in /var/lib/postgresql/<major>/docker.
        .WithTmpfsMount("/var/lib/postgresql")
        .WithPassword(Password)
        .WithCommand("-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off")
        .Build();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ExecuteAsync($"CREATE DATABASE {_template}");

        // Not pooled, like the migrations bundle: a pooled connection would keep the template open.
        var options = new DbContextOptionsBuilder<TokamaDbContext>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(ConnectionStringFor(_template)) { Pooling = false }.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new TokamaDbContext(options))
        {
            await context.Database.MigrateAsync();
            await TestAccount.SetAsync(context);
            await TestOwner.AddAsync(context);
        }

        // CREATE DATABASE ... TEMPLATE fails while any connection to the template is open.
        NpgsqlConnection.ClearAllPools();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Creates a database that is a copy of the migrated template and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"t_{Guid.NewGuid():N}";
        // FILE_COPY: with fsync off, copying the few files of the template is about three times as fast as the default,
        // which writes every page to the log, and each test makes a database of its own.
        await ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE {_template} STRATEGY FILE_COPY");
        return ConnectionStringFor(name);
    }

    public Task DropDatabaseAsync(string connectionString) =>
        ExecuteAsync($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(connectionString).Database}\" WITH (FORCE)");

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        // Not pooled: the admin connection must not keep a database busy.
        var admin = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Pooling = false }.ConnectionString;
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
