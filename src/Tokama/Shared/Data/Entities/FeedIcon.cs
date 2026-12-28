using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// The site icon of a feed. Owner: Icons. Feeds and DigestPage read <c>feed_id</c> and <c>version</c> only: a page never
/// loads <c>content</c>. It goes away with its feed.
/// </summary>
public sealed class FeedIcon
{
    public long FeedId { get; set; }

    /// <summary>The checked bytes. This, <see cref="Format"/> and <see cref="Version"/> are all null or all set.</summary>
    public byte[]? Content { get; set; }

    public FeedIconFormat? Format { get; set; }

    /// <summary>16 random hex characters, part of the icon's address. New only when <see cref="Content"/> changes.</summary>
    public string? Version { get; set; }

    public DateTimeOffset NextCheckAt { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }
}

public enum FeedIconFormat
{
    Png,
    Ico,
    Jpeg,
}

internal sealed class FeedIconConfiguration : IEntityTypeConfiguration<FeedIcon>
{
    public void Configure(EntityTypeBuilder<FeedIcon> builder)
    {
        builder.ToTable("feed_icons");
        builder.HasKey(x => x.FeedId);
        builder.Property(x => x.FeedId).ValueGeneratedNever();
        builder.HasOne<Feed>().WithOne().HasForeignKey<FeedIcon>(x => x.FeedId).OnDelete(DeleteBehavior.Cascade);
    }
}
