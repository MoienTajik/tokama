using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Notifications. The settings page writes the choice. No row means <see cref="DigestReady"/> is true.
/// </summary>
public sealed class NotificationSetting
{
    public long UserId { get; set; }

    /// <summary>Covers both "is ready" emails: the digest's and the weekly book's.</summary>
    public bool DigestReady { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class NotificationSettingConfiguration : IEntityTypeConfiguration<NotificationSetting>
{
    public void Configure(EntityTypeBuilder<NotificationSetting> builder)
    {
        builder.ToTable("notification_settings");
        builder.HasKey(x => x.UserId);
        builder.Property(x => x.UserId).ValueGeneratedNever();
        builder.HasOne<User>().WithOne().HasForeignKey<NotificationSetting>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
