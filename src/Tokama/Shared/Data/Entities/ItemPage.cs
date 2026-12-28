using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// The article page of an item of a teaser feed. Owner: Fetching; nobody else reads it yet. A row waits while
/// <see cref="CheckedAt"/> is null. It goes away with its item.
/// </summary>
public sealed class ItemPage
{
    public long ItemId { get; set; }

    /// <summary>The item's feed: an item never changes it.</summary>
    public long FeedId { get; set; }

    public DateTimeOffset DueAt { get; set; }

    /// <summary>The token of the claim that reads the page: its two writes must find it. Never read as a time.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>Written as <see cref="ItemPageState.Failed"/> by the claim, so a page that never comes back has a result.</summary>
    public ItemPageState? State { get; set; }

    /// <summary>The main text of a kept page, at most 3,000 characters. Never shown and never logged.</summary>
    public string? Text { get; set; }

    public DateTimeOffset? CheckedAt { get; set; }
}

public enum ItemPageState
{
    Kept,
#pragma warning disable CA1720 // A short page, not the number type: the stored value is "short".
    Short,
#pragma warning restore CA1720
    Paywalled,

    /// <summary>The site said no to this page: a robots.txt that was read and forbids it, or a 401, 402, 403 or 451.</summary>
    Refused,
    Failed,

    /// <summary>
    /// No answer about this page: it was not asked for (a quiet, the daily limit of the host, a robots.txt that could not be
    /// read), or the site answered 429.
    /// </summary>
    Skipped,
}

internal sealed class ItemPageConfiguration : IEntityTypeConfiguration<ItemPage>
{
    public void Configure(EntityTypeBuilder<ItemPage> builder)
    {
        builder.ToTable("item_pages");
        builder.HasKey(x => x.ItemId);
        builder.Property(x => x.ItemId).ValueGeneratedNever();
        builder.HasOne<Item>().WithOne().HasForeignKey<ItemPage>(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.FeedId, x.CheckedAt });
        builder.HasIndex(x => new { x.DueAt, x.ItemId }).HasFilter("checked_at IS NULL");
    }
}
