using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Tokama.Shared.Auth;

namespace Tokama.Shared.Data;

/// <summary>A nightly copy that was written.</summary>
/// <param name="OldCopiesStay">The kind of failure when the oldest copies could not be removed; null otherwise.</param>
internal sealed record DatabaseCopy(string Name, long Bytes, string? OldCopiesStay = null);

/// <summary>Why the newest try to write a nightly copy failed, as far as a person can act on it.</summary>
internal enum CopyTrouble
{
    /// <summary>It did not fail, or there was none since the start.</summary>
    None,
    DiskFull,
    NotAllowed,

    /// <summary>For a reason that only the log can tell.</summary>
    Other,
}

internal enum CopyKind
{
    Nightly,
    BeforeUpdate,
    Replaced,
}

/// <summary>A copy that can be put back.</summary>
/// <param name="Version">The version of the update that a copy from before it was made for; null for the other kinds.</param>
internal sealed record StoredCopy(string Name, long Bytes, CopyKind Kind, string? Version);

/// <summary>What a restore did.</summary>
/// <param name="Kept">The name of the copy of what was there before; null when there was no database.</param>
/// <param name="CanBePutBack">False when what was there is damaged.</param>
/// <param name="SignedOut">True when the copy has a password: every session and extension code of it has ended.</param>
internal sealed record Restored(string? Kept, bool CanBePutBack, bool SignedOut = false);

/// <summary>
/// The copies of the database in <c>backups</c>: the nightly ones and those of what a restore replaced, which this
/// writes, and the ones from before an update, which <see cref="DatabaseFile"/> writes. A copy holds everything except the keys, so every file here is open to the
/// app's user only, from its first byte. One for the host: it remembers how the last try ended.
/// </summary>
/// <param name="root">The data folder.</param>
/// <param name="freeSpace">The free bytes on the disk of a folder. Null asks the system.</param>
internal sealed partial class DatabaseCopies(string root, Func<string, long>? freeSpace = null)
{
    private const int _nightly = 7;
    private const int _before = 3;
    private const int _replacedDays = 7;
    private const long _spare = 64L * 1024 * 1024;

    // The files that SQLite keeps beside a database and reads back into it, whatever file then has that name.
    private static readonly string[] _sides = ["-wal", "-shm", "-journal"];

    private volatile CopyTrouble _lastTrouble;

    private string Live => Path.Combine(root, "tokama.db");

    private string Folder => Path.Combine(root, "backups");

    // The name under which DatabaseFile builds a database too: a start removes what is left of either.
    private string Next => Live + ".new";

    /// <summary>Of the newest try to write a nightly copy since the start.</summary>
    public CopyTrouble LastTrouble => _lastTrouble;

    public bool LastTryFoundTheDiskFull => _lastTrouble == CopyTrouble.DiskFull;

    /// <summary>
    /// The day of the newest nightly copy that is there; null when there is none. By the name: the time of the file is
    /// that of the last time somebody copied it.
    /// </summary>
    /// <param name="today">A name that says a later day is from a clock that was ahead, and does not count.</param>
    public DateOnly? LastNightlyCopy(DateOnly today) => Names(NightlyName())
        .Select(name => DateOnly.TryParseExact(
            NightlyName().Match(name).Groups["at"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : (DateOnly?)null)
        .Where(day => day <= today)
        .Max();

    /// <summary>
    /// Writes the copy of <paramref name="day"/> while the app runs, checks it, and removes the oldest ones. A failure
    /// leaves no file behind.
    /// </summary>
    /// <returns>
    /// Null when the day's copy is there already, and while no password is set: a database that was made anew because
    /// the file went missing must not push out the copies of the one that had one.
    /// </returns>
    /// <exception cref="DatabaseStartException">No space, or the copy did not pass its check. The message is fixed text.</exception>
    public DatabaseCopy? WriteNightly(DateOnly day)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"tokama-{day:yyyy-MM-dd}.db");
        var copy = Path.Combine(Folder, name);
        if (File.Exists(copy))
        {
            _lastTrouble = CopyTrouble.None;
            return null;
        }

        var part = copy + ".tmp";
        var noRoom = false;
        string? oldStay = null;
        try
        {
            DatabaseFile.MakeFolder(Folder);
            File.Delete(part);
            using (var live = Open(Live, SqliteOpenMode.ReadWrite))
            {
                if (Scalar(live, "SELECT count(*) FROM account WHERE password_hash IS NOT NULL") == 0)
                {
                    _lastTrouble = CopyTrouble.None;
                    return null;
                }

                // Before the room is measured: on a full disk they would otherwise stay for good and keep it full.
                try
                {
                    RemoveReplaced(day);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    oldStay = e.GetType().Name; // no reason to make no copy
                }

                var size = Scalar(live, "SELECT page_count * page_size FROM pragma_page_count, pragma_page_size");
                if (FreeSpace() < size + _spare)
                {
                    noRoom = true;
                    throw new DatabaseStartException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The data folder needs {(size + _spare) / 1024 / 1024} MB of free space for the copy."));
                }

                DatabaseFile.NewFile(part).Dispose(); // VACUUM INTO keeps the rights of an empty file that is there
                using var command = live.CreateCommand();
                command.CommandText = "VACUUM INTO $path";
                command.Parameters.AddWithValue("$path", part);
                command.ExecuteNonQuery();
            }

            Check(part);
            ToDisk(part);
            File.Move(part, copy);
        }
        catch (Exception e)
        {
            // Only the backups folder is opened through .NET here: SQLite says its own errors for the database.
            _lastTrouble = noRoom || DatabaseFile.IsDiskFull(e) ? CopyTrouble.DiskFull
                : e is UnauthorizedAccessException ? CopyTrouble.NotAllowed
                : CopyTrouble.Other;
            if (File.Exists(part))
            {
                File.Delete(part);
            }

            throw;
        }

        _lastTrouble = CopyTrouble.None;
        var written = new DatabaseCopy(name, new FileInfo(copy).Length);
        try
        {
            RemoveOld(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The copy is written: the night has not failed.
            return written with { OldCopiesStay = e.GetType().Name };
        }

        return written with { OldCopiesStay = oldStay };
    }

    /// <summary>What can be put back: the nightly copies, then those from before an update, then the replaced ones.</summary>
    public IReadOnlyList<StoredCopy> List() =>
    [
        .. Stored(NightlyName(), CopyKind.Nightly),
        .. Stored(BeforeName(), CopyKind.BeforeUpdate),

        // One that still has a log or a journal is damaged, see KeepLive. It stays for somebody who can repair it.
        .. Stored(ReplacedName(), CopyKind.Replaced).Where(copy => !HasUnwritten(Path.Combine(Folder, copy.Name))),
    ];

    /// <summary>Puts a copy in place of the database. The caller holds the folder's lock, so no Tokama is running.</summary>
    /// <param name="name">The name of a copy of <see cref="List"/>; null reads the copy from <paramref name="input"/>.</param>
    /// <returns>Null when there is no copy of that name. Nothing is changed then.</returns>
    /// <exception cref="DatabaseStartException">Nothing was changed. The message is fixed text.</exception>
    public Restored? Restore(string? name, Stream input, DateTimeOffset now)
    {
        if (name is not null && !List().Any(copy => copy.Name == name))
        {
            return null;
        }

        DeleteWithSides(Next);
        var needed = 0L;
        try
        {
            using (var from = name is null ? input : File.OpenRead(Path.Combine(Folder, name)))
            {
                // What is there now is kept, so there must be room for it too. What comes from input has no length yet.
                needed = (name is null ? 0 : from.Length) + Length(Live) + Length(Live + "-wal") + Length(Live + "-journal") + _spare;
                if (FreeSpace() < needed)
                {
                    throw NoRoom(needed);
                }

                DatabaseFile.NewFile(Next).Dispose();
                using var to = new FileStream(Next, FileMode.Open, FileAccess.Write);
                from.CopyTo(to);
            }

            Check(Next, Damaged);
            var signedOut = NewSessionStamp(Next);
            ToDisk(Next);
            var replaced = KeepLive(now);

            // No old log or journal may lie beside the new file: SQLite would write it into that and damage it.
            foreach (var end in _sides)
            {
                File.Delete(Live + end);
            }

            File.Move(Next, Live, overwrite: true);

            // Nothing is removed here: somebody who tries one copy after another must not lose where they started.
            return replaced with { SignedOut = signedOut };
        }
        catch (Exception e) when (e is SqliteException || DatabaseFile.IsDiskFull(e))
        {
            DeleteWithSides(Next);
            if (!DatabaseFile.IsDiskFull(e))
            {
                throw Damaged();
            }

            // A copy from input fills the disk as it comes in; its size is never known before.
            throw name is null
                ? new DatabaseStartException("The disk filled up while the file came in, so nothing was changed. Free some space and run this again.")
                : NoRoom(needed);
        }
        catch
        {
            DeleteWithSides(Next);
            throw;
        }
    }

    /// <summary>The newest 7 nightly copies and 3 from before an update stay. No other file is touched.</summary>
    /// <param name="justWritten">Stays whatever its name says: a clock that was ahead has left later names.</param>
    public void RemoveOld(string justWritten)
    {
        foreach (var old in Names(NightlyName(), justWritten).Skip(_nightly).Concat(Names(BeforeName(), justWritten).Skip(_before)))
        {
            DeleteWithSides(Path.Combine(Folder, old));
        }
    }

    // By the day in the name, so that a later one, from a clock that was ahead, is never old.
    private void RemoveReplaced(DateOnly today)
    {
        var oldest = today.AddDays(-_replacedDays).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        foreach (var name in Names(ReplacedName())
            .Where(name => string.CompareOrdinal(ReplacedName().Match(name).Groups["at"].Value[..8], oldest) < 0).ToList())
        {
            DeleteWithSides(Path.Combine(Folder, name));
        }
    }

    /// <summary>
    /// A copy brings back the sessions and extension codes of its day, also those that were signed out since. A new stamp
    /// ends them all; the password stays.
    /// </summary>
    /// <returns>False when the copy has no password, and so no sessions.</returns>
    private static bool NewSessionStamp(string path)
    {
        bool changed;
        using (var copy = Open(path, SqliteOpenMode.ReadWrite))
        {
            // The file may be from anywhere, and nothing in it may act on this write. Two barriers, and both stay:
            // Check keeps out a trigger, which these settings would only silence and leave in the database, and these
            // settings stop a foreign key with ON UPDATE, which is part of a table and so passes Check.
            SQLitePCL.raw.sqlite3_db_config(copy.Handle, SQLitePCL.raw.SQLITE_DBCONFIG_ENABLE_TRIGGER, 0, out _);
            using (var foreignKeys = copy.CreateCommand())
            {
                foreignKeys.CommandText = "PRAGMA foreign_keys = OFF"; // does nothing inside a transaction
                foreignKeys.ExecuteNonQuery();
            }

            using var command = copy.CreateCommand();
            command.CommandText = "UPDATE account SET session_stamp = $stamp WHERE session_stamp IS NOT NULL";
            command.Parameters.AddWithValue("$stamp", SessionStamp.New());
            changed = command.ExecuteNonQuery() > 0;
        }

        // The write must be in the file itself: a log or journal of this name does not move with it.
        if (HasUnwritten(path))
        {
            throw Damaged();
        }

        File.Delete(path + "-shm");
        return changed;
    }

    // Copied, not moved: with the live file gone for a moment, a stop there would make the next start an empty Tokama.
    private Restored KeepLive(DateTimeOffset now)
    {
        if (!File.Exists(Live))
        {
            return new Restored(null, false);
        }

        DatabaseFile.MakeFolder(Folder);
        string kept;
        string path;
        do
        {
            kept = string.Create(CultureInfo.InvariantCulture, $"replaced-{now.UtcDateTime:yyyyMMdd-HHmmss}.db");
            path = Path.Combine(Folder, kept);
            now = now.AddSeconds(1);
        }
        while (File.Exists(path));

        // Under other names until they are whole, and the database last: a kill must not leave half a file that looks
        // like a copy. The journal of a write that was cut off holds what undoes it.
        var parts = ((string[])["-wal", "-journal", ""]).Where(end => File.Exists(Live + end)).ToList();
        try
        {
            foreach (var end in parts)
            {
                using var source = File.OpenRead(Live + end);
                using var target = DatabaseFile.NewFile(path + end + ".tmp");
                source.CopyTo(target);
                target.Flush(flushToDisk: true);
            }

            foreach (var end in parts)
            {
                File.Move(path + end + ".tmp", path + end);
            }
        }
        catch
        {
            foreach (var end in parts)
            {
                File.Delete(path + end + ".tmp");
            }

            DeleteWithSides(path);
            throw;
        }

        // Opening the copy brings its log or journal into it, so that one file is left, which can be put back like any
        // other.
        try
        {
            using var copy = Open(path, SqliteOpenMode.ReadWrite);
            Value(copy, "PRAGMA journal_mode = DELETE");
        }
        catch (SqliteException)
        {
            // Damaged, which may be why somebody restores. Both files stay as they were.
            return new Restored(kept, false);
        }

        // Check removes a -wal, so one that is still there must not reach it: it can hold the newest rows.
        if (HasUnwritten(path))
        {
            return new Restored(kept, false);
        }

        try
        {
            Check(path);
            return new Restored(kept, true);
        }
        catch (Exception e) when (e is SqliteException or DatabaseStartException)
        {
            return new Restored(kept, false);
        }
    }

    private IEnumerable<StoredCopy> Stored(Regex pattern, CopyKind kind)
    {
        foreach (var name in Names(pattern))
        {
            // The night may remove a file while the list is made.
            var file = new FileInfo(Path.Combine(Folder, name));
            if (file.Exists)
            {
                yield return new StoredCopy(
                    name, file.Length, kind, kind == CopyKind.BeforeUpdate ? pattern.Match(name).Groups["to"].Value : null);
            }
        }
    }

    private long FreeSpace() => (freeSpace ?? (folder => new DriveInfo(folder).AvailableFreeSpace))(root);

    private static long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private static void DeleteWithSides(string path)
    {
        foreach (var end in (string[])["", .. _sides])
        {
            if (File.Exists(path + end))
            {
                File.Delete(path + end);
            }
        }
    }

    /// <summary>True when a part of what the database holds, or of what undoes a write, is still in a file beside it.</summary>
    private static bool HasUnwritten(string path) => File.Exists(path + "-wal") || File.Exists(path + "-journal");

    private static DatabaseStartException NoRoom(long needed) => new(string.Create(
        CultureInfo.InvariantCulture,
        $"Not enough room, so nothing was changed. Putting this copy back needs {(needed + (1024 * 1024) - 1) / 1024 / 1024} MB free on the disk that holds Tokama's data. Free some space and run this again."));

    private static DatabaseStartException Damaged() =>
        new("This isn't a Tokama database, or the file is damaged. Nothing was changed. Try another copy.");

    /// <summary>Refuses a file that is damaged or not Tokama's.</summary>
    private static void Check(string path, Func<DatabaseStartException>? refusal = null)
    {
        try
        {
            using var copy = Open(path, SqliteOpenMode.ReadOnly);

            // The length too: the check says "ok" to a file whose last page is cut off. Not quick_check: it does not
            // compare the indexes with their tables, and so misses most damaged bytes.
            if (Scalar(copy, "SELECT page_count * page_size FROM pragma_page_count, pragma_page_size") == new FileInfo(path).Length
                && Value(copy, "PRAGMA integrity_check(1)") is "ok"
                && Scalar(copy, "SELECT count(*) FROM sqlite_master WHERE name = '__EFMigrationsHistory'") == 1
                // Only what Tokama has, by the statement that makes it: the type column is whatever the file says.
                && Scalar(copy, "SELECT count(*) FROM sqlite_master WHERE sql IS NOT NULL AND sql NOT LIKE 'CREATE TABLE %' "
                    + "AND sql NOT LIKE 'CREATE INDEX %' AND sql NOT LIKE 'CREATE UNIQUE INDEX %'") == 0)
            {
                return;
            }
        }
        finally
        {
            // A copy is in WAL mode, and reading it can leave two files beside it.
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }

        throw refusal?.Invoke() ?? new DatabaseStartException("The copy did not pass its check.");
    }

    /// <summary>The files of one kind, the newest first, by the time in the name.</summary>
    private IEnumerable<string> Names(Regex pattern, string? first = null) => !Directory.Exists(Folder)
        ? []
        : Directory.GetFiles(Folder).Select(file => pattern.Match(Path.GetFileName(file))).Where(match => match.Success)
            .OrderByDescending(match => match.Value == first)
            .ThenByDescending(match => match.Groups["at"].Value, StringComparer.Ordinal)
            .Select(match => match.Value);

    // VACUUM INTO does not wait for the disk, and the rename after it must not come first.
    private static void ToDisk(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        file.Flush(flushToDisk: true);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, DefaultTimeout = 30, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static long Scalar(SqliteConnection connection, string sql) =>
        Convert.ToInt64(Value(connection, sql), CultureInfo.InvariantCulture);

    private static object? Value(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Fixed text of this class.
        command.CommandText = sql;
#pragma warning restore CA2100
        return command.ExecuteScalar();
    }

    // Exact patterns: nothing else in the folder is ever removed.
    [GeneratedRegex(@"^tokama-(?<at>[0-9]{4}-[0-9]{2}-[0-9]{2})\.db\z")]
    private static partial Regex NightlyName();

    [GeneratedRegex(@"^before-(?<to>[0-9.]{1,17})-from-([0-9.]{1,17}|unknown)-(?<at>[0-9]{8}-[0-9]{6})\.db\z")]
    private static partial Regex BeforeName();

    [GeneratedRegex(@"^replaced-(?<at>[0-9]{8}-[0-9]{6})\.db\z")]
    private static partial Regex ReplacedName();
}
