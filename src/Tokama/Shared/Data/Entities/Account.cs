using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Auth. The one person's password. The row always exists and its id is always 1; no password means
/// <see cref="PasswordHash"/> is null, so that setup closes with one conditional update.
/// </summary>
public sealed class Account
{
    public const short OnlyId = 1;

    public short Id { get; set; } = OnlyId;

    /// <summary>PBKDF2, in the format of ASP.NET Core's password hasher. Null until setup, and after a reset.</summary>
    public string? PasswordHash { get; set; }

    /// <summary><c>SessionStamp</c>. Null exactly while there is no password. Never seeded.</summary>
    public string? SessionStamp { get; set; }
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("account", table =>
        {
            table.HasCheckConstraint("ck_account_one_row", "id = 1");
            table.HasCheckConstraint("ck_account_stamp_with_password", "(password_hash IS NULL) = (session_stamp IS NULL)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasData(new Account());
    }
}
