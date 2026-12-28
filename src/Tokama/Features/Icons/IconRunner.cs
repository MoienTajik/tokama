using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;

namespace Tokama.Features.Icons;

/// <summary>One pass: add missing rows, claim the due ones, handle one feed after another. The worker and the tests both call it.</summary>
internal sealed class IconRunner(
    WorkClaimer claimer,
    IconStore store,
    IconFetcher fetcher,
    TimeProvider time,
    ILogger<IconRunner> logger)
{
    private const int _batch = 5;

    // Long on purpose: if a page ever ends the process, it can do so once an hour, not every few minutes.
    private static readonly TimeSpan _lease = TimeSpan.FromHours(1);

    private static readonly ClaimSpec _claim = new(
        "feed_icons", "feed_id", "next_check_at", "locked_until",
        "EXISTS (SELECT 1 FROM subscriptions s WHERE s.feed_id = feed_icons.feed_id)");

    public async Task RunOnceAsync(CancellationToken ct)
    {
        await store.AddMissingAsync(ct);
        var claims = await claimer.ClaimAsync(_claim, _batch, _lease, ct);
        if (claims.Count == 0)
        {
            return;
        }

        var feeds = await store.LoadAsync([.. claims.Select(c => c.Id)], ct);
        foreach (var claim in claims)
        {
            // A claimed id with no row was pruned in between.
            if (!feeds.TryGetValue(claim.Id, out var feed))
            {
                continue;
            }

            var started = time.GetTimestamp();
            var result = await fetcher.FetchAsync(feed.Id, feed.Url, feed.SiteUrl, ct);
            var saved = await store.SaveAsync(claim, result.Icon, ct);
            var outcome = !saved ? "discarded" : result.Failed ? "internal" : result.Icon is null ? "none" : "stored";
            var took = (long)time.GetElapsedTime(started).TotalMilliseconds;
            IconsLog.Checked(logger, feed.Id, outcome, result.Requests, took);
        }
    }
}
