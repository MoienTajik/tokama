using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Interests. The last answer to an offer on <c>/today</c> about one topic. Ratings up to this time
/// no longer count for a new offer. An answer that changed the list has the <c>saved_at</c> of the version it wrote.
/// </summary>
public sealed class InterestAnswer
{
    /// <summary>The topic's name in upper case (invariant).</summary>
    public string Topic { get; set; } = "";

    public DateTimeOffset AnsweredAt { get; set; }
}

internal sealed class InterestAnswerConfiguration : IEntityTypeConfiguration<InterestAnswer>
{
    public void Configure(EntityTypeBuilder<InterestAnswer> builder)
    {
        builder.ToTable("interest_answers");
        builder.HasKey(x => x.Topic);
    }
}
