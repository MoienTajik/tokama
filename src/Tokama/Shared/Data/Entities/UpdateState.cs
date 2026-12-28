using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// What this installation knows about its own versions. One row, seeded with the schema. Owner: Updates.
/// <see cref="RunningVersion"/> is also what names the copy made before a migration.
/// </summary>
public sealed class UpdateState
{
    public short Id { get; set; }

    /// <summary>The released version that last ran, never 0.0.0.</summary>
    public string? RunningVersion { get; set; }

    public string? PreviousVersion { get; set; }

    public bool CheckEnabled { get; set; }

    /// <summary>When the last request was started. It is what holds the check to one a day.</summary>
    public DateTimeOffset? AskedAt { get; set; }

    public DateTimeOffset? AnsweredAt { get; set; }

    public DateTimeOffset? FailedAt { get; set; }

    public string? LatestVersion { get; set; }

    public DateTimeOffset? LatestPublishedAt { get; set; }

    /// <summary>Untrusted plain text, at most 4,000 characters.</summary>
    public string? LatestNotes { get; set; }
}

internal sealed class UpdateStateConfiguration : IEntityTypeConfiguration<UpdateState>
{
    public void Configure(EntityTypeBuilder<UpdateState> builder)
    {
        builder.ToTable("updates", table => table.HasCheckConstraint("ck_updates_one_row", "id = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasData(new UpdateState { Id = 1, CheckEnabled = true });
    }
}
