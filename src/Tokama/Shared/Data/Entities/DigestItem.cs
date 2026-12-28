using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Digests. One row for every item sent to the model.
/// </summary>
public sealed class DigestItem
{
    public long DigestId { get; set; }

    public long ItemId { get; set; }

    /// <summary>The model's 1-5 score; null when missing or invalid.</summary>
    public short? Score { get; set; }
}

internal sealed class DigestItemConfiguration : IEntityTypeConfiguration<DigestItem>
{
    public void Configure(EntityTypeBuilder<DigestItem> builder)
    {
        builder.ToTable("digest_items");
        builder.HasKey(x => new { x.DigestId, x.ItemId });
        builder.HasOne<Digest>().WithMany().HasForeignKey(x => x.DigestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.ItemId);
    }
}
