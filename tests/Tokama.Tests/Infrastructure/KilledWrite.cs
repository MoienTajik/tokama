using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// A write without WAL that a kill cut off: the database has changed already, and the journal beside it undoes that.
/// The <c>sqlite3</c> program is the process that dies.
/// </summary>
internal static class KilledWrite
{
    /// <param name="first">What the transaction does before it writes more than its cache holds.</param>
    public static async Task LeaveAsync(string path, string first = "")
    {
        var ct = TestContext.Current.CancellationToken;
        SqliteConnection.ClearAllPools(); // leaving WAL takes the file for itself
        var length = new FileInfo(path).Length;
        using var process = Start(path);
        try
        {
            await process.StandardInput.WriteAsync(
                $"""
                PRAGMA journal_mode = DELETE;
                PRAGMA cache_size = 1;
                PRAGMA cache_spill = 1;
                BEGIN;
                {first}
                CREATE TABLE half (x BLOB);
                INSERT INTO half WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2000) SELECT randomblob(2000) FROM n;

                """);
            await process.StandardInput.FlushAsync(ct);
            var waited = Stopwatch.StartNew();
            while (!File.Exists(path + "-journal") || new FileInfo(path).Length < length + (1024 * 1024))
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "sqlite3 did not get into its write");
                await Task.Delay(TimeSpan.FromMilliseconds(10), ct);
            }
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync(ct);
        }
    }

    // Fails, never skips: without the program these rules are not tested.
    private static Process Start(string path)
    {
        try
        {
            return Process.Start(new ProcessStartInfo("sqlite3", [path]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("This test needs the sqlite3 program, and it is not on PATH. Install sqlite3 and run the test again.");
        }
    }
}
