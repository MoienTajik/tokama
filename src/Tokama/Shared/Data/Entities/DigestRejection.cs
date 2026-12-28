using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Digests.
/// </summary>
public sealed class DigestRejection
{
    public long DigestId { get; set; }

    /// <summary>0, 1 or 2.</summary>
    public short Round { get; set; }

    /// <summary>For example <c>quote_not_found</c>. A plain string: new kinds get added.</summary>
    public string Kind { get; set; } = "";

    public int Count { get; set; }
}

internal sealed class DigestRejectionConfiguration : IEntityTypeConfiguration<DigestRejection>
{
    public void Configure(EntityTypeBuilder<DigestRejection> builder)
    {
        builder.ToTable("digest_rejections");
        builder.HasKey(x => new { x.DigestId, x.Round, x.Kind });
        builder.HasOne<Digest>().WithMany().HasForeignKey(x => x.DigestId).OnDelete(DeleteBehavior.Cascade);
    }
}
