using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Holds the first statement that <c>matches</c>, once armed, until the test lets it go. It shows whether a second
/// writer can act at that point of the first one's work, or has to wait for its transaction.
/// </summary>
internal sealed class HeldStatement(Func<string, bool> matches) : DbCommandInterceptor
{
    private static readonly ConcurrentDictionary<DbConnection, bool> _holding = new();

    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _held;

    public bool Armed { get; set; }

    public Task ReachedAsync() => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    public void Release() => _released.TrySetResult();

    /// <summary>A held statement is under way, but it waits for the test and not for a transaction.</summary>
    public static bool Holds(DbConnection connection) => _holding.ContainsKey(connection);

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command);
        return result;
    }

    // Before the first await, so no look at what is under way sees it unmarked.
    private async Task HoldAsync(DbCommand command)
    {
        if (Armed && matches(command.Sql()) && Interlocked.Exchange(ref _held, 1) == 0)
        {
            var connection = command.Connection!;
            _holding[connection] = true;
            _reached.TrySetResult();
            await _released.Task.WaitAsync(TimeSpan.FromSeconds(30));
            _holding.TryRemove(connection, out _);
        }
    }
}
