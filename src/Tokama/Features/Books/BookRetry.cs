using Microsoft.EntityFrameworkCore;
using Tokama.Features.Books.Writing;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books;

/// <summary>"Try again now" on a failed book: the worker writes it at its next pass.</summary>
public sealed class BookRetry(TokamaDbContext db, BookPieces pieces, TimeProvider time)
{
    private const int _perDay = 2;

    /// <summary>Whether the page leaves the button out.</summary>
    public static bool AtLimit(BookSettings settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return LastDay(settings.AskedAt, now).Count >= _perDay;
    }

    internal static List<DateTimeOffset> LastDay(List<DateTimeOffset> times, DateTimeOffset now) => [.. times.Where(t => t > now.AddDays(-1))];

    /// <summary>
    /// False, and nothing changes, when the last book did not fail (a deleted one counts), at the limit,
    /// while the weekly book is off, or when the book no longer has enough pieces for a try.
    /// </summary>
    public async Task<bool> AskAsync(long userId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The row lock: of two presses at once, the second sees the book as being written and counts nothing.
        var row = db.BookSettings.Where(s => s.UserId == userId);
        await row.ExecuteUpdateAsync(set => set.SetProperty(s => s.LockedUntil, s => s.LockedUntil), ct);
        var settings = await row.SingleOrDefaultAsync(ct);
        var book = await db.Books.Where(b => b.UserId == userId).OrderByDescending(b => b.Id).FirstOrDefaultAsync(ct);
        if (settings is not { Enabled: true } || book is not { Status: BookStatus.Failed, Problem: not (BookStore.Stopped or BookStore.TooFew) }
            || book.BookDate != settings.LastBookDay || AtLimit(settings, now)
            || !BookDay.Enough(await pieces.OfBookAsync(book, settings.Minimum, ct)))
        {
            return false;
        }

        // A book asked for by hand gets one run, also after its last automatic one.
        settings.AskedAt = [.. LastDay(settings.AskedAt, now), now];
        settings.NextAt = now;
        book.Status = BookStatus.Writing;
        book.Attempts = Math.Min(book.Attempts, (short)(BookDay.MaxAttempts - 1));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
