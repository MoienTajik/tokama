using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Profiles (not built). Until then the only writer is Auth, which inserts one row with each new user.
/// One digest setup: an interests file, a schedule and its digests. The unique index on <c>user_id</c> keeps one
/// profile per user; only screens for several profiles may drop it.
/// </summary>
public sealed class Profile
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class ProfileConfiguration : IEntityTypeConfiguration<Profile>
{
    public void Configure(EntityTypeBuilder<Profile> builder)
    {
        builder.ToTable("profiles");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.UserId).IsUnique();
    }
}
