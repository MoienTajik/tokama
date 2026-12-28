using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

#pragma warning disable CA2100 // The SQL of these tests is written here.

namespace Tokama.Tests.Shared.Data;

/// <summary><c>tokama restore</c>. A database is told apart by the name of the one feed that the test writes into it.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class DatabaseRestoreTests(TestDb db) : IClassFixture<TestDb>
{
    private const UnixFileMode _ownerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const string _notADatabase =
        "This isn't a Tokama database, or the file is damaged. Nothing was changed. Try another copy.";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 20, 9, 15, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => TestDataFolder.For(db.ConnectionString);

    private string Live => Path.Combine(Root, "tokama.db");

    private string Backups => Path.Combine(Root, "backups");

    // The messages of a start send people here in these three states, so the program itself runs.
    [Theory]
    [InlineData("can't be read")]
    [InlineData("newer")]
    [InlineData("missing")]
    [InlineData("missing, with a journal")]
    public async Task The_program_lists_and_puts_back_when_the_app_cannot_start(string state)
    {
        await SetFeedAsync("then");
        var name = Night(20);
        await SetFeedAsync("now");
        switch (state)
        {
            case "can't be read":
                await File.WriteAllTextAsync(Live, "not a database", Ct);
                break;
            case "newer":
                await ExecuteAsync(Live, "INSERT INTO __EFMigrationsHistory VALUES ('99990101000000_Later', '10.0.0')");
                break;
            case "missing, with a journal":
                File.Delete(Live);
                await File.WriteAllTextAsync(Live + "-journal", "left behind", Ct);
                break;
            default:
                File.Delete(Live);
                await File.WriteAllTextAsync(Live + "-wal", "left behind", Ct);
                await File.WriteAllTextAsync(Live + "-shm", "left behind", Ct);
                break;
        }

        var listed = await RunAsync("restore");
        Assert.Equal((0, ""), (listed.ExitCode, listed.Error));
        Assert.Contains($"  docker compose run --rm tokama restore {name}", listed.Output, StringComparison.Ordinal);

        var done = await RunAsync("restore", name);

        Assert.Equal((0, ""), (done.ExitCode, done.Error));
        var lines = done.Output.TrimEnd().Split('\n');
        Assert.Equal("Every browser and extension is signed out. After the start, sign in with the password you had on the day of the copy.", lines[^2]);
        Assert.Equal($"Put back: {name}", lines[0]);
        Assert.Equal("Start Tokama:  docker compose up -d", lines[^1]);
        Assert.False(File.Exists(Live + "-wal") || File.Exists(Live + "-shm") || File.Exists(Live + "-journal") || File.Exists(Live + ".new"));
        Assert.Equal(_ownerFile, File.GetUnixFileMode(Live));
        Assert.Equal("then", await FeedAsync(Live));
        var replaced = Directory.GetFiles(Backups, "replaced-*.db");
        if (state.StartsWith("missing", StringComparison.Ordinal))
        {
            Assert.Equal(3, lines.Length);
            Assert.Empty(replaced);
        }
        else
        {
            var kept = Path.GetFileName(Assert.Single(replaced));
            Assert.Equal(
                state == "newer"
                    ? $"What was there before is kept for 7 days as {kept}, so you can undo this."
                    : $"What was there before was damaged. It is kept for 7 days as {kept}, but it can't be put back.",
                lines[1]);
        }

        using var host = TestHosts.BuildWithAllWorkers(db.ConnectionString);
        await host.StartAsync(Ct);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task The_program_takes_a_copy_from_standard_input()
    {
        await SetFeedAsync("then");
        var copy = await File.ReadAllBytesAsync(Path.Combine(Backups, Night(20)), Ct);
        await SetFeedAsync("now");

        var done = await RunAsync(["restore", "-"], copy);

        Assert.Equal((0, ""), (done.ExitCode, done.Error));
        Assert.StartsWith("Put back: your file.\n", done.Output, StringComparison.Ordinal);
        Assert.Equal("then", await FeedAsync(Live));
        Assert.Equal(["replac", "tokama"], Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)[..6]).Order(StringComparer.Ordinal));
    }

    // The move to a new machine: the program, a file on standard input, and a data folder with nothing in it.
    [Fact]
    public async Task The_program_puts_a_copy_into_an_empty_data_folder()
    {
        await SetFeedAsync("then");
        var copy = await File.ReadAllBytesAsync(Path.Combine(Backups, Night(20)), Ct);
        var empty = Directory.CreateTempSubdirectory("tokama-restore-").FullName;
        try
        {
            var done = await RunAsync(["restore", "-"], copy, empty);

            Assert.Equal((0, ""), (done.ExitCode, done.Error));
            Assert.Equal(
                "Put back: your file.\nEvery browser and extension is signed out. After the start, sign in with the password you had on the day of the copy.\nStart Tokama:  docker compose up -d",
                done.Output.TrimEnd());
            // A new machine: nothing that the command made is open to others.
            const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            Assert.All(Directory.GetFileSystemEntries(empty), path => Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(path) & others));
            var live = Path.Combine(empty, "tokama.db");
            Assert.Equal(_ownerFile, File.GetUnixFileMode(live));
            Assert.Equal("then", await FeedAsync(live));
            using var host = TestHosts.BuildWithAllWorkers(DatabaseFile.ConnectionString(live));
            await host.StartAsync(Ct);
            await host.StopAsync(Ct);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(empty, recursive: true);
        }
    }

    // A copy from before an update can be in WAL mode, and the command writes to it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_in_WAL_mode_is_put_back_and_leaves_nothing_beside_it(bool byName)
    {
        const string name = "before-1.5.0-from-1.4.2-20270110-091500.db";
        const string stamp = "SELECT session_stamp FROM account";
        await SetFeedAsync("then");
        var path = Path.Combine(Backups, name);
        File.Move(Path.Combine(Backups, Night(20)), path);
        await ExecuteAsync(path, "PRAGMA journal_mode = WAL");
        Assert.Equal("wal", await ScalarAsync(path, "PRAGMA journal_mode"));
        var then = await ScalarAsync(path, stamp);
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        await SetFeedAsync("now");

        Restore().Restore(byName ? name : "-", () => new MemoryStream(bytes));

        Assert.Equal(["tokama.db"], Directory.GetFiles(Root, "tokama.db*").Select(f => Path.GetFileName(f)));
        Assert.Equal("then", await FeedAsync(Live));
        Assert.NotEqual(then, await ScalarAsync(Live, stamp));
    }

    // With restart: unless-stopped a Tokama that fails keeps coming back, and holds the lock for a moment each time.
    [Fact]
    public async Task While_the_folder_is_locked_the_list_works_and_nothing_is_put_back()
    {
        await SetFeedAsync("then");
        var name = Night(20);
        await SetFeedAsync("now");
        var before = await File.ReadAllBytesAsync(Live, Ct);
        using var running = DataFolderLock.Take(Root);

        var listed = await RunAsync("restore");
        var refused = await RunAsync("restore", name);

        Assert.Equal(0, listed.ExitCode);
        Assert.Contains(name, listed.Output, StringComparison.Ordinal);
        Assert.Equal(1, refused.ExitCode);
        Assert.Equal("Tokama is running, so nothing was changed. Stop it, then run this again:  docker compose stop", refused.Error.TrimEnd());
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        Assert.Equal([name], Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)));
    }

    [Fact]
    public void The_list_says_each_copy_with_its_size_and_kind()
    {
        Assert.Equal(
            "There are no copies in Tokama's data folder. If you kept one somewhere else, put it back with:  docker compose run --rm -T tokama restore - < your-copy.db",
            Restore().List());
        Directory.CreateDirectory(Backups);
        foreach (var (name, megabytes) in new[]
        {
            ("tokama-2027-01-19.db", 2), ("tokama-2027-01-20.db", 82), ("before-1.5.0-from-1.4.2-20270110-091500.db", 80),
            ("replaced-20270120-091500.db", 1), ("replaced-20270119-091500.db", 1), ("replaced-20270119-091500.db-wal", 1), ("replaced-20270118-091500.db", 1), ("replaced-20270118-091500.db-journal", 1),
            ("notes.db", 1),
        })
        {
            using var file = File.Create(Path.Combine(Backups, name));
            file.SetLength(megabytes * 1024 * 1024);
        }

        Assert.Equal(
            """
            Copies you can put back, the newest first:

              tokama-2027-01-20.db                          82 MB   nightly
              tokama-2027-01-19.db                          2 MB    nightly
              before-1.5.0-from-1.4.2-20270110-091500.db    80 MB   before the update to 1.5.0
              replaced-20270120-091500.db                   1 MB    replaced by a restore

            To put one back, stop Tokama and run this again with the name at the end:
              docker compose stop
              docker compose run --rm tokama restore tokama-2027-01-20.db
            """.ReplaceLineEndings("\n"),
            Restore().List());
    }

    // The copy of the day before "sign out everywhere" must not bring those sessions back.
    [Fact]
    public async Task A_copy_brings_back_the_password_and_no_session()
    {
        const string account = "SELECT password_hash || ' ' || session_stamp FROM account";
        await ExecuteAsync(Live, "INSERT INTO extension_tokens (token_hash, session_stamp, created_at) SELECT x'01', session_stamp, 0 FROM account");
        var then = ((string)(await ScalarAsync(Live, account))!).Split(' ');
        var name = Night(20);

        Restore().Restore(name, NoInput);

        var now = ((string)(await ScalarAsync(Live, account))!).Split(' ');
        Assert.Equal(then[0], now[0]);
        Assert.NotEqual(then[1], now[1]);
        Assert.Equal(0L, await ScalarAsync(Live, "SELECT count(*) FROM extension_tokens t JOIN account a ON a.session_stamp = t.session_stamp"));
        Assert.False(File.Exists(Live + "-wal") || File.Exists(Live + "-shm"));
    }

    // A file from outside is written to once. Tokama has tables and indexes only, so anything else is refused.
    [Theory]
    [InlineData("CREATE TRIGGER planted AFTER UPDATE ON account BEGIN DELETE FROM feeds; END")]
    [InlineData("CREATE VIEW planted AS SELECT 1")]
    // SQLite runs this one too, whatever its type column says.
    [InlineData("CREATE TRIGGER planted AFTER UPDATE ON account BEGIN DELETE FROM feeds; END; "
        + "PRAGMA writable_schema = ON; UPDATE sqlite_master SET type = 'TRIGGER' WHERE name = 'planted'")]
    public async Task A_file_with_a_trigger_or_a_view_is_refused(string planted)
    {
        var path = Path.Combine(Backups, Night(20));
        await ExecuteAsync(path, planted);
        var file = await File.ReadAllBytesAsync(path, Ct);
        var before = await File.ReadAllBytesAsync(Live, Ct);

        var refused = Assert.Throws<DatabaseStartException>(() => Restore().Restore("-", () => new MemoryStream(file)));

        Assert.Equal(_notADatabase, refused.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
    }

    // A foreign key is part of its table, so such a file is taken: the new stamp must not travel along it.
    [Fact]
    public async Task A_foreign_key_in_a_copy_does_not_carry_the_new_stamp_to_an_extension()
    {
        var name = Night(20);
        var path = Path.Combine(Backups, name);
        await ExecuteAsync(path, """
            DROP TABLE extension_tokens;
            CREATE UNIQUE INDEX planted ON account (session_stamp);
            CREATE TABLE extension_tokens (session_stamp TEXT REFERENCES account (session_stamp) ON UPDATE CASCADE);
            INSERT INTO extension_tokens SELECT session_stamp FROM account;
            """);

        Restore().Restore(name, NoInput);

        Assert.Equal(1L, await ScalarAsync(Live, "SELECT count(*) FROM extension_tokens"));
        Assert.Equal(0L, await ScalarAsync(Live, "SELECT count(*) FROM extension_tokens t JOIN account a ON a.session_stamp = t.session_stamp"));
    }

    [Fact]
    public async Task A_copy_without_a_password_says_that_the_next_visitor_sets_one()
    {
        var name = Night(20);
        await ExecuteAsync(Path.Combine(Backups, name), "UPDATE account SET password_hash = NULL, session_stamp = NULL");

        var said = Restore().Restore(name, NoInput);

        Assert.Contains(
            "\nThis copy has no password. After the start, open Tokama at once and choose one: whoever opens it first sets it.\n",
            said, StringComparison.Ordinal);
        Assert.DoesNotContain("signed out", said, StringComparison.Ordinal);
    }

    // Left by a restore that was killed while it wrote into the file it had taken in.
    [Fact]
    public async Task A_journal_left_beside_the_file_of_an_earlier_restore_does_not_refuse_the_next()
    {
        await SetFeedAsync("then");
        var name = Night(20);
        File.Copy(Path.Combine(Backups, name), Live + ".new");
        await KilledWrite.LeaveAsync(Live + ".new", "UPDATE feeds SET url = 'half';");

        Restore().Restore(name, NoInput);

        Assert.Equal("then", await FeedAsync(Live));
        Assert.Empty(Directory.GetFiles(Root, "tokama.db.new*"));
    }

    // The room is for the copy and for keeping what is there.
    [Fact]
    public async Task There_must_be_room_for_what_is_there_too()
    {
        var name = Night(20);
        var copy = new FileInfo(Path.Combine(Backups, name)).Length;
        var live = new FileInfo(Live).Length;
        var before = await File.ReadAllBytesAsync(Live, Ct);

        var refused = Assert.Throws<DatabaseStartException>(
            () => Restore(_ => (64L * 1024 * 1024) + copy + live - 1).Restore(name, NoInput));

        Assert.StartsWith("Not enough room, so nothing was changed.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
    }

    // The log is kept before the database is: when that fails, what was written of the copy goes too.
    [Fact]
    public async Task When_what_is_there_cannot_be_kept_nothing_changes()
    {
        var name = Night(20);
        var before = await File.ReadAllBytesAsync(Live, Ct);
        await File.WriteAllTextAsync(Live + "-wal", "a log", Ct);
        File.SetUnixFileMode(Live, UnixFileMode.None);
        DatabaseStartException refused;
        try
        {
            refused = Assert.Throws<DatabaseStartException>(() => Restore().Restore(name, NoInput));
        }
        finally
        {
            File.SetUnixFileMode(Live, _ownerFile);
        }

        Assert.Equal("Tokama can't use the files of its database. Check the data folder and the owner of its files.", refused.Message);
        Assert.Equal([name], Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)));
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        Assert.Equal("a log", await File.ReadAllTextAsync(Live + "-wal", Ct));
        Assert.Empty(Directory.GetFiles(Root, "tokama.db.new*"));
        File.Delete(Live + "-wal");
    }

    [Fact]
    public async Task One_copy_after_another_can_be_tried_and_what_was_there_first_put_back()
    {
        await SetFeedAsync("a");
        var a = Night(18);
        await SetFeedAsync("b");
        var b = Night(19);
        await SetFeedAsync("first");

        Restore().Restore(a, NoInput);
        var first = Assert.Single(Directory.GetFiles(Backups, "replaced-*"));
        // In the same second: a second name, not a refusal.
        Restore().Restore(b, NoInput);
        Assert.Equal("b", await FeedAsync(Live));
        Restore().Restore(Path.GetFileName(first), NoInput);

        Assert.Equal("first", await FeedAsync(Live));

        _time.Advance(TimeSpan.FromMinutes(1));
        Restore().Restore(a, NoInput);

        Assert.Equal(
            [
                "replaced-20270120-091500.db", "replaced-20270120-091501.db", "replaced-20270120-091502.db",
                "replaced-20270120-091600.db",
            ],
            Directory.GetFiles(Backups, "replaced-*").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }

    // As after a crash or a kill: the newest rows are in the -wal only. Beside another database it would damage that one.
    [Fact]
    public async Task A_log_that_was_left_behind_is_kept_with_what_was_there_and_does_not_reach_the_copy()
    {
        await SetFeedAsync("then");
        var name = Night(20);
        await using (var open = new SqliteConnection(DatabaseFile.ConnectionString(Live, pooling: false)))
        {
            await open.OpenAsync(Ct);
            await using var command = open.CreateCommand();
            command.CommandText = "PRAGMA wal_autocheckpoint = 0; UPDATE feeds SET url = 'only in the log'";
            await command.ExecuteNonQueryAsync(Ct);
            File.Copy(Live, Live + ".crash");
            File.Copy(Live + "-wal", Live + ".crash-wal");
        }

        File.Move(Live + ".crash", Live, overwrite: true);
        File.Move(Live + ".crash-wal", Live + "-wal", overwrite: true);

        var said = Restore().Restore(name, NoInput);

        Assert.Contains(", so you can undo this.\n", said, StringComparison.Ordinal);
        Assert.False(File.Exists(Live + "-wal"));
        Assert.Equal("ok", await ScalarAsync(Live, "PRAGMA integrity_check"));
        Assert.Equal("then", await FeedAsync(Live));
        var kept = Assert.Single(Directory.GetFiles(Backups, "replaced-*"));
        Assert.Equal(_ownerFile, File.GetUnixFileMode(kept));
        Assert.Equal("only in the log", await FeedAsync(kept));
    }

    // A write without WAL that a kill cut off leaves a journal that undoes it. Beside another database it undoes "it" there.
    [Fact]
    public async Task A_journal_of_a_write_that_was_killed_goes_with_what_was_there()
    {
        await SetFeedAsync("then");
        var name = Night(20);
        await SetFeedAsync("now");
        await KilledWrite.LeaveAsync(Live, "UPDATE feeds SET url = 'half';");

        var said = Restore().Restore(name, NoInput);

        Assert.Contains(", so you can undo this.\n", said, StringComparison.Ordinal);
        Assert.False(File.Exists(Live + "-journal"));
        Assert.Equal("ok", await ScalarAsync(Live, "PRAGMA integrity_check"));
        Assert.Equal("then", await FeedAsync(Live));
        var kept = Assert.Single(Directory.GetFiles(Backups, "replaced-*"));
        Assert.Equal("ok", await ScalarAsync(kept, "PRAGMA integrity_check"));
        Assert.Equal("now", await FeedAsync(kept));
    }

    [Theory]
    [InlineData("../tokama.db")]
    [InlineData("/etc/passwd")]
    [InlineData("tokama.db")]
    [InlineData("")]
    [InlineData("tokama-2027-01-01.db")]
    public void Only_a_name_of_the_list_is_taken(string name)
    {
        var listed = Night(20);

        var refused = Assert.Throws<DatabaseStartException>(() => Restore().Restore(name, NoInput));

        Assert.StartsWith(
            $"There is no copy with that name, so nothing was changed. Take a name from this list:\nCopies you can put back, the newest first:\n\n  {listed} ",
            refused.Message, StringComparison.Ordinal);
        Assert.EndsWith("nightly", refused.Message, StringComparison.Ordinal);
        Assert.Equal([listed], Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)));
    }

    [Fact]
    public async Task A_file_that_is_no_whole_database_changes_nothing()
    {
        var copy = await File.ReadAllBytesAsync(Path.Combine(Backups, Night(20)), Ct);
        // A sound database that is not Tokama's, although it has what the command writes to.
        var other = Path.Combine(Root, "other.db");
        await File.WriteAllBytesAsync(other, copy, Ct);
        await ExecuteAsync(other, "DROP TABLE __EFMigrationsHistory");
        var another = await File.ReadAllBytesAsync(other, Ct);
        Directory.Delete(Backups, recursive: true);
        var before = await File.ReadAllBytesAsync(Live, Ct);
        byte[][] files =
        [
            [], "not a database"u8.ToArray(), copy[..50], copy[..100], copy[..4096], copy[..(copy.Length / 2)], copy[..^1], another,
        ];

        foreach (var file in files)
        {
            var refused = Assert.Throws<DatabaseStartException>(() => Restore().Restore("-", () => new MemoryStream(file)));

            Assert.Equal(_notADatabase, refused.Message);
            Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
            Assert.Empty(Directory.GetFiles(Root, "tokama.db.new*"));
            Assert.False(Directory.Exists(Backups));
        }
    }

    [Fact]
    public async Task Too_little_room_or_a_disk_that_fills_changes_nothing()
    {
        var name = Night(20);
        var before = await File.ReadAllBytesAsync(Live, Ct);

        var small = Assert.Throws<DatabaseStartException>(() => Restore(_ => 0).Restore(name, NoInput));
        var filled = Assert.Throws<DatabaseStartException>(() => Restore().Restore("-", () => new FullDisk()));

        Assert.Matches(
            "^Not enough room, so nothing was changed\\. Putting this copy back needs [0-9]+ MB free on the disk that holds Tokama's data\\. Free some space and run this again\\.$",
            small.Message);
        Assert.Equal("The disk filled up while the file came in, so nothing was changed. Free some space and run this again.", filled.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(Live, Ct));
        Assert.Empty(Directory.GetFiles(Root, "tokama.db.new*"));
        Assert.Equal([name], Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)));
    }

    private static Stream NoInput() => Stream.Null;

    private DatabaseRestore Restore(Func<string, long>? free = null) => new(Root, new DatabaseCopies(Root, free), _time);

    private string Night(int day)
    {
        new DatabaseCopies(Root).WriteNightly(new DateOnly(2027, 1, day));
        return $"tokama-2027-01-{day}.db";
    }

    private async Task SetFeedAsync(string url)
    {
        await ExecuteAsync(Live, "DELETE FROM feeds");
        await ExecuteAsync(Live, $"INSERT INTO feeds (url, status, next_fetch_at, fetch_interval, consecutive_errors, created_at) VALUES ('{url}', 'active', 0, 1, 0, 0)");
    }

    private static async Task<object?> FeedAsync(string path) => await ScalarAsync(path, "SELECT url FROM feeds");

    private static async Task ExecuteAsync(string path, string sql) => await ScalarAsync(path, sql);

    private static async Task<object?> ScalarAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(path, pooling: false));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Ct);
    }

    private Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args) => RunAsync(args, []);

    /// <summary>The built program as a process of its own, in Production, which is how a container runs it.</summary>
    private async Task<(int ExitCode, string Output, string Error)> RunAsync(string[] args, byte[] input, string? folder = null)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Tokama.Web.dll"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["Shared__DataFolder"] = folder ?? Root;
        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            if (input.Length > 0)
            {
                await process.StandardInput.BaseStream.WriteAsync(input, limit.Token);
            }

            process.StandardInput.Close();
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

    /// <summary>A file that comes in while the disk fills up.</summary>
    private sealed class FullDisk : MemoryStream
    {
        public override void CopyTo(Stream destination, int bufferSize) => throw new IOException("No space left on device", 28);
    }
}
