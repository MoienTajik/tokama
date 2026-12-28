using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Makes one write of the app fail: throws before the <paramref name="nth"/> command that inserts into, updates or
/// deletes from <paramref name="table"/>, and only before that one. The write does not reach the database.
/// <see cref="Setting"/>, <see cref="Only"/> and <see cref="Stays"/> change which writes count and how often one fails.
/// <para>
/// When it never happens, or counts other than one might think: the rows of one <c>SaveChangesAsync</c> can be one
/// command, which counts once; a plain insert sets no column, so <see cref="Setting"/> never picks it; and a write that
/// is not async (<c>SaveChanges</c>, <c>ExecuteSql</c>) is not seen. Assert <see cref="Happened"/>, or the error itself.
/// </para>
/// <para>
/// The database knows nothing of the fault: a transaction stays usable after it, while a real error of Postgres ends it.
/// </para>
/// </summary>
internal sealed class DbFault(string table, Func<Exception> fault, int nth = 1) : DbCommandInterceptor
{
    private readonly Regex _write = new(
        $@"\b(INSERT INTO|UPDATE|DELETE FROM)\s+{Regex.Escape(table)}\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private int _writes;

    // What an update sets: from SET to the condition. A column in the condition is not set.
    private static readonly Regex _assignments = new(
        @"\bSET\b(.*?)(?=\bWHERE\b|\bRETURNING\b|;|$)", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    /// <summary>Only a write that sets this column counts, when more than one write of the app goes to the table.</summary>
    public string? Setting { get; init; }

    /// <summary>Only a write for which this is true counts, for what the table and the column do not tell apart.</summary>
    public Func<DbCommand, bool>? Only { get; init; }

    /// <summary>Every write from the nth on fails, as with data that stays refused.</summary>
    public bool Stays { get; init; }

    /// <summary>Whether the write was reached. A test asserts it: a fault that never happens tests nothing.</summary>
    public bool Happened => Volatile.Read(ref _writes) >= nth;

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ThrowIfDue(command);
        return new(result);
    }

    // EF saves changes through a reader.
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        ThrowIfDue(command);
        return new(result);
    }

    private static bool Sets(string sql, string column) => _assignments.Matches(sql)
        .Any(set => Regex.IsMatch(
            set.Groups[1].Value, $@"(?<![\w.]){Regex.Escape(column)} = ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));

    private void ThrowIfDue(DbCommand command)
    {
        var sql = command.Sql();
        if (!_write.IsMatch(sql)
            || (Setting is { } column && !Sets(sql, column))
            || Only?.Invoke(command) == false)
        {
            return;
        }

        var write = Interlocked.Increment(ref _writes);
        if (write == nth || (Stays && write > nth))
        {
            throw fault();
        }
    }
}

/// <summary>The errors of the database in use, as its provider makes them. The one place in the tests that knows them.</summary>
internal static class DbFaults
{
    /// <summary>The database refuses the data itself. <paramref name="message"/> is what it says about the row.</summary>
    public static Exception Refused(string message = "refused for the test") => Of(19, 275, message);

    public static Exception Unique() => Of(19, 2067, "duplicate key for the test");

    /// <summary>The database is busy; the same write can succeed later.</summary>
    public static Exception Transient() => Of(5, 5, "busy for the test");

    public static Exception DiskFull(string message = "no space left for the test") => Of(13, 13, message);

    /// <summary>The key in <see cref="Exception.Data"/> of an error that a test made.</summary>
    public const string Made = "made by a test";

    private static SqliteException Of(int code, int extended, string message)
    {
        var error = new SqliteException(message, code, extended);
        error.Data[Made] = true;
        return error;
    }
}
