using System.Data.Common;
using Npgsql;

namespace Tokama.Shared.Data;

/// <summary>What a database error means. The one place that knows the provider's codes.</summary>
internal static class DbErrors
{
    /// <summary>A row with the same key exists already.</summary>
    public static bool IsUniqueViolation(Exception e) => Find(e) is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>The database refused the data itself, so the same write would fail again.</summary>
    public static bool IsRefused(Exception e) => Find(e) is PostgresException { IsTransient: false };

    /// <summary>The provider's code, for the log. Never the message: it can hold row values.</summary>
    public static string Code(Exception e) => (Find(e) as PostgresException)?.SqlState ?? "";

    /// <summary>The first database error, however deep: EF wraps a deadlock in <c>SaveChanges</c> twice.</summary>
    private static DbException? Find(Exception? e)
    {
        while (e is not null and not DbException)
        {
            e = e.InnerException;
        }

        return (DbException?)e;
    }
}
