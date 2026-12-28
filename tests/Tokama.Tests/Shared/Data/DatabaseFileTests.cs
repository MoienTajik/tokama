using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Shared.Versioning;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;

#pragma warning disable CA2100 // The SQL of these tests is written here.

namespace Tokama.Tests.Shared.Data;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class DatabaseFileTests : IDisposable
{
    private const string _goBack =
        "Nothing was changed. To go back, set the image line in compose.yaml back to the version you had before, then run  docker compose up -d";

    private const string _restore =
        "To put a copy back, run  docker compose stop  and then  docker compose run --rm tokama restore  "
        + "in the folder that holds compose.yaml. The second command lists your copies.";

    private const string _inUse = "tokama.db is in use by another program. Close that program and start Tokama again.";

    private const string _files = "Tokama can't use the files of its database. Check the data folder and the owner of its files.";

    private const UnixFileMode _ownerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode _ownerFolder = _ownerFile | UnixFileMode.UserExecute;
    private const UnixFileMode _usualFile = _ownerFile | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly string _root = Directory.CreateTempSubdirectory("tokama-start-").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero));
    private readonly CapturingLoggerProvider _logs = new();
    private readonly LoggerFactory _loggers;

    public DatabaseFileTests() => _loggers = new LoggerFactory([_logs]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Live => Path.Combine(_root, "tokama.db");

    public void Dispose()
    {
        _loggers.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task A_new_folder_gets_a_database_and_no_copy()
    {
        Assert.Equal(DatabaseState.Missing, await File_().StateAsync(Ct));
        Assert.Empty(Names());

        Assert.Null(await File_().PrepareAsync(Ct));

        Assert.Equal(["tokama.db"], Names());
        Assert.Equal(2L, await ScalarAsync("PRAGMA auto_vacuum"));
        Assert.Equal("wal", await ScalarAsync("PRAGMA journal_mode"));
        Assert.Equal(1L, await ScalarAsync("PRAGMA foreign_keys"));
        Assert.Equal(2L, await ScalarAsync("PRAGMA synchronous")); // full
        Assert.Equal("1.5.0", await ScalarAsync("SELECT running_version FROM updates"));
        Assert.Equal(DatabaseState.Current, await File_().StateAsync(Ct));

        Assert.Null(await File_().PrepareAsync(Ct));
        Assert.Equal(["tokama.db"], Names());
    }

    [Fact]
    public async Task An_update_keeps_the_old_file_as_a_copy()
    {
        await File_().PrepareAsync(Ct);
        await ScalarAsync("INSERT INTO __EFMigrationsLock VALUES (1, 'stale')");
        Assert.Equal(DatabaseState.Pending, await File_(typeof(SmallContext.Good)).StateAsync(Ct));
        Assert.Equal(["tokama.db"], Names());

        var name = await File_(typeof(SmallContext.Good), "1.5.1").PrepareAsync(Ct);

        // No worker ever ran: the start of 1.5.0 wrote its own version.
        Assert.Equal("before-1.5.1-from-1.5.0-20270102-030405.db", name);
        Assert.Equal(["backups", "backups/" + name, "tokama.db"], Names());
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM good"));
        Assert.Equal("1.5.0>1.5.1", await ScalarAsync("SELECT previous_version || '>' || running_version FROM updates"));
        Assert.Equal(2L, await ScalarAsync("PRAGMA auto_vacuum"));
        Assert.Equal("wal", await ScalarAsync("PRAGMA journal_mode"));
        Assert.Equal(3L, await ScalarAsync("INSERT INTO feeds (name) VALUES ('c') RETURNING id"));

        var copy = Path.Combine(_root, "backups", name!);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'good'", copy));
        Assert.Equal("1.5.0", await ScalarAsync("SELECT running_version FROM updates", copy));
    }

    [Theory]
    [InlineData(typeof(SmallContext.Bad), "SqliteException, SQLite code 1,")]
    [InlineData(typeof(SmallContext.BadHalfway), "SqliteException, SQLite code 1,")]
    [InlineData(typeof(SmallContext.BadReferences), "InvalidOperationException, SQLite code 0,")]
    public async Task A_failed_update_changes_nothing_and_leaves_nothing(Type bad, string logged)
    {
        await File_().PrepareAsync(Ct);
        var before = await File.ReadAllBytesAsync(Live, Ct);

        for (var i = 0; i < 3; i++)
        {
            var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(bad, "1.5.1").PrepareAsync(Ct));
            Assert.Equal($"The update of the database failed. {_goBack}", e.Message);
            Assert.Equal(e.Message, e.ToString());
            Assert.Null(e.InnerException);
            Assert.Equal(["tokama.db"], Names());
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        var log = string.Join('\n', _logs.Lines);
        Assert.Contains(logged, log, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", log, StringComparison.Ordinal);
        Assert.DoesNotContain(_root, log, StringComparison.Ordinal);
        Assert.Null(await File_().PrepareAsync(Ct));
    }

    [Fact]
    public async Task A_newer_database_a_full_disk_and_a_reader_stop_the_start()
    {
        await File_().PrepareAsync(Ct);

        var full = await Assert.ThrowsAsync<DatabaseStartException>(
            () => File_(typeof(SmallContext.Good), free: _ => 1000).PrepareAsync(Ct));
        Assert.Equal($"The update needs 64 MB of free space in the data folder. {_goBack}", full.Message);

        await using (var other = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false)))
        {
            await other.OpenAsync(Ct);
            await using var read = other.CreateCommand();
            read.CommandText = "SELECT count(*) FROM feeds";
            await read.ExecuteScalarAsync(Ct);
            var used = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(typeof(SmallContext.Good)).PrepareAsync(Ct));
            Assert.Equal($"{_inUse} {_goBack}", used.Message);
            Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'good'"));
        }

        await File_(typeof(SmallContext.Good)).PrepareAsync(Ct);
        await ScalarAsync("INSERT INTO __EFMigrationsHistory VALUES ('30000101000000_secret_name', '10.0.0')");
        Assert.Equal(DatabaseState.Unknown, await File_().StateAsync(Ct));
        var newer = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().PrepareAsync(Ct));
        Assert.Equal(
            "This database was changed by a newer Tokama. Set the image line in compose.yaml to that version and start it "
            + $"again, or put back the copy made before the update: its name starts with before-. {_restore}",
            newer.Message);
        Assert.DoesNotContain("secret_name", string.Join('\n', _logs.Lines), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_program_that_writes_during_the_update_stops_it(bool staysOpen)
    {
        await File_().PrepareAsync(Ct);
        using var other = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false));
        var file = new DatabaseFile(
            _root,
            connectionString =>
            {
                // While the new file is being migrated: after the copy, before the rename.
                if (File.Exists(Live + ".new"))
                {
                    other.Open();
                    using var write = other.CreateCommand();
                    write.CommandText = "INSERT INTO feeds (name) VALUES (zeroblob(100000))";
                    write.ExecuteNonQuery();
                    if (!staysOpen)
                    {
                        other.Close();
                    }
                }

                return SmallContext.Open(connectionString, typeof(SmallContext.Good));
            },
            AppVersion.Parse("1.5.0")!,
            _time,
            _loggers.CreateLogger<DatabaseFile>());

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => file.PrepareAsync(Ct));

        Assert.Equal($"{_inUse} {_goBack}", e.Message);
        other.Close();
        Assert.Equal(2L, await ScalarAsync("SELECT count(*) FROM feeds"));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'good'"));
        Assert.Equal("ok", await ScalarAsync("PRAGMA integrity_check"));
        Assert.Equal(["backups", "tokama.db"], Names());
    }

    [Fact]
    public async Task A_file_that_is_not_a_database_and_a_lone_wal_stop_the_start()
    {
        await File.WriteAllTextAsync(Live, new string('x', 5000), Ct);
        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().PrepareAsync(Ct));
        Assert.Equal($"tokama.db can't be read (SQLite code 26). {_restore}", e.Message);
        var state = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().StateAsync(Ct));
        Assert.Equal(e.Message, state.Message);

        File.Move(Live, Live + "-wal");
        var lone = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().PrepareAsync(Ct));
        Assert.Equal($"tokama.db is missing but tokama.db-wal is there. {_restore}", lone.Message);
        Assert.Equal(["tokama.db-wal"], Names());
    }

    // A journal of the database that was there would be written into a new one of the same name.
    [Fact]
    public async Task A_missing_database_with_a_journal_left_stops_the_start_and_keeps_the_journal()
    {
        await File_().PrepareAsync(Ct);
        await KilledWrite.LeaveAsync(Live, "UPDATE feeds SET name = 'half';");
        File.Delete(Live);
        var journal = await File.ReadAllBytesAsync(Live + "-journal", Ct);

        var refused = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().PrepareAsync(Ct));

        Assert.Equal($"tokama.db is missing but tokama.db-journal is there. {_restore}", refused.Message);
        Assert.False(File.Exists(Live));
        Assert.Equal(journal, await File.ReadAllBytesAsync(Live + "-journal", Ct));
    }

    [Fact]
    public async Task An_update_first_rolls_back_a_write_that_was_killed()
    {
        await File_().PrepareAsync(Ct);
        await KilledWrite.LeaveAsync(Live, "UPDATE feeds SET name = 'half';");

        var copy = await File_(typeof(SmallContext.Good), "1.5.1").PrepareAsync(Ct);

        foreach (var file in new[] { Live, Path.Combine(_root, "backups", copy!) })
        {
            Assert.Equal("ok", await ScalarAsync("PRAGMA integrity_check", file));
            Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'half'", file));
            Assert.Equal("a", await ScalarAsync("SELECT name FROM feeds", file));
        }

        Assert.False(File.Exists(Live + "-journal"));
    }

    [Theory]
    [InlineData("'1.4.2'", "1.4.2")]
    [InlineData("'../../x'", "unknown")]
    [InlineData("NULL", "unknown")]
    public async Task The_copy_is_named_after_the_version_before_only_when_it_is_one(string stored, string named)
    {
        await File_().PrepareAsync(Ct);
        await ScalarAsync($"UPDATE updates SET running_version = {stored}");
        Directory.CreateDirectory(Path.Combine(_root, "backups"));
        foreach (var end in (string[])["", "-journal", "-wal", "-shm"])
        {
            await File.WriteAllTextAsync(Path.Combine(_root, "backups", "half.db.tmp" + end), "x", Ct);
        }
        await File.WriteAllTextAsync(Live + ".new", "half", Ct);
        await File.WriteAllTextAsync(Live + ".new-wal", "half", Ct);

        // A build that nobody released writes no version.
        var name = await File_(typeof(SmallContext.Good), "0.0.0").PrepareAsync(Ct);

        Assert.Equal($"before-0.0.0-from-{named}-20270102-030405.db", name);
        Assert.Equal(["backups", "backups/" + name, "tokama.db"], Names());
        Assert.Equal(1L, await ScalarAsync("SELECT previous_version IS NULL FROM updates"));
    }

    [Fact]
    public async Task Only_the_app_user_reads_the_files_from_the_first_moment()
    {
        File.SetUnixFileMode(_root, _ownerFolder | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        var seen = new List<UnixFileMode>();
        DatabaseFile Watched(Type? next) => new(
            _root,
            connectionString =>
            {
                if (File.Exists(Live + ".new"))
                {
                    seen.Add(File.GetUnixFileMode(Live + ".new"));
                }

                return SmallContext.Open(connectionString, next);
            },
            AppVersion.Parse("1.5.0")!,
            _time,
            _loggers.CreateLogger<DatabaseFile>());

        using (DataFolderLock.Take(_root))
        {
            Assert.Equal(_ownerFile, File.GetUnixFileMode(Path.Combine(_root, "tokama.lock")));
        }

        await Watched(null).PrepareAsync(Ct);
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Live));

        // A copy gets its own rights, not those of the file it copies.
        File.SetUnixFileMode(Live, _usualFile);
        var name = await Watched(typeof(SmallContext.Good)).PrepareAsync(Ct);

        // .new as it was when the migration of the new database, and of the update, opened it.
        Assert.Equal([_ownerFile, _ownerFile], seen);
        Assert.Equal(_ownerFolder, File.GetUnixFileMode(Path.Combine(_root, "backups")));
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Path.Combine(_root, "backups", name!)));
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Live));
        await using var open = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false));
        await open.OpenAsync(Ct);
        await using var write = open.CreateCommand();
        write.CommandText = "INSERT INTO feeds (name) VALUES ('c')";
        await write.ExecuteNonQueryAsync(Ct);
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Live + "-wal"));
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Live + "-shm"));
    }

    [Fact]
    public async Task A_copy_that_cannot_be_written_changes_nothing()
    {
        await File_().PrepareAsync(Ct);
        await File.WriteAllTextAsync(Path.Combine(_root, "backups"), "a file, not a folder", Ct);
        var before = await File.ReadAllBytesAsync(Live, Ct);

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(typeof(SmallContext.Good)).PrepareAsync(Ct));

        Assert.Equal($"The update of the database failed. {_goBack}", e.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        Assert.Equal(["backups", "tokama.db"], Names());
    }

    [Fact]
    public async Task A_new_file_that_cannot_take_its_place_leaves_no_copy()
    {
        await File_().PrepareAsync(Ct);
        var before = await File.ReadAllBytesAsync(Live, Ct);

        // Naming the copy reads the clock: at that moment the new file goes away, so its rename fails after the copy.
        var file = new DatabaseFile(
            _root,
            connectionString => SmallContext.Open(connectionString, typeof(SmallContext.Good)),
            AppVersion.Parse("1.5.0")!,
            new BeforeRename(() => File.Delete(Live + ".new")),
            _loggers.CreateLogger<DatabaseFile>());

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => file.PrepareAsync(Ct));

        Assert.Equal($"The update of the database failed. {_goBack}", e.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        Assert.Equal(["backups", "tokama.db"], Names());
    }

    [Fact]
    public async Task A_copy_that_is_there_already_is_kept()
    {
        await File_().PrepareAsync(Ct);
        var name = await File_(typeof(SmallContext.Good)).PrepareAsync(Ct);
        var copy = Path.Combine(_root, "backups", name!);
        var kept = await File.ReadAllBytesAsync(copy, Ct);

        // The copy put back, and the same update in the same second: it wants the same name.
        File.Copy(copy, Live, overwrite: true);
        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(typeof(SmallContext.Good)).PrepareAsync(Ct));

        Assert.Equal($"The update of the database failed. {_goBack}", e.Message);
        Assert.Equal(kept, await File.ReadAllBytesAsync(copy, Ct));
        Assert.Equal(["backups", "backups/" + name, "tokama.db"], Names());
    }

    [Fact]
    public async Task A_disk_that_fills_during_an_update_is_named()
    {
        await File_().PrepareAsync(Ct);

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(typeof(SmallContext.Full)).PrepareAsync(Ct));

        Assert.Equal($"The disk is full. {_goBack}", e.Message);
        Assert.Equal(["tokama.db"], Names());
    }

    [Fact]
    public async Task A_disk_that_is_full_when_the_file_is_read_is_named()
    {
        await File_().PrepareAsync(Ct);
        var file = new DatabaseFile(
            _root, _ => throw new SqliteException("no space", 13), AppVersion.Parse("1.5.0")!, _time,
            _loggers.CreateLogger<DatabaseFile>());

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => file.StateAsync(Ct));

        Assert.Equal("The disk is full. Free some space and start again.", e.Message);
    }

    [Fact]
    public async Task A_disk_that_fills_while_the_database_is_made_is_named()
    {
        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => File_(typeof(SmallContext.Full)).PrepareAsync(Ct));

        Assert.Equal("The disk is full, so no database was made. Free some space and start again.", e.Message);
        Assert.Empty(Names());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_disk_without_WAL_is_refused(bool thereAlready)
    {
        if (thereAlready)
        {
            await File_().PrepareAsync(Ct);
        }

        // A database in memory can't use WAL either.
        var file = new DatabaseFile(
            _root,
            _ => SmallContext.Open("Data Source=:memory:"),
            AppVersion.Parse("1.5.0")!,
            _time,
            _loggers.CreateLogger<DatabaseFile>());

        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => file.PrepareAsync(Ct));

        Assert.Equal("The data folder must be on a local disk: SQLite can't use WAL there.", e.Message);
        Assert.Equal(thereAlready ? ["tokama.db"] : Array.Empty<string>(), Names());
    }

    [Fact]
    public async Task A_file_that_cannot_be_written_is_not_called_damaged()
    {
        await File_().PrepareAsync(Ct);
        File.SetUnixFileMode(Live, UnixFileMode.UserRead);

        var start = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().PrepareAsync(Ct));
        var state = await Assert.ThrowsAsync<DatabaseStartException>(() => File_().StateAsync(Ct));

        Assert.Equal(_files, start.Message);
        Assert.Equal(_files, state.Message);
        File.SetUnixFileMode(Live, _ownerFile);
    }

    [Fact]
    public async Task A_locked_file_is_not_called_damaged()
    {
        await File_().PrepareAsync(Ct);
        await using var other = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false));
        await other.OpenAsync(Ct);
        await using var hold = other.CreateCommand();
        hold.CommandText = "PRAGMA locking_mode = EXCLUSIVE; INSERT INTO feeds (name) VALUES ('c');";
        await hold.ExecuteNonQueryAsync(Ct);

        // The app waits 30 seconds for a lock; one is enough here.
        var file = new DatabaseFile(
            _root,
            connectionString => SmallContext.Open(new SqliteConnectionStringBuilder(connectionString) { DefaultTimeout = 1 }.ToString()),
            AppVersion.Parse("1.5.0")!,
            _time,
            _loggers.CreateLogger<DatabaseFile>());

        // On Linux it is SQLite that meets the lock, on a Mac the file system before it.
        using var expected = NoLockedDatabase.Expected();
        var e = await Assert.ThrowsAsync<DatabaseStartException>(() => file.PrepareAsync(Ct));

        Assert.Equal(_inUse, e.Message);
    }

    [Fact]
    public async Task Eight_writers_that_read_first_all_finish_and_lose_nothing()
    {
        await File_().PrepareAsync(Ct);
        await ScalarAsync("CREATE TABLE n (x INTEGER); INSERT INTO n VALUES (0)");

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            async () =>
            {
                for (var i = 0; i < 50; i++)
                {
                    await using var db = SmallContext.Open(DatabaseFile.ConnectionString(Live));
                    await using var transaction = await db.Database.BeginTransactionAsync(Ct);
                    var x = (await db.Database.SqlQueryRaw<long>("SELECT x AS \"Value\" FROM n").ToListAsync(Ct))[0];
                    await db.Database.ExecuteSqlAsync($"UPDATE n SET x = {x + 1}", Ct);
                    await transaction.CommitAsync(Ct);
                }
            },
            Ct)));

        Assert.Equal(400L, await ScalarAsync("SELECT x FROM n"));
    }

    [Fact]
    public void One_lock_per_folder()
    {
        using (DataFolderLock.Take(_root))
        {
            var e = Assert.Throws<DatabaseStartException>(() => DataFolderLock.Take(_root));
            Assert.Equal("Another Tokama is using this data folder. Stop it first.", e.Message);

            // Another process sees it too.
            var start = new ProcessStartInfo("/usr/bin/python3") { RedirectStandardOutput = true };
            start.ArgumentList.Add("-I");
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(
                "import fcntl,sys\nf=open(sys.argv[1],'r+')\ntry:\n fcntl.flock(f,fcntl.LOCK_EX|fcntl.LOCK_NB); print('free')\nexcept OSError: print('held')");
            start.ArgumentList.Add(Path.Combine(_root, "tokama.lock"));
            using var other = Process.Start(start)!;
            Assert.Equal("held", other.StandardOutput.ReadToEnd().Trim());
        }

        DataFolderLock.Take(_root).Dispose();
    }

    [Fact]
    public void A_lock_file_that_cannot_be_opened_is_not_another_Tokama()
    {
        Directory.CreateDirectory(Path.Combine(_root, "tokama.lock"));

        var e = Assert.Throws<DatabaseStartException>(() => DataFolderLock.Take(_root));

        Assert.StartsWith("Tokama can't open tokama.lock", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_full_database_file_fails_the_write_and_nothing_else()
    {
        await File_().PrepareAsync(Ct);
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE t (x BLOB); PRAGMA max_page_count = 1;";
        await command.ExecuteNonQueryAsync(Ct);

        command.CommandText = "INSERT INTO t VALUES (zeroblob(9000000))";
        var e = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(13, e.SqliteErrorCode);
        command.CommandText = "SELECT count(*) FROM t";
        Assert.Equal(0L, await command.ExecuteScalarAsync(Ct));
    }

    private DatabaseFile File_(Type? next = null, string version = "1.5.0", Func<string, long>? free = null) => new(
        _root,
        connectionString => SmallContext.Open(connectionString, next),
        AppVersion.Parse(version)!,
        _time,
        _loggers.CreateLogger<DatabaseFile>(),
        free);

    private async Task<object?> ScalarAsync(string sql, string? path = null)
    {
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(path ?? Live, pooling: false));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Ct);
    }

    private string[] Names() =>
    [
        .. Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_root, f))
            .Order(StringComparer.Ordinal),
    ];

    private sealed class BeforeRename(Action action) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            action();
            return new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
        }
    }
}
