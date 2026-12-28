using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Notifications. One row is one email that is due, and the unique indexes
/// on kind and digest and on kind and book mean it is created once. <see cref="LastError"/> holds a safe code, never a provider message.
/// </summary>
public sealed class Notification
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public NotificationKind Kind { get; set; }

    /// <summary>The digest that anchors the email. Every kind has one but <see cref="NotificationKind.BookReady"/>.</summary>
    public long? DigestId { get; set; }

    /// <summary>Set for <see cref="NotificationKind.BookReady"/> only. A row has a digest or a book, never both.</summary>
    public long? BookId { get; set; }

    public NotificationStatus Status { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public string? LastError { get; set; }
}

public enum NotificationKind
{
    DigestReady,
    DigestFailed,
    KeyInvalid,
    BookReady,
}

public enum NotificationStatus
{
    Pending,
    Sent,
    Failed,

    /// <summary>No longer true when it was to be sent. Nothing went wrong.</summary>
    Cancelled,
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications", t => t.HasCheckConstraint("ck_notifications_digest_or_book", "num_nonnulls(digest_id, book_id) = 1"));
        builder.HasKey(x => x.Id);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Digest>().WithMany().HasForeignKey(x => x.DigestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Book>().WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.Kind, x.DigestId }).IsUnique();
        builder.HasIndex(x => new { x.Kind, x.BookId }).IsUnique();
        builder.HasIndex(x => x.NextAttemptAt).HasFilter("status = 'pending'");
    }
}
