using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Shared.Text;

namespace Tokama.Features.Books.Kindle;

/// <summary>
/// One pass: claims waiting rows of <c>book_sends</c> and hands each book to the mail server. The rules are those of the
/// notification emails: one row is one email, and a retry has the same <c>Message-ID</c>.
/// </summary>
internal sealed class KindleRunner(
    TokamaDbContext db, BookShelf shelf, WorkClaimer claimer, IEmailSender sender, TimeProvider time, ILogger<KindleRunner> logger)
{
    private const int _batch = 5;
    private const int _subject = 120;
    private const string _text = "Your weekly book from Tokama is attached.";

    /// <summary>A day later the reader has likely got the book another way.</summary>
    private static readonly TimeSpan _giveUpAfter = TimeSpan.FromHours(23);

    /// <summary>Longer than a whole batch: a book has 120 seconds.</summary>
    private static readonly TimeSpan _lease = TimeSpan.FromMinutes(15);

    private static readonly ClaimSpec _claim = new(
        "book_sends", "id", "next_attempt_at", "locked_until",
        "status = 'pending' AND EXISTS (SELECT 1 FROM users u WHERE u.id = book_sends.user_id AND u.status = 'active')");

    /// <returns>true when a row was claimed.</returns>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        var claims = await claimer.ClaimAsync(_claim, _batch, _lease, ct);
        foreach (var claim in claims)
        {
            await ProcessAsync(claim, ct);
        }

        return claims.Count > 0;
    }

    private async Task ProcessAsync(WorkClaim claim, CancellationToken ct)
    {
        if (await db.BookSends.AsNoTracking().SingleOrDefaultAsync(s => s.Id == claim.Id && s.Status == BookSendStatus.Pending, ct) is not { } row)
        {
            return;
        }

        var deadline = row.CreatedAt + _giveUpAfter;
        if (time.GetUtcNow() >= deadline)
        {
            await SaveAsync(claim, row, Failed("expired"), null);
            return;
        }

        EmailResult result;
        try
        {
            result = await SendAsync(row, ct);
        }
#pragma warning disable CA1031 // One book that cannot be built must not stop the others. The database and shutdown do.
        catch (Exception e) when (e is not (OperationCanceledException or DbException))
#pragma warning restore CA1031
        {
            // The type and the stack only: a message can quote the book.
            logger.BuildFailed(row.Id, e.GetType().Name, e.StackTrace);
            result = new EmailResult(EmailOutcome.Retry, EmailErrors.Internal);
        }

        TimeSpan? wait = null;
        if (result.Outcome == EmailOutcome.Retry)
        {
            row.Attempts++;
            wait = Backoff(row.Attempts);

            if (wait >= deadline - time.GetUtcNow())
            {
                (result, wait) = (Failed(result.ErrorName!), null);
            }
        }

        await SaveAsync(claim, row, result, wait);
    }

    private async Task<EmailResult> SendAsync(BookSend row, CancellationToken ct)
    {
        if (row.BookId is not { } bookId || row.ToAddress is not { } to)
        {
            return Failed(KindleStore.Stopped);
        }

        var title = await db.Books.Where(b => b.Id == bookId).Select(b => b.Title).SingleOrDefaultAsync(ct);
        if (await shelf.FileAsync(row.UserId, bookId, ct) is not var (file, name))
        {
            return Failed("no_book");
        }

        var subject = HtmlText.CleanText(title, _subject);
        var message = new EmailMessage(
            FormattableString.Invariant($"book-send-{row.Id}"), to, subject.Length > 0 ? subject : "Your weekly book", _text,
            $"<p>{_text}</p>", new EmailAttachment(name, file));

        // The last read before the send: the reader may have stopped, deleted the book or disconnected the mail a moment ago.
        return await IsWantedAsync(row, ct) ? await sender.SendAsync(message, ct) : Failed(KindleStore.Stopped);
    }

    private Task<bool> IsWantedAsync(BookSend row, CancellationToken ct) =>
        db.BookSends.AnyAsync(
            s => s.Id == row.Id && s.Status == BookSendStatus.Pending && s.BookId != null
                && db.BookSettings.Any(b => b.UserId == s.UserId && b.Enabled && b.KindleAddress == s.ToAddress)
                && db.Users.Any(u => u.Id == s.UserId && u.Status == UserStatus.Active)
                && db.MailAccounts.Any(),
            ct);

    /// <summary>
    /// Under the lease, and not cancelled: an answer that was given is stored. A send that left is stored as sent also when
    /// the reader stopped during it; any other result never brings a stopped row back.
    /// </summary>
    private async Task SaveAsync(WorkClaim claim, BookSend row, EmailResult result, TimeSpan? wait)
    {
        var now = time.GetUtcNow();
        var sent = result.Outcome == EmailOutcome.Sent;
        var status = sent ? BookSendStatus.Sent : wait is null ? BookSendStatus.Failed : BookSendStatus.Pending;
        DateTimeOffset? sentAt = sent ? now : null;
        var next = wait is { } later ? now + later : row.NextAttemptAt;
        var to = wait is null ? null : row.ToAddress;
        var saved = await db.BookSends
            .Where(s => s.Id == claim.Id && s.LockedUntil == claim.LeaseUntil && (sent || s.Status == BookSendStatus.Pending))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(s => s.Status, status)
                    .SetProperty(s => s.Attempts, row.Attempts)
                    .SetProperty(s => s.NextAttemptAt, next)
                    .SetProperty(s => s.SentAt, sentAt)
                    .SetProperty(s => s.LastError, result.ErrorName)
                    .SetProperty(s => s.ToAddress, to)
                    .SetProperty(s => s.LockedUntil, (DateTimeOffset?)null),
                CancellationToken.None);
        if (saved == 0)
        {
            logger.LeaseLost(row.Id);
            return;
        }

        logger.Saved(row.Id, row.Kind, row.UserId, row.BookId, status, row.Attempts, result.ErrorName);
    }

    private static EmailResult Failed(string error) => new(EmailOutcome.Failed, error);

    private static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(attempts switch
    {
        1 => 1,
        2 => 5,
        3 => 15,
        _ => 60,
    });
}
