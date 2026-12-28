using Microsoft.Data.Sqlite;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// The data folder of the test hosts on one database: the folder that holds its file, so hosts that share a database
/// share a key ring. <see cref="TestDb"/> removes it with the database.
/// </summary>
public static class TestDataFolder
{
    public static string For(string connectionString) =>
        Path.GetDirectoryName(new SqliteConnectionStringBuilder(connectionString).DataSource)!;
}
