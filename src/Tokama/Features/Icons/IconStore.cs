using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;

namespace Tokama.Features.Icons;

internal sealed record IconFeed(long Id, string Url, string? SiteUrl);

/// <summary>The worker's reads and writes. No connection is held while a site is asked.</summary>
internal sealed class IconStore(IDbContextFactory<TokamaDbContext> contexts, TimeProvider time)
{
    private static readonly TimeSpan _found = TimeSpan.FromDays(30);
    private static readonly TimeSpan _none = TimeSpan.FromDays(7);

    /// <summary>
    /// A row, due now, for each followed feed without one, at most 100 at a time. Only after the feed's first fetch:
    /// until then its site address is unknown.
    /// </summary>
    public async Task AddMissingAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO feed_icons (feed_id, next_check_at)
            SELECT f.id, {time.GetUtcNow()} FROM feeds f
            WHERE f.last_fetched_at IS NOT NULL
              AND EXISTS (SELECT 1 FROM subscriptions s WHERE s.feed_id = f.id)
              AND NOT EXISTS (SELECT 1 FROM feed_icons i WHERE i.feed_id = f.id)
            ORDER BY f.id LIMIT 100
            ON CONFLICT (feed_id) DO NOTHING
            """, ct);
    }

    public async Task<Dictionary<long, IconFeed>> LoadAsync(long[] ids, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Feeds.Where(f => ids.Contains(f.Id))
            .Select(f => new IconFeed(f.Id, f.Url, f.SiteUrl))
            .ToDictionaryAsync(f => f.Id, ct);
    }

    /// <summary>
    /// Stores the icon, or keeps what is stored when there is none. Dropped when the lease is gone: another worker may
    /// own the row now, and the answer is false.
    /// </summary>
    public async Task<bool> SaveAsync(WorkClaim claim, IconFile? icon, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = db.FeedIcons.Where(i => i.FeedId == claim.Id && i.LockedUntil == claim.LeaseUntil);
        DateTimeOffset found = now + _found, none = now + _none;
        if (icon is null)
        {
            return await row.ExecuteUpdateAsync(
                set => set
                    .SetProperty(i => i.NextCheckAt, i => i.Content == null ? none : found)
                    .SetProperty(i => i.LockedUntil, (DateTimeOffset?)null),
                ct) == 1;
        }

        // Random: from a hash of a public icon anybody could work out the address and learn who follows the site.
        var version = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var content = icon.Content;
        return await row.ExecuteUpdateAsync(
            set => set
                .SetProperty(i => i.Version, i => i.Content == content ? i.Version : version)
                .SetProperty(i => i.Content, content)
                .SetProperty(i => i.Format, icon.Format)
                .SetProperty(i => i.NextCheckAt, found)
                .SetProperty(i => i.LockedUntil, (DateTimeOffset?)null),
            ct) == 1;
    }
}
