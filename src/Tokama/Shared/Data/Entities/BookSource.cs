using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Books. A piece that a ready book was written from, with the book's own copy of its title and link, so that the
/// book outlives the save, the pick and the item. A piece with a row here is in no other book.
/// </summary>
public sealed class BookSource
{
    public long BookId { get; set; }

    /// <summary>1-based. The book's content points at it.</summary>
    public short Number { get; set; }

    public BookPieceKind Kind { get; set; }

    /// <summary>The save's or the pick's id. No foreign key.</summary>
    public long SourceId { get; set; }

    public string Title { get; set; } = "";

    public string? Url { get; set; }

    public string Site { get; set; } = "";

    /// <summary>Tokama added this pick to a thin week: the reader did not choose it.</summary>
    public bool Filled { get; set; }
}

/// <summary>Also used by <see cref="BookExclusion"/>.</summary>
public enum BookPieceKind
{
    Save,
    Pick,
}

internal sealed class BookSourceConfiguration : IEntityTypeConfiguration<BookSource>
{
    public void Configure(EntityTypeBuilder<BookSource> builder)
    {
        builder.ToTable("book_sources");
        builder.HasKey(x => new { x.BookId, x.Number });
        builder.Property(x => x.Filled).HasDefaultValue(false);
        builder.HasOne<Book>().WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Cascade);
    }
}
