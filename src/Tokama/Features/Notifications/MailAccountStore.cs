using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Shared.Secrets;

namespace Tokama.Features.Notifications;

internal enum MailSave
{
    Saved,

    /// <summary>The stored password was to be kept, and the account is no longer the one the form was about.</summary>
    PasswordNeeded,

    /// <summary>Another save or a disconnect came in between: nothing is written.</summary>
    Overtaken,
}

/// <summary>Writes <c>mail_account</c>. It encrypts a new password and never reads a stored one.</summary>
public sealed class MailAccountStore(TokamaDbContext db, ISecretProtector secrets, TimeProvider time)
{
    private const int _messageTagBytes = 8;

    /// <summary>What a test of a form that isn't stored yet sends with.</summary>
    internal async Task<MailServer> ServerAsync(MailCandidate candidate, CancellationToken ct)
    {
        var tag = await db.MailAccounts.Select(a => a.MessageTag).SingleOrDefaultAsync(ct)
            ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(_messageTagBytes));
        return new MailServer(
            candidate.Host, candidate.Port, candidate.Security, candidate.UserName, candidate.Password, candidate.From, tag);
    }

    /// <summary>
    /// Writes the account whose test email went out. A change keeps when it was connected and its message tag.
    /// </summary>
    internal async Task<MailSave> SaveAsync(MailCandidate candidate, MailServer tested, CancellationToken ct)
    {
        var now = time.GetDbNow();
        var account = await db.MailAccounts.SingleOrDefaultAsync(ct);
        if (candidate.KeepsPassword && (account?.Password is null || account.Host != candidate.Host || account.Port != candidate.Port
            || account.Security != candidate.Security || account.UserName != candidate.UserName))
        {
            return MailSave.PasswordNeeded;
        }

        if (account is null)
        {
            account = new MailAccount { MessageTag = tested.MessageTag, ConnectedAt = now };
            db.MailAccounts.Add(account);
        }

        account.Kind = candidate.Kind;
        account.Host = candidate.Host;
        account.Port = candidate.Port;
        account.Security = candidate.Security;
        account.UserName = candidate.UserName;
        if (!candidate.KeepsPassword)
        {
            account.Password = candidate.Password is { } password ? secrets.Protect(SecretNames.MailPassword, password) : null;
        }

        account.FromAddress = candidate.From;
        account.ToAddress = candidate.To;
        account.SiteAddress = candidate.Origin;
        account.UpdatedAt = now;
        // The test just went out.
        account.LastSentAt = now;
        account.LastError = null;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(e))
        {
            return MailSave.Overtaken;
        }

        return MailSave.Saved;
    }

    /// <summary>The account and its password go, and the emails that waited for it.</summary>
    public async Task DisconnectAsync(CancellationToken ct)
    {
        await db.MailAccounts.ExecuteDeleteAsync(ct);
        await db.Notifications.Where(n => n.Status == NotificationStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.Status, NotificationStatus.Cancelled), ct);
        // As the Books slice ends a send the reader stopped. Left waiting, an old book would go out after a reconnect.
        await db.BookSends.Where(s => s.Status == BookSendStatus.Pending)
            .ExecuteUpdateAsync(
                set => set.SetProperty(s => s.Status, BookSendStatus.Failed).SetProperty(s => s.LastError, "stopped")
                    .SetProperty(s => s.ToAddress, (string?)null),
                ct);
    }

    /// <summary>Whether books go to a Kindle, so that disconnecting stops them too.</summary>
    public Task<bool> BooksGoToKindleAsync(long userId, CancellationToken ct) =>
        db.BookSettings.AnyAsync(s => s.UserId == userId && s.Enabled && s.KindleAddress != null, ct);

    /// <summary>Whether an email that failed is still to be tried again.</summary>
    public async Task<bool> IsTryingAsync(CancellationToken ct) =>
        await db.Notifications.AnyAsync(n => n.Status == NotificationStatus.Pending && n.Attempts > 0, ct)
        || await db.BookSends.AnyAsync(s => s.Status == BookSendStatus.Pending && s.Attempts > 0, ct);
}
