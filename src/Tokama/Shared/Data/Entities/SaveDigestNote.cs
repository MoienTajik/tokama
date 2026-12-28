using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Saves. What the digest says about one save, written on the user's own key. A row with a
/// <see cref="DueAt"/> is work that is left to do; a failed one is queued again when the reader asks.
/// </summary>
public sealed class SaveDigestNote
{
    /// <summary>The <see cref="ErrorKind"/> of a save whose text was deleted before its note was written.</summary>
    public const string TextRemoved = "text_removed";

    public long SaveId { get; set; }

    public SaveNoteStatus Status { get; set; }

    public string? ErrorKind { get; set; }

    public string? Summary { get; set; }

    /// <summary><c>[{"point": "…", "quote": "…"}]</c>; each quote is in the saved text.</summary>
    public string? Points { get; set; }

    public SaveVerdict? Verdict { get; set; }

    public string? VerdictWhy { get; set; }

    public string? Provider { get; set; }

    public string? Model { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int CacheReadTokens { get; set; }

    public int CacheWriteTokens { get; set; }

    public decimal CostUsd { get; set; }

    /// <summary>
    /// When the last result was written: an ok note, or a failed one that was paid. All of <see cref="CostUsd"/> counts
    /// in this month.
    /// </summary>
    public DateTimeOffset? WrittenAt { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>Counted before a run calls the provider, so that no run can pay for more calls than the limit.</summary>
    public short Attempts { get; set; }

    /// <summary>How often the reader asked for a failed note again.</summary>
    public short Retries { get; set; }
}

public enum SaveNoteStatus
{
    Pending,
    Ok,
    Failed,
}

/// <summary>Whether the full piece is worth reading, or the summary covers it.</summary>
public enum SaveVerdict
{
    Read,
    Summary,
}

internal sealed class SaveDigestNoteConfiguration : IEntityTypeConfiguration<SaveDigestNote>
{
    public void Configure(EntityTypeBuilder<SaveDigestNote> builder)
    {
        builder.ToTable("save_digest_notes");
        builder.HasKey(x => x.SaveId);
        builder.Property(x => x.SaveId).ValueGeneratedNever();
        builder.Property(x => x.Points).HasColumnType("jsonb");
        builder.Property(x => x.InputTokens).HasDefaultValue(0);
        builder.Property(x => x.OutputTokens).HasDefaultValue(0);
        builder.Property(x => x.CacheReadTokens).HasDefaultValue(0);
        builder.Property(x => x.CacheWriteTokens).HasDefaultValue(0);
        builder.Property(x => x.CostUsd).HasPrecision(12, 6).HasDefaultValue(0m);
        builder.Property(x => x.Attempts).HasDefaultValue((short)0);
        builder.Property(x => x.Retries).HasDefaultValue((short)0);
        builder.HasIndex(x => x.DueAt).HasFilter("due_at IS NOT NULL");
        builder.HasOne<Save>().WithOne().HasForeignKey<SaveDigestNote>(x => x.SaveId).OnDelete(DeleteBehavior.Cascade);
    }
}
