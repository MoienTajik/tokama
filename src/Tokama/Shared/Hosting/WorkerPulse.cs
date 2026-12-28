using System.Collections.Concurrent;

namespace Tokama.Shared.Hosting;

/// <summary>When each worker of this process must have finished its next iteration. In memory only.</summary>
public sealed class WorkerPulse(TimeProvider time)
{
    /// <summary>Longer than the longest iteration: a digest run has 15 minutes for the model, plus the database.</summary>
    private static readonly TimeSpan _allowance = TimeSpan.FromMinutes(45);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lateAfter = new(StringComparer.Ordinal);

    internal void Beat(string worker, TimeSpan idleDelay) => _lateAfter[worker] = time.GetUtcNow() + idleDelay + _allowance;

    /// <summary>The workers past that time, sorted by name.</summary>
    public IReadOnlyList<string> Late()
    {
        var now = time.GetUtcNow();
        return [.. _lateAfter.Where(w => now > w.Value).Select(w => w.Key).Order(StringComparer.Ordinal)];
    }
}
