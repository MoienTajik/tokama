using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Fetching;

/// <summary>
/// The fetcher's database access. The item insert, the lease check and the state update commit together, and fetches run in
/// parallel, so each save has a context of its own. No connection is held while a feed is fetched.
/// </summary>
internal sealed class FeedStore(IDbContextFactory<TokamaDbContext> contexts, IOptions<FetchingOptions> options)
{
    private static readonly TimeSpan _gonePause = TimeSpan.FromHours(24);

    /// <summary>The rows of claimed feeds, the longest due first. A feed that was pruned in between has none.</summary>
    public async Task<IReadOnlyList<FeedRow>> LoadAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var rows = await (
            from f in db.Feeds
            where ids.Contains(f.Id)
            join h in db.AllowedHomeHosts on f.AllowedHomeHostId equals (long?)h.Id into allowed
            from h in allowed.DefaultIfEmpty()
            orderby f.NextFetchAt, f.Id
            select new { f.Id, f.Url, f.Etag, f.LastModified, Host = (string?)h.Host, Port = (int?)h.Port })
            .ToListAsync(ct);
        return
        [
            .. rows.Select(r => new FeedRow(r.Id, r.Url, r.Etag, r.LastModified)
            {
                Home = r.Host is { } host && r.Port is { } port ? new HomeHost(host, port) : null,
            }),
        ];
    }

    /// <summary>
    /// Ends the lease of feeds that were not fetched and makes each due at its time. Nothing else of them changes: this
    /// was no attempt. A feed whose lease is no longer ours is not touched.
    /// </summary>
    public async Task GiveBackAsync(
        IReadOnlyList<(long Id, DateTimeOffset Again)> feeds, DateTimeOffset lease, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        foreach (var (id, again) in feeds)
        {
            await db.Feeds.Where(f => f.Id == id && f.LockedUntil == lease).ExecuteUpdateAsync(
                set => set.SetProperty(f => f.NextFetchAt, again).SetProperty(f => f.LockedUntil, (DateTimeOffset?)null), ct);
        }
    }

    /// <summary>Saves one fetch in one transaction, if the lease is still ours. An exception is the caller's to judge.</summary>
    public async Task<SaveOutcome> SaveAsync(FeedRow row, DateTimeOffset lease, FetchResult result, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // An update that changes nothing: it checks the lease and holds the row until the transaction ends.
        var mine = db.Feeds.Where(f => f.Id == row.Id && f.LockedUntil == lease);
        if (await mine.ExecuteUpdateAsync(set => set.SetProperty(f => f.LockedUntil, f => f.LockedUntil), ct) == 0)
        {
            return new SaveOutcome(SaveKind.Discarded);
        }

        var errors = 1 + await mine.Select(f => f.ConsecutiveErrors).SingleAsync(ct);
        var outcome = result.Kind switch
        {
            FetchKind.Gone => await MarkGoneAsync(mine, result, errors, ErrorKinds.Gone, ct),
            FetchKind.Error => await SaveErrorAsync(mine, result, errors, ct),
            _ => await SaveSuccessAsync(db, mine, row, result, errors, ct),
        };
        await transaction.CommitAsync(ct);
        return outcome;
    }

    /// <summary>
    /// The follow of <paramref name="from"/> moves to <paramref name="to"/>; a date of following that
    /// <paramref name="to"/> has already stays. In the save's transaction, and never with two equal ids.
    /// </summary>
    private static async Task MoveSubscriptionsAsync(TokamaDbContext db, long from, long to, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO subscriptions (feed_id, created_at)
            SELECT {to}, created_at FROM subscriptions WHERE feed_id = {from}
            ON CONFLICT (feed_id) DO NOTHING
            """, ct);
        await db.Subscriptions.Where(s => s.FeedId == from).ExecuteDeleteAsync(ct);
    }

    private static async Task<SaveOutcome> MarkGoneAsync(
        IQueryable<Feed> mine, FetchResult result, int errors, string kind, CancellationToken ct)
    {
        await mine.ExecuteUpdateAsync(
            set => set
                .SetProperty(f => f.Status, FeedStatus.Gone)
                .SetProperty(f => f.ConsecutiveErrors, errors)
                .SetProperty(f => f.LastErrorKind, kind)
                .SetProperty(f => f.NextFetchAt, result.Now + _gonePause)
                .SetProperty(f => f.LockedUntil, (DateTimeOffset?)null),
            ct);
        return new SaveOutcome(SaveKind.Saved);
    }

    private static async Task<SaveOutcome> SaveErrorAsync(IQueryable<Feed> mine, FetchResult result, int errors, CancellationToken ct)
    {
        await mine.ExecuteUpdateAsync(
            set => set
                .SetProperty(f => f.ConsecutiveErrors, errors)
                .SetProperty(f => f.LastErrorKind, result.ErrorKind ?? ErrorKinds.Internal)
                .SetProperty(f => f.Status, FetchSchedule.IsFailing(errors) ? FeedStatus.Failing : FeedStatus.Active)
                .SetProperty(f => f.NextFetchAt, result.Now + FetchSchedule.Backoff(errors, result.RetryAfter, result.Duration))
                .SetProperty(f => f.LockedUntil, (DateTimeOffset?)null),
            ct);
        return new SaveOutcome(SaveKind.Saved);
    }

    private async Task<SaveOutcome> SaveSuccessAsync(
        TokamaDbContext db, IQueryable<Feed> mine, FeedRow row, FetchResult result, int errorsIfMerged, CancellationToken ct)
    {
        string? newUrl = null;
        if (FetchSchedule.PermanentTarget(row.Url, result.PermanentUrl) is { } target)
        {
            var existing = await db.Feeds.Where(f => f.Url == target && f.Id != row.Id)
                .Select(f => new { f.Id, f.Status, f.AllowedHomeHostId }).SingleOrDefaultAsync(ct);
            // Never into a feed with another permission: the address was read with this row's, and the other row could
            // not be read with its own.
            if (existing is { Status: not FeedStatus.Gone }
                && existing.AllowedHomeHostId == await mine.Select(f => f.AllowedHomeHostId).SingleAsync(ct))
            {
                // The new address is a feed already: its followers are enough. Neither feed gets items from this fetch.
                await MoveSubscriptionsAsync(db, row.Id, existing.Id, ct);
                await MarkGoneAsync(mine, result, errorsIfMerged, ErrorKinds.Merged, ct);
                return new SaveOutcome(SaveKind.Merged, TargetFeedId: existing.Id);
            }

            if (existing is null && FetchSchedule.SameHostAndPort(row.Url, target))
            {
                newUrl = target;
            }

            // A target that is gone is neither renamed to nor merged into, and a target on another host or port is not
            // renamed to (a row never takes an address on a host its items did not come from): an ordinary success under
            // the old address.
        }

        // Posts over the daily limit come with a later read. No validators then: a 304 would hide them until the feed changes.
        var (inserted, leftOut) = result.Kind == FetchKind.Fetched ? await InsertItemsAsync(db, row.Id, result, ct) : (0, false);
        var newest = await db.Items.Where(i => i.FeedId == row.Id)
            .OrderByDescending(i => i.PublishedAt).Take(10).Select(i => i.PublishedAt).ToListAsync(ct);
        var interval = FetchSchedule.Interval(newest, result.MaxAge, result.RetryAfter, result.Duration);
        var (etag, lastModified) = leftOut ? (null, null) : (result.Etag, result.LastModified);
        await mine.ExecuteUpdateAsync(
            set =>
            {
                if (newUrl is not null)
                {
                    set.SetProperty(f => f.Url, newUrl);
                }

                if (result.Title is not null)
                {
                    set.SetProperty(f => f.Title, result.Title);
                }

                if (result.SiteUrl is not null)
                {
                    set.SetProperty(f => f.SiteUrl, result.SiteUrl);
                }

                // A 304 without them keeps the ones that are stored.
                if (etag is not null || result.Kind != FetchKind.NotModified)
                {
                    set.SetProperty(f => f.Etag, etag);
                }

                if (lastModified is not null || result.Kind != FetchKind.NotModified)
                {
                    set.SetProperty(f => f.LastModified, lastModified);
                }

                set.SetProperty(f => f.Status, FeedStatus.Active)
                    .SetProperty(f => f.ConsecutiveErrors, 0)
                    .SetProperty(f => f.LastErrorKind, (string?)null)
                    .SetProperty(f => f.LastFetchedAt, result.Now)
                    .SetProperty(f => f.FetchInterval, interval)
                    .SetProperty(f => f.NextFetchAt, result.Now + interval)
                    .SetProperty(f => f.LockedUntil, (DateTimeOffset?)null);
            },
            ct);
        return new SaveOutcome(SaveKind.Saved, inserted);
    }

    /// <summary>
    /// Stores at most what is left of <see cref="FetchingOptions.MaxNewItemsPerDay"/>, in the order of the items (newest
    /// first), one statement each: the ids ascend in that order, and pruning and "newest" rely on it. The caller holds the
    /// feed's row, so nobody else adds items to it.
    /// </summary>
    private async Task<(int Inserted, bool LeftOut)> InsertItemsAsync(TokamaDbContext db, long feedId, FetchResult result, CancellationToken ct)
    {
        var guids = result.Items.Select(i => i.Guid).ToArray();
        var stored = await db.Items.Where(i => i.FeedId == feedId && guids.Contains(i.Guid)).Select(i => i.Guid).ToListAsync(ct);
        var fresh = result.Items.ExceptBy(stored, i => i.Guid, StringComparer.Ordinal).ToList();
        if (fresh.Count == 0)
        {
            return (0, false);
        }

        var since = result.Now.AddHours(-24);
        var left = Math.Max(0, options.Value.MaxNewItemsPerDay - await db.Items.CountAsync(i => i.FeedId == feedId && i.FirstSeenAt > since, ct));
        foreach (var item in fresh.Take(left))
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO items (feed_id, guid, url, canonical_url, author, title, text, published_at, first_seen_at, content_hash)
                VALUES ({feedId}, {item.Guid}, {item.Url}, {item.CanonicalUrl}, {item.Author}, {item.Title}, {item.Text},
                        {item.PublishedAt}, {result.Now}, {item.ContentHash})
                ON CONFLICT (feed_id, guid) DO NOTHING
                """, ct);
        }

        return (Math.Min(left, fresh.Count), fresh.Count > left);
    }
}
