using System.Data.Common;
using Microsoft.Extensions.Logging;
using Tokama.Features.Notifications.Content;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;

namespace Tokama.Features.Notifications;

/// <summary>
/// One pass: writes a row for each email that is due, then claims rows and sends them. One row is one email, and its id
/// is part of the <c>Message-ID</c>, so that many mailboxes show a second copy once.
/// </summary>
internal sealed class NotificationRunner(
    NotificationStore store,
    MailAccounts accounts,
    WorkClaimer claimer,
    IEmailSender sender,
    TimeProvider time,
    ILogger<NotificationRunner> logger)
{
    private const int _batch = 10;

    /// <summary>A day later the news is old.</summary>
    private static readonly TimeSpan _giveUpAfter = TimeSpan.FromHours(23);

    /// <summary>Longer than a whole batch: an email has 30 seconds.</summary>
    private static readonly TimeSpan _lease = TimeSpan.FromMinutes(10);

    private static readonly ClaimSpec _claim = new("notifications", "id", "next_attempt_at", "locked_until", "status = 'pending'");

    /// <returns>true when a row was claimed.</returns>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        await store.AddDueAsync(ct);
        var claims = await claimer.ClaimAsync(_claim, _batch, _lease, ct);
        foreach (var claim in claims)
        {
            await ProcessAsync(claim, ct);
        }

        return claims.Count > 0;
    }

    private async Task ProcessAsync(WorkClaim claim, CancellationToken ct)
    {
        if (await store.GetAsync(claim.Id, ct) is not { } row)
        {
            return;
        }

        var deadline = row.CreatedAt + _giveUpAfter;
        if (time.GetUtcNow() >= deadline)
        {
            row.Status = NotificationStatus.Failed;
            row.LastError = "expired";
            await SaveAsync(claim, row);
            return;
        }

        EmailResult? result;
        try
        {
            result = await SendAsync(row, ct);
        }
#pragma warning disable CA1031 // One row that cannot be built must not stop the others. The database and shutdown do.
        catch (Exception e) when (e is not (OperationCanceledException or DbException))
#pragma warning restore CA1031
        {
            logger.BuildFailed(e, row.Id);
            result = new EmailResult(EmailOutcome.Retry, EmailErrors.Internal);
        }

        switch (result?.Outcome)
        {
            case null:
                row.Status = NotificationStatus.Cancelled;
                break;
            case EmailOutcome.Sent:
                row.Status = NotificationStatus.Sent;
                row.SentAt = time.GetUtcNow();
                row.LastError = null;
                break;
            case EmailOutcome.Failed:
                row.Status = NotificationStatus.Failed;
                row.LastError = result.ErrorName;
                break;
            default:
                row.Attempts++;
                row.LastError = result.ErrorName;
                var wait = Backoff(row.Attempts);

                if (wait >= deadline - time.GetUtcNow())
                {
                    row.Status = NotificationStatus.Failed;
                }
                else
                {
                    row.NextAttemptAt = time.GetUtcNow() + wait;
                }

                break;
        }

        await SaveAsync(claim, row);
    }

    /// <returns>Null when the email is no longer true, so nothing was sent.</returns>
    private async Task<EmailResult?> SendAsync(Notification row, CancellationToken ct)
    {
        if (await BuildAsync(row, ct) is not { } message)
        {
            return null;
        }

        // The last read before the send: the reader may have turned email off or fixed the problem a moment ago.
        return await store.IsStillTrueAsync(row, ct) ? await sender.SendAsync(message, ct) : null;
    }

    private async Task<EmailMessage?> BuildAsync(Notification row, CancellationToken ct)
    {
        if (await accounts.FindAsync(ct) is not { } account)
        {
            return null;
        }

        var site = new Uri(account.SiteAddress);
        Email email;
        switch (row.Kind)
        {
            case NotificationKind.DigestReady:
                email = Emails.Ready(await store.DigestAsync(row.UserId, row.DigestId!.Value, ct), site);
                break;
            case NotificationKind.BookReady:
                if (await store.BookAsync(row, ct) is not { } book)
                {
                    return null;
                }

                email = Emails.BookReady(book, site);
                break;
            case NotificationKind.KeyInvalid:
                email = Emails.KeyInvalid(await store.KeyInvalidReasonAsync(ct), site);
                break;
            default:
                email = Emails.DigestFailed(await store.ErrorKindAsync(row.DigestId!.Value, ct), site);
                break;
        }

        return new EmailMessage(
            $"tokama-notification-{row.Id}", account.ToAddress, email.Subject, EmailLayout.Text(email), EmailLayout.Html(email));
    }

    // Not cancelled: an email that went out and isn't noted would go out again.
    private async Task SaveAsync(WorkClaim claim, Notification row)
    {
        if (!await store.SaveAsync(claim, row, CancellationToken.None))
        {
            logger.LeaseLost(row.Id);
            return;
        }

        logger.Saved(
            row.Id, row.Kind, row.UserId, row.DigestId, row.BookId, row.Status, row.Attempts, row.LastError,
            row.Status == NotificationStatus.Pending ? row.NextAttemptAt : null);
    }

    private static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(attempts switch
    {
        1 => 1,
        2 => 5,
        3 => 15,
        _ => 60,
    });
}
