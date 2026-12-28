using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Tokama.Shared.Data;

/// <summary>What a database error means. The one place that knows the provider's codes.</summary>
internal static class DbErrors
{
    /// <summary>A row with the same key exists already.</summary>
    public static bool IsUniqueViolation(Exception e) =>
        // A unique index or a primary key.
        Find(e) is SqliteException { SqliteExtendedErrorCode: 2067 or 1555 };

    /// <summary>The database refused the data itself, so the same write would fail again.</summary>
    public static bool IsRefused(Exception e) =>
        // Too big, a broken constraint, a wrong type. A busy, broken or full disk is none of these: the same write can
        // work later.
        Find(e) is SqliteException { SqliteErrorCode: 18 or 19 or 20 };

    /// <summary>The provider's code, for the log. Never the message: it can hold row values.</summary>
    public static string Code(Exception e) =>
        (Find(e) as SqliteException)?.SqliteExtendedErrorCode.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>The first database error, however deep: EF wraps one in <c>SaveChanges</c>.</summary>
    private static DbException? Find(Exception? e)
    {
        while (e is not null and not DbException)
        {
            e = e.InnerException;
        }

        return (DbException?)e;
    }
}
