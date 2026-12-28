using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace Tokama.Tests.Infrastructure;

/// <summary>A clock that records the waits of the given lengths, so that a test knows when one has started.</summary>
internal sealed class WaitsClock(DateTimeOffset start, params TimeSpan[] recorded) : FakeTimeProvider(start)
{
    private readonly ConcurrentQueue<TimeSpan> _waits = new();

    public IReadOnlyCollection<TimeSpan> Waits => [.. _waits];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        // Recorded after the timer exists, so that moving the clock then ends the wait.
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (recorded.Contains(dueTime))
        {
            _waits.Enqueue(dueTime);
        }

        return timer;
    }
}
