using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Shared.Email;

/// <summary>The connected mail account as pages and slices see it: without the password.</summary>
public sealed record MailAccountInfo(
    MailKind Kind, string Host, int Port, MailSecurity Security, string? UserName, string FromAddress, string ToAddress,
    string SiteAddress, DateTimeOffset ConnectedAt, DateTimeOffset UpdatedAt, DateTimeOffset? LastSentAt,
    DateTimeOffset? LastFailedAt, string? LastError);

public sealed class MailAccounts(TokamaDbContext db)
{
    /// <summary>Null while no account is connected.</summary>
    public Task<MailAccountInfo?> FindAsync(CancellationToken ct) =>
        db.MailAccounts
            .Select(a => new MailAccountInfo(
                a.Kind, a.Host, a.Port, a.Security, a.UserName, a.FromAddress, a.ToAddress, a.SiteAddress, a.ConnectedAt,
                a.UpdatedAt, a.LastSentAt, a.LastFailedAt, a.LastError))
            .SingleOrDefaultAsync(ct);
}
