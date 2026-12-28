using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Interests. Current interests (every slice uses this rule): the row with the greatest <c>saved_at</c>,
/// ties broken by the greatest <c>id</c>.
/// </summary>
public sealed class Interest
{
    public long Id { get; set; }

    public string Text { get; set; } = "";

    public DateTimeOffset SavedAt { get; set; }
}

internal sealed class InterestConfiguration : IEntityTypeConfiguration<Interest>
{
    public void Configure(EntityTypeBuilder<Interest> builder)
    {
        builder.ToTable("interests");
        builder.HasIndex(x => x.SavedAt);
    }
}
