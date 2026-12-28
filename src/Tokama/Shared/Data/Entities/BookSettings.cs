using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Books. The weekly book's choices and state. One row, or none: then the book is off and the offer was not
/// answered.
/// </summary>
public sealed class BookSettings
{
    public short Id { get; set; } = 1;

    public bool Enabled { get; set; }

    /// <summary>ISO weekday, 1 = Monday ... 7 = Sunday.</summary>
    public short DayOfWeek { get; set; }

    /// <summary>In the time zone of the reader's schedule.</summary>
    public TimeOnly LocalTime { get; set; }

    /// <summary>3, 5, 10 or 15 pieces.</summary>
    public short Minimum { get; set; }

    /// <summary>When the reader answered the offer on Today, or turned the book on without it. It is not shown again.</summary>
    public DateTimeOffset? OfferedAt { get; set; }

    /// <summary>When the worker comes next: the next book time or, while <see cref="Retrying"/>, a failed book's next try. Null while the book is off.</summary>
    public DateTimeOffset? NextAt { get; set; }

    /// <summary><see cref="NextAt"/> is the next automatic try of the newest book, which failed.</summary>
    public bool Retrying { get; set; }

    /// <summary>The day of the last book, whatever became of it. The next one is for a day at least a week later.</summary>
    public DateOnly? LastBookDay { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>The last book time that gave no book, because there were too few pieces.</summary>
    public DateTimeOffset? LastSkippedAt { get; set; }

    /// <summary>Why that time gave no book. It is stored: the pieces and picks of that moment change afterwards.</summary>
    public BookSkipReason LastSkippedReason { get; set; }

    /// <summary>When the reader pressed "Try again now", in the last 24 hours.</summary>
    public List<DateTimeOffset> AskedAt { get; set; } = [];

    /// <summary>When a run that may call the provider started, in the last 24 hours, however it was started.</summary>
    public List<DateTimeOffset> RunStarts { get; set; } = [];

    /// <summary>The reader's Send to Kindle address. Null: no book is sent.</summary>
    public string? KindleAddress { get; set; }
}

public enum BookSkipReason
{
    /// <summary>Fewer than 2 pieces of the reader's own.</summary>
    Own,

    /// <summary>None of the reader's own pieces has a text.</summary>
    Text,

    /// <summary>Enough of their own to fill up, and too few picks.</summary>
    Picks,
}

internal sealed class BookSettingsConfiguration : IEntityTypeConfiguration<BookSettings>
{
    public void Configure(EntityTypeBuilder<BookSettings> builder)
    {
        builder.ToTable("book_settings", table => table.HasCheckConstraint("ck_book_settings_one_row", "id = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        // BookStore inserts the row with plain SQL, which names none of these columns.
        builder.Property(x => x.Retrying).HasDefaultValue(false);
        builder.Property(x => x.LastSkippedReason).HasDefaultValue(BookSkipReason.Own);
        builder.Property(x => x.AskedAt).HasDefaultValueSql("'[]'");
        builder.Property(x => x.RunStarts).HasDefaultValueSql("'[]'");
        // The times in a list are stored as every other time is.
        builder.PrimitiveCollection(x => x.AskedAt).ElementType().HasConversion<MicrosecondsConverter>();
        builder.PrimitiveCollection(x => x.RunStarts).ElementType().HasConversion<MicrosecondsConverter>();
        builder.HasIndex(x => x.NextAt).HasFilter("next_at IS NOT NULL");
    }
}
