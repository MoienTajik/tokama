using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Tokama.Shared.Data;

/// <summary>The options of every context, in one place: the app, the tools and the tests read and write alike.</summary>
internal static class SqliteSetup
{
    public static DbContextOptionsBuilder<TContext> UseTokamaSqlite<TContext>(
        this DbContextOptionsBuilder<TContext> options, string connectionString)
        where TContext : DbContext
    {
        ((DbContextOptionsBuilder)options).UseTokamaSqlite(connectionString);
        return options;
    }

    public static DbContextOptionsBuilder UseTokamaSqlite(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlite(connectionString).UseSnakeCaseNamingConvention().AddInterceptors(TimesAsNumbers.Instance);
}

/// <summary>
/// SQLite has no type for a time: an instant is stored as the microseconds since 1970 in UTC, so that times sort and
/// compare as numbers.
/// </summary>
internal sealed class MicrosecondsConverter()
    : ValueConverter<DateTimeOffset, long>(at => ToNumber(at), number => ToInstant(number))
{
    public static long ToNumber(DateTimeOffset at) =>
        (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TimeSpan.TicksPerMicrosecond;

    private static DateTimeOffset ToInstant(long number) =>
        new(DateTimeOffset.UnixEpoch.UtcTicks + (number * TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
}

/// <summary>A span of time, in microseconds as an instant is.</summary>
internal sealed class SpanConverter()
    : ValueConverter<TimeSpan, long>(span => ToNumber(span), number => new TimeSpan(number * TimeSpan.TicksPerMicrosecond))
{
    public static long ToNumber(TimeSpan span) => span.Ticks / TimeSpan.TicksPerMicrosecond;
}

/// <summary>
/// The converters act on what EF Core maps. A parameter of a raw statement reaches the provider as it is, which would
/// send a time as text, so this turns it into the same number.
/// </summary>
internal sealed class TimesAsNumbers : DbCommandInterceptor
{
    public static readonly TimesAsNumbers Instance = new();

    public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        foreach (var parameter in result.Parameters.OfType<SqliteParameter>())
        {
            long? number = parameter.Value switch
            {
                DateTimeOffset at => MicrosecondsConverter.ToNumber(at),
                TimeSpan span => SpanConverter.ToNumber(span),
                _ => null,
            };
            if (number is { } value)
            {
                parameter.Value = value;
                parameter.DbType = DbType.Int64;
            }
        }

        return result;
    }
}
