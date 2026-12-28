using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books.Kindle;

public enum KindleAsk
{
    /// <summary>A send waits: a new one, or the one that was already waiting for this book.</summary>
    Waiting,

    /// <summary>Three by hand in 24 hours. Nothing was written.</summary>
    Limit,

    /// <summary>No such book of this reader, no address, no mail account, or the book is off. Nothing was written.</summary>
    Nothing,
}

/// <summary>The last send of one book, which is what the list says of it.</summary>
/// <param name="SentAt">When it was handed over; null while it waits and when it failed.</param>
public sealed record KindleLine(BookSendStatus Status, DateTimeOffset? SentAt);

/// <summary>
/// The reader's Kindle address and the rows of <c>book_sends</c>. Every method takes the user id. Each write locks the
/// reader's <c>book_settings</c> row first, so a send is never written after the reader has stopped sending.
/// </summary>
public sealed class KindleStore(TokamaDbContext db, TimeProvider time)
{
    public const int ByHand = 3;

    /// <summary><c>book_sends.last_error</c> of a send that the reader ended. No page shows it as a failure.</summary>
    public const string Stopped = "stopped";

    public static readonly TimeSpan ByHandWindow = TimeSpan.FromHours(24);

    /// <summary>
    /// The automatic send of a book that becomes ready. Call it in the transaction that does so, after that transaction
    /// has updated the reader's <c>book_settings</c> row. Without an address or a mail account it writes nothing.
    /// </summary>
    public async Task AddAutomaticAsync(long userId, long bookId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO book_sends (user_id, book_id, kind, to_address, status, attempts, next_attempt_at, created_at)
            SELECT user_id, {bookId}, 'book', kindle_address, 'pending', 0, {now}, {now}
            FROM book_settings
            WHERE user_id = {userId} AND enabled AND kindle_address IS NOT NULL AND EXISTS (SELECT 1 FROM mail_account)
            ON CONFLICT DO NOTHING
            """,
            ct);
    }

    /// <summary>A send by hand of one ready book, or of the newest one when <paramref name="bookId"/> is null.</summary>
    public async Task<KindleAsk> AskAsync(long userId, long? bookId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // One press at a time for each reader, so the count below holds.
        var row = db.BookSettings.Where(s => s.UserId == userId);
        await row.ExecuteUpdateAsync(set => set.SetProperty(s => s.LockedUntil, s => s.LockedUntil), ct);
        if (await row.AsNoTracking().SingleOrDefaultAsync(ct) is not { Enabled: true, KindleAddress: { } to } || !await db.MailAccounts.AnyAsync(ct))
        {
            return KindleAsk.Nothing;
        }

        var id = await db.Books
            .Where(b => b.UserId == userId && b.Status == BookStatus.Ready && (bookId == null || b.Id == bookId))
            .OrderByDescending(b => b.Id).Select(b => (long?)b.Id).FirstOrDefaultAsync(ct);
        if (id is null)
        {
            return KindleAsk.Nothing;
        }

        // The same press twice, or the automatic send still waits: one email is enough.
        if (await db.BookSends.AnyAsync(s => s.BookId == id && s.Status == BookSendStatus.Pending, ct))
        {
            return KindleAsk.Waiting;
        }

        var now = time.GetUtcNow();
        var since = now - ByHandWindow;
        if (await db.BookSends.CountAsync(s => s.UserId == userId && s.Kind == BookSendKind.Again && s.CreatedAt > since, ct) >= ByHand)
        {
            return KindleAsk.Limit;
        }

        db.BookSends.Add(new BookSend
        {
            UserId = userId,
            BookId = id,
            Kind = BookSendKind.Again,
            ToAddress = to,
            Status = BookSendStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return KindleAsk.Waiting;
    }

    /// <summary>
    /// Saves the address, or removes it when it is null, and ends the sends that wait for another one. It sends nothing.
    /// False when nothing changed: an address is saved only while the book is on, and removed also while it is off.
    /// </summary>
    public async Task<bool> SetAddressAsync(long userId, string? address, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.BookSettings.Where(s => s.UserId == userId && (s.Enabled || address == null))
                .ExecuteUpdateAsync(update => update.SetProperty(s => s.KindleAddress, address), ct) == 0)
        {
            return false;
        }

        await EndWaitingAsync(db, userId, address, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Ends the reader's waiting sends, but not those to <paramref name="keep"/>. It leaves the lease to the worker that has it.</summary>
    internal static Task<int> EndWaitingAsync(TokamaDbContext db, long userId, string? keep, CancellationToken ct) =>
        db.BookSends.Where(s => s.UserId == userId && s.Status == BookSendStatus.Pending && (keep == null || s.ToAddress != keep))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(s => s.Status, BookSendStatus.Failed)
                    .SetProperty(s => s.LastError, Stopped)
                    .SetProperty(s => s.ToAddress, (string?)null),
                ct);

    /// <summary>The last send of each book. One that the reader ended says nothing.</summary>
    public async Task<IReadOnlyDictionary<long, KindleLine>> LinesAsync(long userId, IReadOnlyCollection<long> bookIds, CancellationToken ct)
    {
        var rows = await db.BookSends
            .Where(s => s.UserId == userId && s.BookId != null && bookIds.Contains(s.BookId.Value)
                && (s.Status != BookSendStatus.Failed || s.LastError != Stopped))
            .OrderBy(s => s.Id)
            .Select(s => new { BookId = s.BookId!.Value, s.Status, s.SentAt })
            .ToListAsync(ct);
        return rows.GroupBy(s => s.BookId).ToDictionary(g => g.Key, g => new KindleLine(g.Last().Status, g.Last().SentAt));
    }
}
