using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Notifications. One row or none. The settings page writes the choice. No row means <see cref="DigestReady"/> is true.
/// </summary>
public sealed class NotificationSetting
{
    public short Id { get; set; } = 1;

    /// <summary>Covers both "is ready" emails: the digest's and the weekly book's.</summary>
    public bool DigestReady { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class NotificationSettingConfiguration : IEntityTypeConfiguration<NotificationSetting>
{
    public void Configure(EntityTypeBuilder<NotificationSetting> builder)
    {
        builder.ToTable("notification_settings", table => table.HasCheckConstraint("ck_notification_settings_one_row", "id = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
    }
}
