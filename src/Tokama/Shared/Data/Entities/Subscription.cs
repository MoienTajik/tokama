using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// A followed feed. Owner: Feeds. Other writers: Fetching moves a row to another feed after a permanent redirect.
/// </summary>
public sealed class Subscription
{
    public long FeedId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        builder.ToTable("subscriptions");
        builder.HasKey(x => x.FeedId);
        builder.HasOne<Feed>().WithMany().HasForeignKey(x => x.FeedId).OnDelete(DeleteBehavior.Restrict);
    }
}
