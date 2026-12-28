using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Feedback.
/// </summary>
public sealed class PickState
{
    public long PickId { get; set; }

    public PickRating? Rating { get; set; }

    public RatingReason? Reason { get; set; }

    public DateTimeOffset? RatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}

public enum PickRating
{
    WorthIt,
    NotInterested,
}

/// <summary>Also used by <see cref="FeedbackEvent"/>.</summary>
public enum RatingReason
{
    OffTopic,
    Shallow,
    Duplicate,
    AlreadyKnew,
}

internal sealed class PickStateConfiguration : IEntityTypeConfiguration<PickState>
{
    public void Configure(EntityTypeBuilder<PickState> builder)
    {
        builder.ToTable("pick_states");
        builder.HasKey(x => x.PickId);
        builder.Property(x => x.PickId).ValueGeneratedNever();
        builder.HasOne<Pick>().WithOne().HasForeignKey<PickState>(x => x.PickId).OnDelete(DeleteBehavior.Cascade);
    }
}
