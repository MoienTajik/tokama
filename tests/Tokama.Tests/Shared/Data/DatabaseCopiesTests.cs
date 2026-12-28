using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Shared.Versioning;
using Tokama.Tests.Infrastructure;

#pragma warning disable CA2100 // The SQL of these tests is written here.

namespace Tokama.Tests.Shared.Data;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class DatabaseCopiesTests(TestDb db) : IClassFixture<TestDb>
{
    private const UnixFileMode _ownerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private static readonly DateOnly _day = new(2027, 1, 20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => TestDataFolder.For(db.ConnectionString);

    private string Backups => Path.Combine(Root, "backups");

    private string[] Kept() => Directory.Exists(Backups)
        ? [.. Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)]
        : [];

    private void Seed(params string[] names)
    {
        Directory.CreateDirectory(Backups);
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(Backups, name), "");
        }
    }

    [Fact]
    public async Task A_night_writes_one_copy_that_only_the_app_can_read()
    {
        var copies = new DatabaseCopies(Root);
        Assert.Null(copies.LastNightlyCopy(_day));
        await ExecuteAsync(db.ConnectionString, "INSERT INTO feeds (url, status, next_fetch_at, fetch_interval, consecutive_errors, created_at) VALUES ('https://a.example/f', 'active', 0, 1, 0, 0)");

        var written = copies.WriteNightly(_day);

        var path = Path.Combine(Backups, "tokama-2027-01-20.db");
        Assert.Equal(new DatabaseCopy("tokama-2027-01-20.db", new FileInfo(path).Length), written);
        Assert.Equal(["tokama-2027-01-20.db"], Kept());
        Assert.Equal(_ownerFile, File.GetUnixFileMode(path));
        Assert.Equal(_ownerFile | UnixFileMode.UserExecute, File.GetUnixFileMode(Backups));
        Assert.Equal(1L, await ScalarAsync(DatabaseFile.ConnectionString(path, pooling: false), "SELECT count(*) FROM feeds"));
        // By the name, not by the time of the file; a later name is from a clock that was ahead.
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Seed("tokama-2030-01-01.db");
        Assert.Equal(_day, copies.LastNightlyCopy(_day));
        Assert.Equal(_day, copies.LastNightlyCopy(_day.AddDays(5)));
        Assert.Null(copies.LastNightlyCopy(_day.AddDays(-1)));
        File.Delete(Path.Combine(Backups, "tokama-2030-01-01.db"));
        Assert.False(copies.LastTryFoundTheDiskFull);

        Assert.Null(copies.WriteNightly(_day));
    }

    [Fact]
    public void Seven_nights_and_three_updates_stay_and_no_other_file_is_touched()
    {
        string[] others =
        [
            "notes.txt", "tokama.db", "tokama-2026-01-01.db.bak", "tokama-2026-1-1.db", "my-tokama-2026-01-01.db",
            "replaced-2026.db", "before-1.0.0-from-0.9.0.db",
        ];
        Seed(others);
        Seed([.. Enumerable.Range(10, 8).Select(d => $"tokama-2027-01-{d}.db")]);
        // By the whole name 1.10.0 would sort before 1.9.0: the time in the name counts.
        Seed(
            "before-1.10.0-from-1.9.0-20270110-000000.db", "before-1.9.0-from-1.8.0-20270109-000000.db",
            "before-1.8.0-from-unknown-20270108-000000.db", "before-1.11.0-from-1.10.0-20270111-000000.db");

        new DatabaseCopies(Root).WriteNightly(_day);

        string[] expected =
        [
            .. others,
            "tokama-2027-01-12.db", "tokama-2027-01-13.db", "tokama-2027-01-14.db", "tokama-2027-01-15.db",
            "tokama-2027-01-16.db", "tokama-2027-01-17.db", "tokama-2027-01-20.db",
            "before-1.9.0-from-1.8.0-20270109-000000.db", "before-1.10.0-from-1.9.0-20270110-000000.db",
            "before-1.11.0-from-1.10.0-20270111-000000.db",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), Kept());
    }

    [Fact]
    public void What_a_restore_replaced_goes_after_seven_days()
    {
        string[] stay = ["replaced-20270113-000000.db", "replaced-20270120-000000.db", "replaced-20300101-000000.db"];
        Seed(stay);
        Seed("replaced-20270112-235959.db", "replaced-20270112-235959.db-wal");

        new DatabaseCopies(Root).WriteNightly(_day);

        Assert.Equal(stay.Append("tokama-2027-01-20.db").Order(StringComparer.Ordinal), Kept());
    }

    [Fact]
    public void What_a_restore_replaced_goes_on_a_full_disk_too()
    {
        Seed("replaced-20270112-235959.db");

        Assert.Throws<DatabaseStartException>(() => new DatabaseCopies(Root, _ => 0).WriteNightly(_day));

        Assert.Empty(Kept());
    }

    // A clock that was ahead for a while leaves names from the future.
    [Fact]
    public void The_copy_just_written_stays_beside_later_names()
    {
        Seed([.. Enumerable.Range(10, 7).Select(d => $"tokama-2030-01-{d}.db")]);

        new DatabaseCopies(Root).WriteNightly(_day);

        Assert.Contains("tokama-2027-01-20.db", Kept());
        Assert.Equal(7, Kept().Length);
    }

    [Fact]
    public async Task With_too_little_space_nothing_is_written_and_the_full_disk_is_remembered()
    {
        var free = 0L;
        var copies = new DatabaseCopies(Root, _ => free);

        var refused = Assert.Throws<DatabaseStartException>(() => copies.WriteNightly(_day));

        Assert.Matches("^The data folder needs [0-9]+ MB of free space for the copy\\.$", refused.Message);
        Assert.Empty(Kept());
        Assert.True(copies.LastTryFoundTheDiskFull);

        // The next try fails for another reason: the flag speaks of the newest try only.
        free = long.MaxValue;
        Directory.Delete(Backups);
        await File.WriteAllTextAsync(Backups, "in the way", Ct);
        Assert.ThrowsAny<IOException>(() => copies.WriteNightly(_day));
        Assert.False(copies.LastTryFoundTheDiskFull);

        File.Delete(Backups);
        free = 0;
        Assert.Throws<DatabaseStartException>(() => copies.WriteNightly(_day));
        free = long.MaxValue;
        copies.WriteNightly(_day);

        Assert.False(copies.LastTryFoundTheDiskFull);
    }

    [Fact]
    public async Task A_copy_that_does_not_pass_its_check_is_not_kept()
    {
        await ExecuteAsync(db.ConnectionString, "DROP TABLE __EFMigrationsHistory");
        var copies = new DatabaseCopies(Root);

        var refused = Assert.Throws<DatabaseStartException>(() => copies.WriteNightly(_day));

        Assert.Equal("The copy did not pass its check.", refused.Message);
        Assert.Empty(Kept());
        Assert.False(copies.LastTryFoundTheDiskFull);
    }

    [Fact]
    public async Task A_copy_with_damaged_bytes_is_not_kept_and_pushes_out_no_good_one()
    {
        const string url = "https://indexed.example/feed";
        await ExecuteAsync(db.ConnectionString, $"INSERT INTO feeds (url, status, next_fetch_at, fetch_interval, consecutive_errors, created_at) VALUES ('{url}', 'active', 0, 1, 0, 0)");
        await ExecuteAsync(db.ConnectionString, "PRAGMA wal_checkpoint(TRUNCATE)");
        var live = Path.Combine(Root, "tokama.db");
        var bytes = await File.ReadAllBytesAsync(live, Ct);
        var at = bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(url));
        Assert.True(at > 0);
        "XXXX"u8.CopyTo(bytes.AsSpan(at + 8));
        await using (var connection = new SqliteConnection(db.ConnectionString))
        {
            SqliteConnection.ClearPool(connection);
        }

        await File.WriteAllBytesAsync(live, bytes, Ct);
        string[] good = [.. Enumerable.Range(10, 7).Select(d => $"tokama-2027-01-{d}.db")];
        Seed(good);

        Assert.ThrowsAny<Exception>(() => new DatabaseCopies(Root).WriteNightly(_day));

        Assert.Equal(good, Kept());
    }

    [Fact]
    public async Task While_no_password_is_set_no_copy_is_written_and_none_is_removed()
    {
        await ExecuteAsync(db.ConnectionString, "UPDATE account SET password_hash = NULL, session_stamp = NULL");
        string[] good = [.. Enumerable.Range(10, 7).Select(d => $"tokama-2027-01-{d}.db")];
        Seed(good);

        Assert.Null(new DatabaseCopies(Root).WriteNightly(_day));

        Assert.Equal(good, Kept());
    }

    [Fact]
    public async Task The_app_keeps_writing_while_the_copy_is_made()
    {
        await ExecuteAsync(db.ConnectionString, "CREATE TABLE filler (data BLOB)");
        await ExecuteAsync(db.ConnectionString, "INSERT INTO filler WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 20000) SELECT randomblob(2000) FROM n");
        using var stop = new CancellationTokenSource();
        var writes = 0;
        var writer = Task.Run(
            async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    await ExecuteAsync(db.ConnectionString, "INSERT INTO filler VALUES (randomblob(100))");
                    Interlocked.Increment(ref writes);
                }
            },
            Ct);
        while (Volatile.Read(ref writes) == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), Ct);
        }

        var part = Path.Combine(Backups, "tokama-2027-01-20.db.tmp");
        var copying = Task.Run(() => new DatabaseCopies(Root).WriteNightly(_day), Ct);
        var seen = new HashSet<UnixFileMode>();
        while (!copying.IsCompleted)
        {
            try
            {
                seen.Add(File.GetUnixFileMode(part));
            }
            catch (FileNotFoundException)
            {
                // Not there yet, or renamed.
            }
            catch (DirectoryNotFoundException)
            {
                // The folder is not there yet.
            }
        }

        await copying;
        Assert.Equal([_ownerFile], seen);
        await stop.CancelAsync();
        await writer; // a write that failed throws here

        var copy = DatabaseFile.ConnectionString(Path.Combine(Backups, "tokama-2027-01-20.db"), pooling: false);
        Assert.Equal("ok", await ScalarAsync(copy, "PRAGMA integrity_check"));
        // The long read is over: the next checkpoint takes in all of the -wal and empties it.
        Assert.Equal(0L, await ScalarAsync(db.ConnectionString, "PRAGMA wal_checkpoint(TRUNCATE)"));
        Assert.Equal(0, new FileInfo(Path.Combine(Root, "tokama.db-wal")).Length);
    }

    [Theory]
    [InlineData(typeof(SmallContext.Good), 3)]
    [InlineData(typeof(SmallContext.Bad), 4)]
    public async Task An_update_that_works_leaves_three_copies_from_updates_and_a_failed_one_removes_none(Type next, int left)
    {
        var root = Directory.CreateTempSubdirectory("tokama-copies-").FullName;
        try
        {
            var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 3, 4, 5, TimeSpan.Zero));
            DatabaseFile File_(Type? extra) => new(
                root, c => SmallContext.Open(c, extra), AppVersion.Parse("1.5.0")!, time, NullLogger<DatabaseFile>.Instance);
            await File_(null).PrepareAsync(Ct);
            var backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName;
            string[] old = [.. Enumerable.Range(1, 4).Select(d => $"before-1.4.{d}-from-1.4.0-2027010{d}-000000.db")];
            string[] nightly = [.. Enumerable.Range(10, 7).Select(d => $"tokama-2027-01-{d}.db")];
            foreach (var name in old.Concat(nightly))
            {
                await File.WriteAllTextAsync(Path.Combine(backups, name), "", Ct);
            }

            await Record.ExceptionAsync(() => File_(next).PrepareAsync(Ct));

            var names = Directory.GetFiles(backups).Select(f => Path.GetFileName(f)).ToList();
            Assert.Equal(left, names.Count(n => n.StartsWith("before-", StringComparison.Ordinal)));
            Assert.Equal(7, names.Count(n => n.StartsWith("tokama-", StringComparison.Ordinal)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Ct);
    }
}
