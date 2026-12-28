using Npgsql;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// The data folder of the test hosts on one database: hosts that share a database share a key ring. <see cref="TestDb"/>
/// removes it with the database.
/// </summary>
public static class TestDataFolder
{
    public static string For(string connectionString) =>
        Path.Combine(Path.GetTempPath(), "tokama-test-data", new NpgsqlConnectionStringBuilder(connectionString).Database ?? "none");
}
