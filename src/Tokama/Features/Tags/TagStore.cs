using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Shared.Interests;

namespace Tokama.Features.Tags;

/// <summary>A feed of a tag as its page shows it. <see cref="Host"/> is null when the host is already the title.</summary>
/// <param name="New">The file has it, and no chosen tag of the reader ever had it.</param>
public sealed record TagFeedRow(string Url, string Title, string? Host, bool InFeeds, bool New);

/// <summary>
/// Which starter tags are chosen. Choosing one copies its feeds to the reader's own, once; after that they are feeds like
/// any other, and nothing here takes one away. A tag that is no longer in the file is ignored and its row kept.
/// </summary>
public sealed class TagStore(TokamaDbContext db, TagCatalog catalog, TimeProvider time) : IStarterTopics
{
    /// <summary>A tag is a heading of the interests list, which holds 12.</summary>
    private const int _maxChosen = 12;

    /// <summary>The chosen tags that the file has, in its order.</summary>
    public async Task<IReadOnlyList<CatalogTag>> ChosenTagsAsync(CancellationToken ct)
    {
        var keys = await db.ChosenTags.Select(c => c.Key).ToListAsync(ct);
        return [.. catalog.Tags.Where(t => keys.Contains(t.Key))];
    }

    /// <summary>The tag of the file with this key, when it is a chosen one; else null.</summary>
    public async Task<CatalogTag?> ChosenTagAsync(string key, CancellationToken ct) =>
        catalog.Tags.FirstOrDefault(t => t.Key == key) is { } tag && await db.ChosenTags.AnyAsync(c => c.Key == key, ct)
            ? tag
            : null;

    /// <summary>For each chosen tag, how many new feeds its page has not shown yet.</summary>
    public async Task<IReadOnlyDictionary<string, int>> UnseenAsync(IReadOnlyList<CatalogTag> tags, CancellationToken ct)
    {
        var (rows, _, had) = await LookAsync(ct);
        return tags.ToDictionary(t => t.Key, t => t.Feeds.Except(had).Except(rows[t.Key].Seen).Count());
    }

    /// <summary>
    /// The feeds of a chosen tag, new ones first and then in the file's order. The new ones are marked as seen: they stay
    /// new here until they are added, and no longer count on <c>/feeds</c>.
    /// </summary>
    /// <param name="keepOrder">
    /// The page answers an add: a row that was new stays at the top until the next visit, so that no row moves under the
    /// pointer.
    /// </param>
    public async Task<IReadOnlyList<TagFeedRow>> OpenAsync(CatalogTag tag, bool keepOrder, CancellationToken ct)
    {
        var (rows, followed, had) = await LookAsync(ct);
        var row = rows[tag.Key];
        var fresh = tag.Feeds.Except(had).ToHashSet(StringComparer.Ordinal);
        string[] seen = keepOrder ? [.. row.Seen.Union(fresh)] : [.. tag.Feeds.Where(fresh.Contains)];
        if (!seen.ToHashSet(StringComparer.Ordinal).SetEquals(row.Seen))
        {
            row.Seen = seen;
            await db.SaveChangesAsync(ct);
        }

        var urls = tag.Feeds.ToArray();
        var titles = await db.Feeds.Where(f => urls.Contains(f.Url)).ToDictionaryAsync(f => f.Url, f => f.Title, ct);
        return
        [
            .. tag.Feeds.OrderByDescending(seen.Contains).Select(url =>
            {
                var host = new Uri(url).Host;
                host = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
                var title = titles.GetValueOrDefault(url);
                var unread = string.IsNullOrWhiteSpace(title);
                return new TagFeedRow(url, unread ? host : title!, unread ? null : host, followed.Contains(url), fresh.Contains(url));
            }),
        ];
    }

    /// <summary>
    /// Adds feeds of a chosen tag to the reader's own: the one at <paramref name="address"/>, or with null all new ones.
    /// The caller has checked that the address is one of this tag.
    /// </summary>
    /// <returns>How many the reader did not have yet; null, with nothing changed, when they would pass the limit.</returns>
    public async Task<int?> AddAsync(CatalogTag tag, string? address, IFeedCatalog feeds, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AccountLock.TakeAsync(db, ct);

        var (rows, followed, had) = await LookAsync(ct);
        var row = rows[tag.Key];
        string[] wanted = address is null ? [.. tag.Feeds.Except(had)] : [address];
        if (!await feeds.FollowAsync([.. wanted.Select(u => new Uri(u))], ct))
        {
            return null;
        }

        row.Feeds = [.. row.Feeds.Union(wanted)];
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return wanted.Count(u => !followed.Contains(u));
    }

    async Task<IReadOnlyList<StarterTag>> IStarterTopics.ChosenAsync(CancellationToken ct) =>
        [.. (await ChosenTagsAsync(ct)).Where(t => t.Topics.Length > 0).Select(t => new StarterTag(t.Key, t.Label, t.Topics))];

    public Task<bool> HasFeedsAsync(CancellationToken ct) => db.Subscriptions.AnyAsync(ct);

    /// <summary>
    /// Makes exactly the posted tags of the file the chosen ones; any other key is ignored. A newly chosen tag adds its
    /// feeds. A refusal changes nothing.
    /// </summary>
    /// <param name="feeds">Null when the Feeds feature is off: then no tag can be newly chosen.</param>
    /// <returns>Why nothing was changed, or null when it is done; and whether a tag was added.</returns>
    public async Task<(string? Refusal, bool Added)> SaveAsync(IReadOnlyList<string> keys, IFeedCatalog? feeds, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AccountLock.TakeAsync(db, ct);

        var chosen = (await ChosenTagsAsync(ct)).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var dropped = chosen.Where(k => !keys.Contains(k)).ToArray();
        await db.ChosenTags.Where(c => dropped.Contains(c.Key)).ExecuteDeleteAsync(ct);

        var added = feeds is null ? [] : catalog.Tags.Where(t => keys.Contains(t.Key) && !chosen.Contains(t.Key)).ToList();
        if (added.Count > 0 && chosen.Count - dropped.Length + added.Count > _maxChosen)
        {
            return ($"You can choose up to {_maxChosen} tags. Untick one first.", false);
        }

        // One tag at a time, so the refusal can name the one that does not fit.
        foreach (var tag in added)
        {
            if (!await feeds!.FollowAsync([.. tag.Feeds.Select(f => new Uri(f))], ct))
            {
                return ($"The feeds of {tag.Label} would take you over {feeds.Max} feeds.", false);
            }

            db.ChosenTags.Add(new ChosenTag { Key = tag.Key, Feeds = [.. tag.Feeds], ChosenAt = time.GetUtcNow() });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (null, added.Count > 0);
    }

    /// <summary>
    /// The chosen rows, which addresses of their tags the reader has, and which they ever had. An address is stored as
    /// soon as this sees the reader has it, however it came: once removed, it is then never new again. Feeds are removed
    /// on <c>/feeds</c>, whose card looks here each time it is shown.
    /// </summary>
    /// <remarks>
    /// Had: in the row of any chosen tag, because an update can move a feed from one tag to another. Its address is then
    /// stored in that tag's row too, so it stays when the first tag is unticked.
    /// </remarks>
    private async Task<(Dictionary<string, ChosenTag> Rows, IReadOnlySet<string> Followed, IReadOnlySet<string> Had)> LookAsync(
        CancellationToken ct)
    {
        var rows = await db.ChosenTags.ToDictionaryAsync(c => c.Key, ct);
        var tags = catalog.Tags.Where(t => rows.ContainsKey(t.Key)).ToList();
        var followed = await FollowedAsync([.. tags.SelectMany(t => t.Feeds)], ct);
        var had = rows.Values.SelectMany(r => r.Feeds).Concat(followed).ToHashSet(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            var row = rows[tag.Key];
            string[] unstored = [.. tag.Feeds.Where(had.Contains).Except(row.Feeds)];
            if (unstored.Length > 0)
            {
                row.Feeds = [.. row.Feeds, .. unstored];
            }
        }

        await db.SaveChangesAsync(ct);
        return (rows, followed, had);
    }

    /// <summary>Which of these addresses are in the reader's feeds.</summary>
    private async Task<IReadOnlySet<string>> FollowedAsync(IReadOnlyList<string> urls, CancellationToken ct)
    {
        var wanted = urls.ToArray();
        var found = await (
                from s in db.Subscriptions
                join f in db.Feeds on s.FeedId equals f.Id
                where wanted.Contains(f.Url)
                select f.Url)
            .ToListAsync(ct);
        return found.ToHashSet(StringComparer.Ordinal);
    }
}
