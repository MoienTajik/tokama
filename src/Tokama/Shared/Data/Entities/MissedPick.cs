using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Feedback. One row per "Should have picked".
/// </summary>
public sealed class MissedPick
{
    public long DigestId { get; set; }

    public long ItemId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class MissedPickConfiguration : IEntityTypeConfiguration<MissedPick>
{
    public void Configure(EntityTypeBuilder<MissedPick> builder)
    {
        builder.ToTable("missed_picks");
        builder.HasKey(x => new { x.DigestId, x.ItemId });
        builder.HasOne<DigestItem>().WithMany().HasForeignKey(x => new { x.DigestId, x.ItemId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
