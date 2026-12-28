using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// A starter tag that was chosen. The tag itself is in the app's file of starter tags; its feeds were copied to the
/// subscriptions then. Owner: Tags.
/// </summary>
public sealed class ChosenTag
{
    public string Key { get; set; } = "";

    /// <summary>
    /// The canonical addresses of the tag that the reader was given or had: when it was chosen, and since. None of them is
    /// news again after the reader removes it.
    /// </summary>
    public string[] Feeds { get; set; } = [];

    /// <summary>
    /// Addresses of a later file that the tag's page has shown as new: they count no longer as news on <c>/feeds</c>.
    /// </summary>
    public string[] Seen { get; set; } = [];

    public DateTimeOffset ChosenAt { get; set; }
}

internal sealed class ChosenTagConfiguration : IEntityTypeConfiguration<ChosenTag>
{
    public void Configure(EntityTypeBuilder<ChosenTag> builder)
    {
        builder.ToTable("chosen_tags");
        builder.HasKey(x => x.Key);
    }
}
