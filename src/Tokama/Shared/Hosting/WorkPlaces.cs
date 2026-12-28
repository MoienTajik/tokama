namespace Tokama.Shared.Hosting;

/// <summary>
/// Work that a loop starts and does not wait for. A place is free again when its work ends, so slow work holds back only
/// its own place. One caller at a time: the worker's loop.
/// </summary>
public sealed class WorkPlaces
{
    private readonly List<Task> _inFlight = [];

    /// <summary>The places left of <paramref name="places"/>. Frees those whose work has ended.</summary>
    public int Free(int places)
    {
        _inFlight.RemoveAll(work => work.IsCompleted);
        return places - _inFlight.Count;
    }

    /// <summary>Takes a place for <paramref name="work"/>, which must handle its own failures.</summary>
    public void Start(Func<Task> work) => _inFlight.Add(Task.Run(work, CancellationToken.None));

    /// <summary>
    /// Ends when some work ends or <paramref name="atMost"/> has passed. Work that ended since the last
    /// <see cref="Free"/> counts: the wait is over at once, and the next call frees its place.
    /// </summary>
    /// <returns>false, without waiting, when there is no work to wait for.</returns>
    public async Task<bool> WaitAsync(TimeSpan atMost, TimeProvider time, CancellationToken stopping)
    {
        if (_inFlight.Count == 0)
        {
            return false;
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        await Task.WhenAny(Task.WhenAny(_inFlight), Task.Delay(atMost, time, timer.Token));
        await timer.CancelAsync();
        stopping.ThrowIfCancellationRequested();
        return true;
    }

    /// <summary>Ends when all work started so far has ended.</summary>
    public Task DrainAsync() => Task.WhenAll(_inFlight);
}
