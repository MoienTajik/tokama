using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Fetching.Pages;

/// <summary>A waiting page: the item's link, the length of its feed text, and the two addresses of its feed.</summary>
internal sealed record PageRow(long FeedId, string? Url, int FeedTextLength, string FeedUrl, string? SiteUrl)
{
    public PageFeed Feed => new(FeedId, FeedUrl);
}

/// <summary>
/// The database side of the page reading. No connection is held during a
/// request. A feed's save does not touch <c>item_pages</c>: the rows are added here, so that no error of this table can
/// cost a feed its read.
/// </summary>
internal sealed class PageStore(IDbContextFactory<TokamaDbContext> contexts, TimeProvider time)
{
    private static readonly TimeSpan _resultsCount = TimeSpan.FromDays(30);

    /// <summary>
    /// Queues the pages of the newest reads of teaser feeds: feeds of 5 items or more whose newest 20 have a median text
    /// under 500 characters. At most 5 new items of a read that have a link and under 1,500 characters. No page of a feed
    /// that has pages waiting, or whose last 10 results of 30 days hold no kept page. A skipped page is no result: the site
    /// gave no answer about it.
    /// </summary>
    /// <remarks>
    /// One save writes <c>items.first_seen_at</c> and <c>feeds.last_fetched_at</c> with the same time, so the two find the
    /// items of the last read. No feed is read twice within <see cref="FetchSchedule.Floor"/>, so none is passed over.
    /// </remarks>
    /// <returns>The number of rows added.</returns>
    public async Task<int> AddNewAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var lately = now - FetchSchedule.Floor;
        var countedSince = now - _resultsCount;
        await using var db = await contexts.CreateDbContextAsync(ct);
        var feeds = await db.Feeds
            .Where(f => f.LastFetchedAt > lately
                && db.Items.Any(i => i.FeedId == f.Id && i.FirstSeenAt == f.LastFetchedAt)
                && !db.ItemPages.Any(p => p.FeedId == f.Id && p.CheckedAt == null))
            .Select(f => new { f.Id, ReadAt = f.LastFetchedAt })
            .ToListAsync(ct);
        var added = 0;
        foreach (var feed in feeds)
        {
            var lengths = await db.Items.Where(i => i.FeedId == feed.Id)
                .OrderByDescending(i => i.FirstSeenAt).ThenBy(i => i.Id)
                .Take(20).Select(i => i.Text.Length).ToListAsync(ct);
            if (lengths.Count < 5 || Median(lengths) >= 500)
            {
                continue;
            }

            var results = await db.ItemPages
                .Where(p => p.FeedId == feed.Id && p.CheckedAt > countedSince && p.State != ItemPageState.Skipped)
                .OrderByDescending(p => p.CheckedAt).Take(10).Select(p => p.State).ToListAsync(ct);
            if (results.Count == 10 && !results.Contains(ItemPageState.Kept))
            {
                continue;
            }

            added += await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO item_pages (item_id, feed_id, due_at)
                SELECT i.id, i.feed_id, {now} FROM items i
                WHERE i.feed_id = {feed.Id} AND i.first_seen_at = {feed.ReadAt} AND i.url IS NOT NULL AND length(i.text) < 1500
                ORDER BY i.published_at DESC, i.id LIMIT 5
                ON CONFLICT (item_id) DO NOTHING
                """, ct);
        }

        return added;
    }

    /// <summary>Of an even number, the mean of the middle two.</summary>
    private static double Median(List<int> values)
    {
        values.Sort();
        return (values[(values.Count - 1) / 2] + values[values.Count / 2]) / 2.0;
    }

    /// <summary>
    /// Takes the longest due waiting page. The claim itself writes the result <c>failed</c>: a page is asked for once, and
    /// one that never comes back (a crash, a deploy) is done. Not <see cref="WorkClaimer"/>, which writes the lease only.
    /// </summary>
    public async Task<WorkClaim?> ClaimAsync(TimeSpan lease, CancellationToken ct)
    {
        var now = time.GetDbNow();
        var until = now + lease;
        await using var db = await contexts.CreateDbContextAsync(ct);
#pragma warning disable EF1002
        var ids = await db.Database.SqlQueryRaw<long>(
            $$"""
            UPDATE item_pages SET locked_until = {0}, state = 'failed', checked_at = {1}
            WHERE item_id = (
                SELECT item_id FROM item_pages
                WHERE checked_at IS NULL AND due_at <= {1}
                ORDER BY due_at, item_id LIMIT 1{{RowLock.SkipLocked}})
            RETURNING item_id AS "Value"
            """, until, now).ToListAsync(ct);
#pragma warning restore EF1002
        return ids is [var id] ? new WorkClaim(id, until) : null;
    }

    /// <summary>Null when the item is gone.</summary>
    public async Task<PageRow?> LoadAsync(long itemId, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await (
            from i in db.Items
            join f in db.Feeds on i.FeedId equals f.Id
            where i.Id == itemId
            select new PageRow(f.Id, i.Url, i.Text.Length, f.Url, f.SiteUrl)).SingleOrDefaultAsync(ct);
    }

    /// <summary>Makes a claimed page wait again: nothing of the page was asked for.</summary>
    public async Task GiveBackAsync(WorkClaim claim, DateTimeOffset again, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await Mine(db, claim).ExecuteUpdateAsync(
            set => set
                .SetProperty(p => p.State, (ItemPageState?)null)
                .SetProperty(p => p.CheckedAt, (DateTimeOffset?)null)
                .SetProperty(p => p.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(p => p.DueAt, again),
            ct);
    }

    public async Task SaveAsync(WorkClaim claim, ItemPageState state, string? text, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(ct);
        await Mine(db, claim).ExecuteUpdateAsync(
            set => set
                .SetProperty(p => p.State, state)
                .SetProperty(p => p.Text, text)
                .SetProperty(p => p.CheckedAt, now)
                .SetProperty(p => p.LockedUntil, (DateTimeOffset?)null),
            ct);
    }

    public async Task<long> CountWaitingAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.ItemPages.LongCountAsync(p => p.CheckedAt == null, ct);
    }

    private static IQueryable<ItemPage> Mine(TokamaDbContext db, WorkClaim claim) =>
        db.ItemPages.Where(p => p.ItemId == claim.Id && p.LockedUntil == claim.LeaseUntil);
}
