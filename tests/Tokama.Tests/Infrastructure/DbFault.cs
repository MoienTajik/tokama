using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Makes one write of the app fail: throws before the <paramref name="nth"/> command that inserts into, updates or
/// deletes from <paramref name="table"/>, and only before that one. The write does not reach the database.
/// </summary>
internal sealed class DbFault(string table, Func<Exception> fault, int nth = 1) : DbCommandInterceptor
{
    private readonly Regex _write = new(
        $@"\b(INSERT INTO|UPDATE|DELETE FROM)\s+{Regex.Escape(table)}\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private int _writes;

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

    private void ThrowIfDue(DbCommand command)
    {
        if (_write.IsMatch(command.Sql()) && Interlocked.Increment(ref _writes) == nth)
        {
            throw fault();
        }
    }
}

/// <summary>The errors of the database in use, as its provider makes them. The one place in the tests that knows them.</summary>
internal static class DbFaults
{
    /// <summary>The database refuses the data itself. <paramref name="message"/> is what it says about the row.</summary>
    public static Exception Refused(string message = "refused for the test") => Of(PostgresErrorCodes.CheckViolation, message);

    public static Exception Unique() => Of(PostgresErrorCodes.UniqueViolation, "duplicate key for the test");

    /// <summary>The connection is gone; the same write can succeed later.</summary>
    public static Exception Transient() => Of(PostgresErrorCodes.AdminShutdown, "terminated for the test");

    public static Exception DiskFull() => Of(PostgresErrorCodes.DiskFull, "no space left for the test");

    private static PostgresException Of(string code, string message) => new(message, "ERROR", "ERROR", code);
}
