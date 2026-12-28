using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Fetching;

/// <summary>
/// Claims due feeds and keeps up to <c>Parallelism</c> fetches going. A fetch that ends frees its place for the next
/// claim, and a feed whose host is busy goes back, so a slow host holds back nobody. One caller at a time: the worker's
/// loop.
/// </summary>
internal sealed class FetchRunner(
    WorkClaimer claimer,
    FeedStore store,
    FeedFetcher fetcher,
    HostThrottle throttle,
    TimeProvider time,
    IOptions<FetchingOptions> options,
    ILogger<FetchRunner> logger)
{
    private static readonly TimeSpan _lease = TimeSpan.FromMinutes(5);

    // The filter is a constant. "Worth fetching" means followed.
    private static readonly ClaimSpec _claim = new(
        "feeds", "id", "next_fetch_at", "locked_until",
        "status <> 'gone' AND EXISTS (SELECT 1 FROM subscriptions s WHERE s.feed_id = feeds.id)");

    private readonly WorkPlaces _places = new();
    private DateTimeOffset _lastStart;

    public bool HasFreePlace => _places.Free(options.Value.Parallelism) > 0;

    /// <summary>
    /// Claims as many due feeds as there are free places. Starts the fetch of each, or gives it back when its host is
    /// busy. It does not wait for the fetches.
    /// </summary>
    /// <returns>The number of feeds claimed.</returns>
    /// <exception cref="InvalidOperationException">
    /// Every place is taken and no fetch has started for longer than a lease.
    /// </exception>
    public async Task<int> StartDueAsync(CancellationToken stopping)
    {
        var free = _places.Free(options.Value.Parallelism);
        if (free <= 0)
        {
            return time.GetUtcNow() - _lastStart > _lease
                ? throw new InvalidOperationException("Every fetch place hangs: no fetch has started for longer than a lease.")
                : 0;
        }

        var claims = await claimer.ClaimAsync(_claim, free, _lease, stopping);
        if (claims.Count == 0)
        {
            return 0;
        }

        var lease = claims[0].LeaseUntil; // one statement claimed them all
        var back = new List<(long Id, DateTimeOffset Again)>();
        foreach (var row in await store.LoadAsync([.. claims.Select(c => c.Id)], stopping))
        {
            if (throttle.TryEnter(HostOf(row), out var again) is { } turn)
            {
                _lastStart = time.GetUtcNow();
                _places.Start(() => FetchOneAsync(row, lease, turn, stopping));
            }
            else
            {
                back.Add((row.Id, again));
            }
        }

        if (back.Count > 0)
        {
            await store.GiveBackAsync(back, lease, stopping);
            FetchLog.GaveBack(logger, back.Count);
        }

        return claims.Count;
    }

    /// <inheritdoc cref="WorkPlaces.WaitAsync"/>
    public Task<bool> WaitForPlaceAsync(TimeSpan atMost, CancellationToken stopping) => _places.WaitAsync(atMost, time, stopping);

    /// <summary>Ends when every fetch started so far has ended. It never fails.</summary>
    public Task DrainAsync() => _places.DrainAsync();

    /// <summary>Never throws: one bad row in the loop would stop every feed. The fetch records such an address.</summary>
    private static string HostOf(FeedRow row)
    {
        try
        {
            return new Uri(row.Url).IdnHost.ToLowerInvariant();
        }
        catch (UriFormatException)
        {
            return "";
        }
    }

    /// <summary>One feed, in its place. Never throws: nobody reads what its task ends with.</summary>
    private async Task FetchOneAsync(FeedRow row, DateTimeOffset lease, HostThrottle.Turn turn, CancellationToken stopping)
    {
        try
        {
            FetchResult result;
            using (turn)
            {
                if (turn.Wait > TimeSpan.Zero)
                {
                    await Task.Delay(turn.Wait, time, stopping);
                }

                result = await fetcher.FetchAsync(row, stopping);
            }

            await SaveAsync(row, lease, result, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Shutdown: nothing is written, and the lease expires.
        }
#pragma warning disable CA1031 // One feed must not end the others.
        catch (Exception e)
#pragma warning restore CA1031
        {
            // A lost connection or a time-out: write nothing, so the lease expires and the feed is fetched again.
            LogSaveFailure(row, e);
        }
    }

    private async Task SaveAsync(FeedRow row, DateTimeOffset lease, FetchResult result, CancellationToken ct)
    {
        SaveOutcome outcome;
        try
        {
            outcome = await store.SaveAsync(row, lease, result, ct);
        }
        catch (Exception e) when (DbErrors.IsRefused(e))
        {
            // The database refused this feed's data. Record that, and nothing else of the feed, in a new transaction.
            LogSaveFailure(row, e);
            var refused = FetchResult.Failed(ErrorKinds.Internal, time.GetUtcNow()) with { Duration = result.Duration };
            outcome = await store.SaveAsync(row, lease, refused, ct);
        }

        LogOutcome(row, result, outcome);
    }

    private void LogSaveFailure(FeedRow row, Exception e) =>
        FetchLog.Failed(logger, row.Id, "save", e.GetType().Name, DbErrors.Code(e), e.StackTrace ?? "");

    private void LogOutcome(FeedRow row, FetchResult result, SaveOutcome outcome)
    {
        switch (outcome.Kind)
        {
            case SaveKind.Discarded:
                FetchLog.Discarded(logger, row.Id);
                break;
            case SaveKind.Merged:
                FetchLog.Merged(logger, row.Id, outcome.TargetFeedId ?? 0);
                break;
            default:
                var name = result.Kind switch
                {
                    FetchKind.Fetched => "ok",
                    FetchKind.NotModified => "not_modified",
                    FetchKind.Gone => "gone",
                    _ => result.ErrorKind ?? ErrorKinds.Internal,
                };
                FetchLog.Fetched(logger, row.Id, name, result.StatusCode ?? 0, outcome.NewItems, (long)result.Duration.TotalMilliseconds);
                break;
        }
    }
}
