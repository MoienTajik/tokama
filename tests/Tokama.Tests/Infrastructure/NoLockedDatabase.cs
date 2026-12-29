using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Data.Sqlite;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Fails the run when SQLite answers a test with "database is locked". The app waits for the one writer, so that answer
/// means a wait that never ends well: two connections of one piece of work, or a read that becomes a write. It is seen
/// where it is thrown, also when the app catches it. <see cref="DatabaseFixture"/> holds one for the run.
/// </summary>
internal sealed class NoLockedDatabase : IDisposable
{
    private const int _busy = 5;

    private static readonly AsyncLocal<bool> _expected = new();

    private readonly ConcurrentDictionary<string, bool> _seenBy = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<Exception, object> _seen = [];

    public NoLockedDatabase() => AppDomain.CurrentDomain.FirstChanceException += Look;

    /// <summary>For a test that locks the database itself, around the one call that must meet the lock.</summary>
    public static IDisposable Expected()
    {
        _expected.Value = true;
        return new Expectation();
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.FirstChanceException -= Look;
        if (!_seenBy.IsEmpty)
        {
            throw new InvalidOperationException(
                "SQLite answered 'database is locked' in: " + string.Join(", ", _seenBy.Keys.Order(StringComparer.Ordinal)));
        }
    }

    private void Look(object? sender, FirstChanceExceptionEventArgs thrown)
    {
        // The faults that a test makes itself are marked (DbFaults).
        if (thrown.Exception is SqliteException { SqliteErrorCode: _busy } error
            && !_expected.Value && !error.Data.Contains(DbFaults.Made) && _seen.TryAdd(error, error))
        {
            var test = TestContext.Current.TestMethod;
            // Without a test (a thread of a host), the frames of our own code say where it came from.
            _seenBy[test is null
                ? "no test, at " + string.Join(" < ", new StackTrace().GetFrames()
                    .Select(frame => DiagnosticMethodInfo.Create(frame))
                    .Where(method => method?.DeclaringTypeName.StartsWith("Tokama.", StringComparison.Ordinal) == true
                        && !method.DeclaringTypeName.Contains(nameof(NoLockedDatabase), StringComparison.Ordinal))
                    .Select(method => $"{method!.DeclaringTypeName}.{method.Name}")
                    .Take(5))
                : $"{test.TestClass.TestClassName}.{test.MethodName}"] = true;
        }
    }

    private sealed class Expectation : IDisposable
    {
        public void Dispose() => _expected.Value = false;
    }
}
