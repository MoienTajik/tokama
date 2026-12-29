using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// A release of Tokama as GitHub last listed it, also the one that runs and older ones. Each good answer replaces them
/// all. Owner: Updates.
/// </summary>
public sealed class Release
{
    /// <summary>Three numbers. Text, so never order by it in the database: see <c>AppVersion.Order</c>.</summary>
    public required string Version { get; set; }

    public DateTimeOffset PublishedAt { get; set; }

    /// <summary>Untrusted plain text, at most 4,000 characters.</summary>
    public required string Notes { get; set; }
}

internal sealed class ReleaseConfiguration : IEntityTypeConfiguration<Release>
{
    public void Configure(EntityTypeBuilder<Release> builder)
    {
        builder.ToTable("releases");
        builder.HasKey(x => x.Version);
    }
}
