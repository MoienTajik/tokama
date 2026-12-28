using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Books;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books;

internal sealed class ReadyBooks(TokamaDbContext db, BookShelf shelf) : IReadyBooks
{
    public async Task<ReadyBook?> FindAsync(long bookId, CancellationToken ct) =>
        await shelf.OpenAsync(bookId, ct) is var (title, content)
            ? new ReadyBook(title, content.Chapters.Count, content.Minutes, await KindleAsync(bookId, ct))
            : null;

    // The send of a new book is written in the transaction that makes it ready, so it is there when the email is built.
    private async Task<ReadyBookKindle> KindleAsync(long bookId, CancellationToken ct)
    {
        if (await db.BookSends.AnyAsync(s => s.BookId == bookId && s.Status != BookSendStatus.Failed, ct))
        {
            return ReadyBookKindle.OnItsWay;
        }

        return await db.BookSettings.AnyAsync(s => s.Enabled && s.KindleAddress == null, ct)
            ? ReadyBookKindle.Offer
            : ReadyBookKindle.None;
    }
}
