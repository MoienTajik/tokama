using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Sees which statements and transaction starts of a test database are under way, in every host and context of the
/// tests. One that stays under way waits for another transaction: that is what a test of two requests at one moment
/// needs to know, and no database is asked for it.
/// </summary>
internal sealed class WaitingWriters : DbCommandInterceptor, IDbTransactionInterceptor
{
    private static readonly ConcurrentDictionary<string, WaitingWriters> _all = new(StringComparer.Ordinal);
    private static readonly TimeSpan _waits = TimeSpan.FromMilliseconds(150);

    private readonly ConcurrentDictionary<Guid, (DbConnection Connection, long At)> _underWay = new();

    public static WaitingWriters Of(string connectionString) => _all.GetOrAdd(TestDataFolder.For(connectionString), _ => new());

    /// <summary>Returns when at least <paramref name="count"/> of them wait at the same time.</summary>
    public async Task ReachAsync(int count, Task? work = null)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (_underWay.Values.Count(Waits) < count)
        {
            if (work is { IsCompleted: true })
            {
                await work; // what it threw says more than that it did not wait
                Assert.Fail("The work ended and never waited.");
            }

            Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(20), $"Fewer than {count} waited.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    // A start that fails raises no event, so its entry stays: it no longer counts once its connection is closed.
    private static bool Waits((DbConnection Connection, long At) one) =>
        one.Connection.State == ConnectionState.Open && !HeldStatement.Holds(one.Connection)
            && TimeProvider.System.GetElapsedTime(one.At) > _waits;

    private void Begin(Guid id, DbConnection connection) => _underWay[id] = (connection, TimeProvider.System.GetTimestamp());

    private void End(Guid id) => _underWay.TryRemove(id, out _);

    public ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        Begin(eventData.TransactionId, connection);
        return new(result);
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        End(eventData.TransactionId);
        return new(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Begin(eventData.CommandId, command.Connection!);
        return new(result);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        End(eventData.CommandId);
        return new(result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Begin(eventData.CommandId, command.Connection!);
        return new(result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        End(eventData.CommandId);
        return new(result);
    }

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        End(eventData.CommandId);
        return Task.CompletedTask;
    }

    public override Task CommandCanceledAsync(DbCommand command, CommandEndEventData eventData, CancellationToken cancellationToken = default)
    {
        End(eventData.CommandId);
        return Task.CompletedTask;
    }
}

internal static class CommandSql
{
    /// <summary>The text of a command without quotes: one provider quotes the names of tables and columns, another does not.</summary>
    public static string Sql(this DbCommand command) => command.CommandText.Replace("\"", "", StringComparison.Ordinal);
}
