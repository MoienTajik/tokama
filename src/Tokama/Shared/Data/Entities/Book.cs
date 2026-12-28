using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>Owner: Books. One weekly book, kept until the reader deletes it.</summary>
public sealed class Book
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public BookStatus Status { get; set; }

    /// <summary>The book time it is for, not the time of the run. Every try takes the pieces of this moment.</summary>
    public DateTimeOffset DueAt { get; set; }

    /// <summary>The reader's local date of <see cref="DueAt"/>.</summary>
    public DateOnly BookDate { get; set; }

    public string? Title { get; set; }

    public string? Opening { get; set; }

    /// <summary>The file name of the cover photo, written once when the book becomes ready. Null: no cover picture.</summary>
    public string? Cover { get; set; }

    /// <summary>The chapters, after every check: <c>{"chapters": [...]}</c>.</summary>
    public string? Content { get; set; }

    public int Words { get; set; }

    /// <summary>Why it failed: a safe code, never a provider message.</summary>
    public string? Problem { get; set; }

    public short Attempts { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadyAt { get; set; }

    public string? Provider { get; set; }

    public string? Model { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int CacheReadTokens { get; set; }

    public int CacheWriteTokens { get; set; }

    public decimal CostUsd { get; set; }
}

public enum BookStatus
{
    Writing,
    Ready,
    Failed,
}

internal sealed class BookConfiguration : IEntityTypeConfiguration<Book>
{
    public void Configure(EntityTypeBuilder<Book> builder)
    {
        builder.ToTable("books");
        builder.Property(x => x.Content).HasColumnType("jsonb");
        builder.Property(x => x.CostUsd).HasPrecision(12, 6);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.UserId, x.BookDate }).IsUnique();
    }
}
