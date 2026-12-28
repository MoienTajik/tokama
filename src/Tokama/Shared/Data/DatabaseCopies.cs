using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Tokama.Shared.Data;

/// <summary>A nightly copy that was written.</summary>
/// <param name="OldCopiesStay">The kind of failure when the oldest copies could not be removed; null otherwise.</param>
internal sealed record DatabaseCopy(string Name, long Bytes, string? OldCopiesStay = null);

/// <summary>
/// The copies of the database in <c>backups</c>: the nightly ones, which this writes, and the ones from before an update,
/// which <see cref="DatabaseFile"/> writes. A copy holds everything except the keys, so every file here is open to the
/// app's user only, from its first byte. One for the host: it remembers how the last try ended.
/// </summary>
/// <param name="root">The data folder.</param>
/// <param name="freeSpace">The free bytes on the disk of a folder. Null asks the system.</param>
internal sealed partial class DatabaseCopies(string root, Func<string, long>? freeSpace = null)
{
    private const int _nightly = 7;
    private const int _before = 3;
    private const long _spare = 64L * 1024 * 1024;

    private volatile bool _diskWasFull;

    private string Live => Path.Combine(root, "tokama.db");

    private string Folder => Path.Combine(root, "backups");

    /// <summary>True when the newest try to write a nightly copy, since the start, failed for lack of disk space.</summary>
    public bool LastTryFoundTheDiskFull => _diskWasFull;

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
            _diskWasFull = false;
            return null;
        }

        var part = copy + ".tmp";
        var noRoom = false;
        try
        {
            DatabaseFile.MakeFolder(Folder);
            File.Delete(part);
            using (var live = Open(Live, SqliteOpenMode.ReadWrite))
            {
                if (Scalar(live, "SELECT count(*) FROM account WHERE password_hash IS NOT NULL") == 0)
                {
                    _diskWasFull = false;
                    return null;
                }

                var size = Scalar(live, "SELECT page_count * page_size FROM pragma_page_count, pragma_page_size");
                if ((freeSpace ?? (folder => new DriveInfo(folder).AvailableFreeSpace))(root) < size + _spare)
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
            _diskWasFull = noRoom || DatabaseFile.IsDiskFull(e);
            if (File.Exists(part))
            {
                File.Delete(part);
            }

            throw;
        }

        _diskWasFull = false;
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

        return written;
    }

    /// <summary>
    /// The newest 7 nightly copies and 3 from before an update stay. No other file is touched.
    /// </summary>
    /// <param name="justWritten">Stays whatever its name says: a clock that was ahead has left later names.</param>
    public void RemoveOld(string justWritten)
    {
        foreach (var old in Names(NightlyName(), justWritten).Skip(_nightly).Concat(Names(BeforeName(), justWritten).Skip(_before)))
        {
            File.Delete(Path.Combine(Folder, old));
        }
    }

    /// <summary>Refuses a file that is damaged or not Tokama's.</summary>
    private static void Check(string path)
    {
        try
        {
            using var copy = Open(path, SqliteOpenMode.ReadOnly);

            // The length too: the check says "ok" to a file whose last page is cut off. Not quick_check: it does not
            // compare the indexes with their tables, and so misses most damaged bytes.
            if (Scalar(copy, "SELECT page_count * page_size FROM pragma_page_count, pragma_page_size") == new FileInfo(path).Length
                && Value(copy, "PRAGMA integrity_check(1)") is "ok"
                && Scalar(copy, "SELECT count(*) FROM sqlite_master WHERE name = '__EFMigrationsHistory'") == 1)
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

        throw new DatabaseStartException("The copy did not pass its check.");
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

    [GeneratedRegex(@"^before-[0-9.]{1,17}-from-([0-9.]{1,17}|unknown)-(?<at>[0-9]{8}-[0-9]{6})\.db\z")]
    private static partial Regex BeforeName();
}
