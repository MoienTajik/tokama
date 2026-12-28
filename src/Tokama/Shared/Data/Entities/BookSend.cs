using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Books. One row is one email of a book to the reader's Kindle, and its id is part of the <c>Message-ID</c>.
/// The Kindle address is copied from <c>book_settings</c> when the row is written.
/// Also written by Notifications: disconnecting the mail account ends the sends that wait.
/// </summary>
public sealed class BookSend
{
    public long Id { get; set; }

    public long UserId { get; set; }

    /// <summary>Null once the reader deleted the book. The row stays, because it counts for the limit of a day.</summary>
    public long? BookId { get; set; }

    public BookSendKind Kind { get; set; }

    /// <summary>Null once the row has ended: the Kindle address is kept here only while it is needed.</summary>
    public string? ToAddress { get; set; }

    public BookSendStatus Status { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>A safe code, never a provider message. <c>stopped</c>: the reader ended it, and nothing went wrong.</summary>
    public string? LastError { get; set; }
}

public enum BookSendKind
{
    /// <summary>The automatic one, written when the book became ready. At most one for each book.</summary>
    Book,

    /// <summary>Asked for by hand.</summary>
    Again,
}

public enum BookSendStatus
{
    Pending,
    Sent,
    Failed,
}

internal sealed class BookSendConfiguration : IEntityTypeConfiguration<BookSend>
{
    public void Configure(EntityTypeBuilder<BookSend> builder)
    {
        builder.ToTable("book_sends");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Book>().WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(x => new { x.UserId, x.CreatedAt });
        builder.HasIndex(x => x.BookId);
        builder.HasIndex(x => x.BookId, "automatic").IsUnique().HasFilter("kind = 'book'").HasDatabaseName("ix_book_sends_automatic");
        builder.HasIndex(x => x.NextAttemptAt).HasFilter("status = 'pending'");
    }
}
