using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Feeds;

/// <summary>
/// Every database read and write of the slice, through EF Core. <see cref="ListAsync"/> reads of each feed only its
/// newest items. Plain SQL where it must not race: the inserts of a shared feed row and of a subscription
/// (<c>ON CONFLICT DO NOTHING</c>). <see cref="AccountLock"/> keeps the cap exact. Feeds only inserts <c>feeds</c>
/// rows, and changes one in two cases only: a follow of a <c>gone</c> feed makes it due again, and the owner's
/// permission for a host on their own network is linked to a feed or taken back.
/// </summary>
public sealed class FeedStore(TokamaDbContext db, TimeProvider time, IOptions<FeedsOptions> options)
{
    private static readonly TimeSpan _firstInterval = TimeSpan.FromHours(1);

    private int Max => options.Value.Max;

    /// <summary>The followed feeds, as the cap counts them.</summary>
    public Task<int> CountAsync(CancellationToken ct) => db.Subscriptions.CountAsync(ct);

    /// <summary>
    /// The followed feeds in the order <see cref="FeedRowText.Sort"/> gives. Posts are facts of the shared
    /// feed. Ranked and picked come from the digests.
    /// </summary>
    public async Task<IReadOnlyList<FeedRow>> ListAsync(bool busiestFirst, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var since = now - FeedRowText.Window;
        var digests = db.Digests.Where(d => d.Status == DigestStatus.Ok && d.StartedAt >= since);

        // Ranked and picked are each read once for all feeds: a subquery per feed reads the same rows again for each.
        var ranked =
            from sent in db.DigestItems
            join d in digests on sent.DigestId equals d.Id
            join i in db.Items on sent.ItemId equals i.Id
            group sent by i.FeedId into g
            select new { FeedId = g.Key, Count = g.Count() };
        var picked =
            from p in db.Picks
            join d in digests on p.DigestId equals d.Id
            join i in db.Items on p.ItemId equals (long?)i.Id
            group p by i.FeedId into g
            select new { FeedId = g.Key, Count = g.Count() };

        var rows = await (
            from s in db.Subscriptions
            join f in db.Feeds on s.FeedId equals f.Id
            join r in ranked on f.Id equals r.FeedId into rankedOfFeed
            from r in rankedOfFeed.DefaultIfEmpty()
            join p in picked on f.Id equals p.FeedId into pickedOfFeed
            from p in pickedOfFeed.DefaultIfEmpty()
            join icon in db.FeedIcons on f.Id equals icon.FeedId into iconOfFeed
            from icon in iconOfFeed.DefaultIfEmpty()
            select new FeedRow(
                f.Id, f.Url, f.Title, f.SiteUrl, f.Status, f.LastErrorKind, f.ConsecutiveErrors, f.LastFetchedAt,
                null,
                f.CreatedAt,
                0,
                null,
                (int?)r.Count ?? 0,
                (int?)p.Count ?? 0,
                null)
            {
                IconVersion = icon.Version, // never the bytes on a page
            })
            .AsNoTracking()
            .ToListAsync(ct);
        for (var n = 0; n < rows.Count; n++)
        {
            rows[n] = await WithPostsAsync(rows[n], since, ct);
        }

        return [.. FeedRowText.Sort(rows, busiestFirst ? now : null)];
    }

    /// <summary>
    /// Of a feed only the newest rows are read, so that a loud one cannot make the page slow: the time at which the 400th
    /// newest was first seen, then whole fetches from that time on. A read that is cut inside a fetch would give a wrong pace.
    /// </summary>
    private async Task<FeedRow> WithPostsAsync(FeedRow row, DateTimeOffset since, CancellationToken ct)
    {
        var items = db.Items.Where(i => i.FeedId == row.Id);
        var cut = await items.OrderByDescending(i => i.FirstSeenAt).Skip(FeedRowText.ItemsRead - 1)
            .Select(i => (DateTimeOffset?)i.FirstSeenAt).FirstOrDefaultAsync(ct);
        var posts = await items.Where(i => cut == null || i.FirstSeenAt >= cut)
            .Select(i => new { i.PublishedAt, i.FirstSeenAt }).ToListAsync(ct);

        // A post counts for the pace only when it is "dated": on a feed's first day, an entry without a date got the time
        // it was read, and a new feed would look busy.
        var dayOne = row.CreatedAt.AddHours(24);
        var dated = posts.Where(p => p.FirstSeenAt >= dayOne || p.PublishedAt <= p.FirstSeenAt.AddMinutes(-1)).ToList();
        return row with
        {
            NewestPostAt = posts.Count == 0 ? null : posts.Max(p => p.PublishedAt),
            Posts = dated.Count(p => p.PublishedAt >= since),
            OldestPostAt = dated.Count == 0 ? null : dated.Min(p => p.PublishedAt),
            CutAt = cut,
        };
    }

    public async Task<ExistingFeed?> FindAsync(string canonicalUrl, CancellationToken ct) =>
        await ByUrl(canonicalUrl).SingleOrDefaultAsync(ct);

    private IQueryable<ExistingFeed> ByUrl(string canonicalUrl) =>
        db.Feeds.Where(f => f.Url == canonicalUrl)
            .Select(f => new ExistingFeed(f.Id, f.Status, f.AllowedHomeHostId != null, db.Subscriptions.Any(s => s.FeedId == f.Id)));

    /// <summary>
    /// Inserts the feed when no row has the address, and returns the row either way. Insert only: an existing row is
    /// never changed. <paramref name="title"/> and <paramref name="siteUrl"/> must come from a feed document Tokama
    /// fetched itself, never from a user's text.
    /// </summary>
    public async Task<ExistingFeed> EnsureFeedAsync(string canonicalUrl, string? title, string? siteUrl, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO feeds (url, title, site_url, status, next_fetch_at, fetch_interval, consecutive_errors, created_at)
            VALUES ({canonicalUrl}, {title}, {siteUrl}, 'active', {now}, {_firstInterval}, 0, {now})
            ON CONFLICT (url) DO NOTHING
            """, ct);
        return await ByUrl(canonicalUrl).SingleAsync(ct);
    }

    /// <summary>
    /// Follows the feed, unless that would pass the cap. Adds take turns (<see cref="AccountLock"/>).
    /// </summary>
    public Task<SubscribeResult> SubscribeAsync(long feedId, CancellationToken ct) => SubscribeAsync(feedId, null, ct);

    /// <summary>
    /// As <see cref="SubscribeAsync(long, CancellationToken)"/>. With <paramref name="allow"/>, the owner allowed this
    /// host for the address they typed: the host is stored, the feed is linked to it and is due at once, also when it is
    /// followed already. At the cap nothing is stored.
    /// </summary>
    /// <exception cref="ArgumentException">The permission is for another host or port than the feed's address.</exception>
    public async Task<SubscribeResult> SubscribeAsync(long feedId, HomeHost? allow, CancellationToken ct)
    {
        if (allow is not null && !allow.Matches(new Uri(await db.Feeds.Where(f => f.Id == feedId).Select(f => f.Url).SingleAsync(ct))))
        {
            throw new ArgumentException("The permission is for another address than the feed's.", nameof(allow));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AccountLock.TakeAsync(db, ct);
        var followed = await db.Subscriptions.AnyAsync(s => s.FeedId == feedId, ct);
        if (!followed && await CountAsync(ct) >= Max)
        {
            return SubscribeResult.AtCap;
        }

        if (followed)
        {
            // Added again while it is gone: asked once more, like a new follow.
            await ReviveAsync(feedId, ct);
        }
        else
        {
            await InsertSubscriptionAsync(feedId, ct);
        }

        if (allow is not null)
        {
            await LinkAsync(feedId, allow, ct);
        }

        await transaction.CommitAsync(ct);
        return followed ? SubscribeResult.AlreadyFollowing : SubscribeResult.Added;
    }

    /// <summary>The hosts on the own network that the owner allowed, by name and then port.</summary>
    public async Task<IReadOnlyList<HomeHostRow>> HomeHostsAsync(CancellationToken ct)
    {
        var rows = await db.AllowedHomeHosts.Select(h => new { h.Id, h.Host, h.Port }).ToListAsync(ct);
        return
        [
            .. rows.OrderBy(h => h.Host, StringComparer.Ordinal).ThenBy(h => h.Port)
                .Select(h => new HomeHostRow(h.Id, h.Host, h.Port, new HomeHost(h.Host, h.Port).ToString())),
        ];
    }

    /// <summary>Whether the owner has allowed this host and port already.</summary>
    public Task<bool> IsAllowedAsync(HomeHost host, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(host);
        return db.AllowedHomeHosts.AnyAsync(h => h.Host == host.Host && h.Port == host.Port, ct);
    }

    /// <summary>
    /// Takes a permission back. The feeds that had it say at once that they cannot be read, and a read of one that is
    /// running is dropped; a request that has started can still go out. False when there is no such host.
    /// </summary>
    public async Task<bool> DisallowAsync(long hostId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // As the fetcher leaves a feed after its tenth blocked read; without this it would take days to show.
        await db.Feeds.Where(f => f.AllowedHomeHostId == hostId && f.Status != FeedStatus.Gone).ExecuteUpdateAsync(
            set => set
                .SetProperty(f => f.Status, FeedStatus.Failing)
                .SetProperty(f => f.LastErrorKind, "blocked")
                .SetProperty(f => f.ConsecutiveErrors, 10)
                .SetProperty(f => f.LockedUntil, (DateTimeOffset?)null),
            ct);
        // The links of the rest go with the host (on delete: set null).
        var removed = await db.AllowedHomeHosts.Where(h => h.Id == hostId).ExecuteDeleteAsync(ct) == 1;
        await transaction.CommitAsync(ct);
        return removed;
    }

    /// <summary>
    /// Stores the host and links the feed to it, due now. Ending the lease drops a read that runs without the
    /// permission, which would save its refusal over this. In the caller's transaction.
    /// </summary>
    private async Task LinkAsync(long feedId, HomeHost allow, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO allowed_home_hosts (host, port, created_at)
            VALUES ({allow.Host}, {allow.Port}, {now})
            ON CONFLICT (host, port) DO NOTHING
            """, ct);
        var hostId = await db.AllowedHomeHosts.Where(h => h.Host == allow.Host && h.Port == allow.Port)
            .Select(h => (long?)h.Id).SingleAsync(ct);
        await db.Feeds.Where(f => f.Id == feedId).ExecuteUpdateAsync(
            set => set
                .SetProperty(f => f.AllowedHomeHostId, hostId)
                .SetProperty(f => f.Status, FeedStatus.Active)
                .SetProperty(f => f.NextFetchAt, now)
                .SetProperty(f => f.FetchInterval, _firstInterval)
                .SetProperty(f => f.ConsecutiveErrors, 0)
                .SetProperty(f => f.LastErrorKind, (string?)null)
                .SetProperty(f => f.LockedUntil, (DateTimeOffset?)null),
            ct);
    }

    /// <summary>Stops following. False when the feed was not followed. The feed row stays.</summary>
    public async Task<bool> RemoveAsync(long feedId, CancellationToken ct) =>
        await db.Subscriptions.Where(s => s.FeedId == feedId).ExecuteDeleteAsync(ct) == 1;

    /// <summary>The displayed title of a followed feed, or null.</summary>
    public async Task<string?> FollowedTitleAsync(long feedId, CancellationToken ct)
    {
        var feed = await (
            from s in db.Subscriptions
            where s.FeedId == feedId
            join f in db.Feeds on s.FeedId equals f.Id
            select new { f.Title, f.SiteUrl, f.Url })
            .SingleOrDefaultAsync(ct);
        return feed is null ? null : FeedTitle.Display(feed.Title, feed.SiteUrl, feed.Url);
    }

    /// <summary>The displayed title of any feed. Only for an id taken from a verified Undo token.</summary>
    public async Task<string?> FeedTitleAsync(long feedId, CancellationToken ct)
    {
        var feed = await db.Feeds.Where(f => f.Id == feedId)
            .Select(f => new { f.Title, f.SiteUrl, f.Url })
            .SingleOrDefaultAsync(ct);
        return feed is null ? null : FeedTitle.Display(feed.Title, feed.SiteUrl, feed.Url);
    }

    /// <summary>Every followed feed, by displayed title.</summary>
    public async Task<IReadOnlyList<ExportRow>> ExportRowsAsync(CancellationToken ct)
    {
        var rows = await (
            from s in db.Subscriptions
            join f in db.Feeds on s.FeedId equals f.Id
            select new { f.Id, f.Url, f.Title, f.SiteUrl })
            .AsNoTracking()
            .ToListAsync(ct);
        return
        [
            .. rows
                .OrderBy(r => FeedTitle.Display(r.Title, r.SiteUrl, r.Url), StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Id)
                .Select(r => new ExportRow(r.Url, r.Title, r.SiteUrl)),
        ];
    }

    /// <summary>
    /// Follows each address in file order until the cap. No title and no site address are stored: an OPML file is text from
    /// outside, and a feed row outlives the follow, so a file must not put a misleading title on it. A fetch fills both.
    /// </summary>
    public async Task<ImportCounts> ImportAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AccountLock.TakeAsync(db, ct);
        var own = (await FollowedUrlsAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var chosen = new List<string>();
        int already = 0, over = 0;
        foreach (var url in canonicalUrls)
        {
            if (own.Contains(url))
            {
                already++;
            }
            else if (own.Count >= Max)
            {
                over++;
            }
            else
            {
                own.Add(url);
                chosen.Add(url);
            }
        }

        await InsertFeedsAndFollowAsync([.. chosen], ct);
        await transaction.CommitAsync(ct);
        return new ImportCounts(chosen.Count, already, over);
    }

    /// <summary>
    /// Follows every address that is not followed yet, or none: false when that would pass the cap. Runs in the
    /// caller's transaction, under the same lock as adding one feed, and fetches nothing.
    /// </summary>
    public async Task<bool> FollowAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
    {
        await AccountLock.TakeAsync(db, ct);
        var own = await FollowedUrlsAsync(ct);
        var added = canonicalUrls.Except(own, StringComparer.Ordinal).ToArray();
        if (added.Length > 0 && own.Count + added.Length > Max)
        {
            return false;
        }

        await InsertFeedsAndFollowAsync(added, ct);
        return true;
    }

    /// <summary>
    /// The missing feed rows go in one by one, in the order of their addresses: two writers of the same new
    /// addresses then wait for each other and never deadlock, whatever the order of their files. Insert only, as
    /// <see cref="EnsureFeedAsync"/>.
    /// </summary>
    private async Task EnsureFeedsAsync(string[] urls, CancellationToken ct)
    {
        foreach (var url in urls.Order(StringComparer.Ordinal))
        {
            await EnsureFeedAsync(url, null, null, ct);
        }
    }

    private Task<List<string>> FollowedUrlsAsync(CancellationToken ct) => (
            from s in db.Subscriptions
            join f in db.Feeds on s.FeedId equals f.Id
            select f.Url)
        .ToListAsync(ct);

    private async Task InsertFeedsAndFollowAsync(string[] urls, CancellationToken ct)
    {
        await EnsureFeedsAsync(urls, ct);
        foreach (var id in await db.Feeds.Where(f => urls.Contains(f.Url)).Select(f => f.Id).ToListAsync(ct))
        {
            await InsertSubscriptionAsync(id, ct);
        }
    }

    /// <summary>The one way a follow is written. In the caller's transaction.</summary>
    private async Task InsertSubscriptionAsync(long feedId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO subscriptions (feed_id, created_at)
            VALUES ({feedId}, {time.GetUtcNow()})
            ON CONFLICT DO NOTHING
            """, ct);
        await ReviveAsync(feedId, ct);
    }

    /// <summary>
    /// Sets a followed <c>gone</c> row back to <c>active</c>, due now: a gone feed is never fetched, so the follow would
    /// bring nothing. The fetcher decides anew: it moves the follow again, reads the feed, or marks it gone.
    /// </summary>
    private Task<int> ReviveAsync(long feedId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.Database.ExecuteSqlAsync(
            $"""
            UPDATE feeds
            SET status = 'active', next_fetch_at = {now}, fetch_interval = {_firstInterval}, consecutive_errors = 0, last_error_kind = NULL
            WHERE id = {feedId} AND status = 'gone'
            """, ct);
    }
}
