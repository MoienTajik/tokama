using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>Owner: Books. A piece the reader took out, or that a deleted book had used: it is in no later book.</summary>
public sealed class BookExclusion
{
    public BookPieceKind Kind { get; set; }

    /// <summary>The save's or the pick's id. No foreign key.</summary>
    public long SourceId { get; set; }
}

internal sealed class BookExclusionConfiguration : IEntityTypeConfiguration<BookExclusion>
{
    public void Configure(EntityTypeBuilder<BookExclusion> builder)
    {
        builder.ToTable("book_exclusions");
        builder.HasKey(x => new { x.Kind, x.SourceId });
    }
}
