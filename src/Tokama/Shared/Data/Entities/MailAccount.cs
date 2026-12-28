using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Notifications. Other writer: the sender in <c>Shared/Email</c>, the three <c>Last*</c> columns only. The one
/// mail account Tokama sends from: the row exists only while an account is connected, and its id is always 1.
/// </summary>
public sealed class MailAccount
{
    public const short OnlyId = 1;

    public short Id { get; set; } = OnlyId;

    public MailKind Kind { get; set; }

    public string Host { get; set; } = "";

    public int Port { get; set; }

    public MailSecurity Security { get; set; }

    /// <summary>Null: the server takes mail without sign-in.</summary>
    public string? UserName { get; set; }

    /// <summary>Protected under <c>SecretNames.MailPassword</c>. Null when <see cref="UserName"/> is.</summary>
    public byte[]? Password { get; set; }

    public string FromAddress { get; set; } = "";

    public string ToAddress { get; set; } = "";

    /// <summary>The address the owner opens Tokama at. Links in emails start with it.</summary>
    public string SiteAddress { get; set; } = "";

    /// <summary>16 random hex characters, part of every <c>Message-ID</c>: no two installations share one.</summary>
    public string MessageTag { get; set; } = "";

    /// <summary>Emails are only about what finished after this.</summary>
    public DateTimeOffset ConnectedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? LastSentAt { get; set; }

    public DateTimeOffset? LastFailedAt { get; set; }

    /// <summary>A safe code, never the server's words.</summary>
    public string? LastError { get; set; }
}

public enum MailKind
{
    Icloud,
    Gmail,
    Other,
}

public enum MailSecurity
{
    /// <summary>The connection starts in plain text and must change to TLS before anything else.</summary>
    Starttls,

    /// <summary>TLS from the start.</summary>
    Tls,

    /// <summary>No TLS: only to a server on the home network.</summary>
    None,
}

internal sealed class MailAccountConfiguration : IEntityTypeConfiguration<MailAccount>
{
    public void Configure(EntityTypeBuilder<MailAccount> builder)
    {
        builder.ToTable("mail_account", table => table.HasCheckConstraint("ck_mail_account_one_row", "id = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        // Two saves at once must not mix the server of one with the password of the other.
        builder.Property(x => x.UpdatedAt).IsConcurrencyToken();
    }
}
