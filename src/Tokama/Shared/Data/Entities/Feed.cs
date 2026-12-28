using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Feeds (inserts). Other writers: Fetching updates fetch state, <c>title</c>, <c>site_url</c> and
/// <c>url</c>; Pruning sets <c>orphaned_at</c> and deletes. Feeds also sets a <c>gone</c> row back to <c>active</c>
/// after it has fetched that feed itself, and alone writes <see cref="AllowedHomeHostId"/>: with it, when the owner
/// allows a feed on their own network, the fetch state, so that the feed is read at once or no longer.
/// </summary>
public sealed class Feed
{
    public long Id { get; set; }

    public string Url { get; set; } = "";

    public string? SiteUrl { get; set; }

    public string? Title { get; set; }

    public FeedStatus Status { get; set; }

    public string? Etag { get; set; }

    public string? LastModified { get; set; }

    public DateTimeOffset NextFetchAt { get; set; }

    public TimeSpan FetchInterval { get; set; }

    public int ConsecutiveErrors { get; set; }

    /// <summary>The kind only, never raw error text.</summary>
    public string? LastErrorKind { get; set; }

    public DateTimeOffset? LastFetchedAt { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>
    /// Set by the first daily pass of Pruning that finds nobody following the feed, cleared by the next pass once it is
    /// followed again.
    /// </summary>
    public DateTimeOffset? OrphanedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Set only when the owner typed this feed's address and allowed it to be read from their own network. The fetcher
    /// takes its permission from here and never by comparing addresses: an address from a file or a feed could name the
    /// same host.
    /// </summary>
    public long? AllowedHomeHostId { get; set; }
}

public enum FeedStatus
{
    Active,
    Failing,
    Gone,
}

internal sealed class FeedConfiguration : IEntityTypeConfiguration<Feed>
{
    public void Configure(EntityTypeBuilder<Feed> builder)
    {
        builder.ToTable("feeds");
        builder.HasIndex(x => x.Url).IsUnique();
        builder.HasIndex(x => x.NextFetchAt).HasFilter("status <> 'gone'");
        builder.HasOne<AllowedHomeHost>().WithMany().HasForeignKey(x => x.AllowedHomeHostId).OnDelete(DeleteBehavior.SetNull);
    }
}
