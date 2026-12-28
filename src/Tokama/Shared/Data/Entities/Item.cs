using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Fetching. Other writers: Pruning deletes. A guid is at most 500 characters; a longer guid is stored as
/// its SHA-256 hex, enforced by Fetching.
/// </summary>
public sealed class Item
{
    public long Id { get; set; }

    public long FeedId { get; set; }

    [SuppressMessage("Naming", "CA1720:Identifiers should not contain type names", Justification = "The column is the feed entry's guid.")]
    public string Guid { get; set; } = "";

    public string? Url { get; set; }

    public string? CanonicalUrl { get; set; }

    public string? Author { get; set; }

    public string Title { get; set; } = "";

    public string Text { get; set; } = "";

    public DateTimeOffset PublishedAt { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public byte[] ContentHash { get; set; } = [];
}

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.ToTable("items");
        builder.HasOne<Feed>().WithMany().HasForeignKey(x => x.FeedId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.FeedId, x.Guid }).IsUnique();
        builder.HasIndex(x => new { x.FeedId, x.FirstSeenAt });
        builder.HasIndex(x => x.FirstSeenAt);
    }
}
