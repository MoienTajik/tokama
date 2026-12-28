using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Features.Books.Epub;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books;

/// <summary>A ready book in the list.</summary>
/// <param name="Picks">Those the reader marked Worth it.</param>
/// <param name="Filled">The picks Tokama added.</param>
/// <param name="Content">Null for a damaged book: it can be deleted, not opened.</param>
public sealed record ShelfBook(long Id, DateOnly Date, string Title, BookContent? Content, int Saves, int Picks, int Filled);

/// <summary>One reader's books: the list, the file and the delete. Every method takes the user id.</summary>
public sealed class BookShelf(TokamaDbContext db, ILogger<BookShelf> logger)
{
    public const int PageSize = 20;

    /// <summary>A much larger page number would make a negative offset.</summary>
    public const int LastPage = 10_000;

    /// <summary>Newest first; one more than a page when there is a next one.</summary>
    public async Task<List<ShelfBook>> ListAsync(long userId, int page, CancellationToken ct)
    {
        var rows = await Ready(userId)
            .OrderByDescending(b => b.Id)
            .Skip((Math.Clamp(page, 1, LastPage) - 1) * PageSize).Take(PageSize + 1)
            .Select(b => new { b.Id, b.BookDate, b.Title, b.ReadyAt, b.Content })
            .ToListAsync(ct);
        var ids = rows.Select(b => b.Id).ToList();
        var sources = (await db.BookSources.Where(s => ids.Contains(s.BookId))
                .Select(s => new { s.BookId, s.Number, s.Kind, s.Filled }).ToListAsync(ct))
            .ToLookup(s => s.BookId);
        return
        [
            .. rows.Select(b => new ShelfBook(
                b.Id, b.BookDate, b.Title ?? "",
                Open(b.Id, b.Title, b.ReadyAt, b.Content, sources[b.Id].Select(s => (int)s.Number).ToHashSet()),
                sources[b.Id].Count(s => s.Kind == BookPieceKind.Save), sources[b.Id].Count(s => s.Kind == BookPieceKind.Pick && !s.Filled),
                sources[b.Id].Count(s => s.Filled))),
        ];
    }

    public Task<bool> HasReadyAsync(long userId, CancellationToken ct) => Ready(userId).AnyAsync(ct);

    /// <summary>The reader's newest book, ready or not.</summary>
    public async Task<Book?> NewestAsync(long userId, CancellationToken ct)
    {
        var book = await db.Books.AsNoTracking().Where(b => b.UserId == userId).OrderByDescending(b => b.Id).FirstOrDefaultAsync(ct);
        if (book is { Status: BookStatus.Writing, Content: not null } && StoredContent.TryRead(book.Content, new HashSet<int>()) is null)
        {
            ShelfLog.Damaged(logger, book.Id);
        }

        return book;
    }

    /// <summary>The title and the chapters; null when it is not a ready book of this reader, or a damaged one.</summary>
    public async Task<(string Title, BookContent Content)?> OpenAsync(long userId, long bookId, CancellationToken ct)
    {
        if (await Ready(userId).AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookId, ct) is not { } book)
        {
            return null;
        }

        var sources = await db.BookSources.Where(s => s.BookId == bookId).Select(s => (int)s.Number).ToListAsync(ct);
        return Open(book.Id, book.Title, book.ReadyAt, book.Content, sources.ToHashSet()) is { } content ? (book.Title!, content) : null;
    }

    /// <summary>The file and its name; null when it is not a ready book of this reader, or a damaged one.</summary>
    public async Task<(byte[] File, string Name)?> FileAsync(long userId, long bookId, CancellationToken ct)
    {
        if (await Ready(userId).AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookId, ct) is not { } book)
        {
            return null;
        }

        var sources = await db.BookSources.AsNoTracking().Where(s => s.BookId == bookId).OrderBy(s => s.Number).ToListAsync(ct);
        if (Open(book.Id, book.Title, book.ReadyAt, book.Content, sources.Select(s => (int)s.Number).ToHashSet()) is not { } content)
        {
            return null;
        }

        var cover = BookFiles.Cover(book.Cover);
        if (cover is null && book.Cover is not null)
        {
            ShelfLog.CoverMissing(logger, book.Id);
        }

        var file = EpubFile.Build(new EpubBook(
            book.Id, book.Title!, book.Opening, book.BookDate, book.ReadyAt!.Value, content, sources, cover));
        return (file, $"tokama-book-{book.BookDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.epub");
    }

    /// <summary>Deletes a ready book. Its pieces stay out of every later one. False when it is not this reader's.</summary>
    public async Task<bool> DeleteAsync(long userId, long bookId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO book_exclusions (user_id, kind, source_id)
            SELECT b.user_id, s.kind, s.source_id
            FROM books b
            JOIN book_sources s ON s.book_id = b.id
            WHERE b.id = {bookId} AND b.user_id = {userId} AND b.status = 'ready'
            ON CONFLICT DO NOTHING
            """,
            ct);
        var deleted = await Ready(userId).Where(b => b.Id == bookId).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        return deleted > 0;
    }

    private BookContent? Open(long bookId, string? title, DateTimeOffset? readyAt, string? json, IReadOnlySet<int> sources)
    {
        var content = title is null || readyAt is null ? null : StoredContent.TryRead(json, sources);
        if (content is null)
        {
            ShelfLog.Damaged(logger, bookId);
        }

        return content;
    }

    private IQueryable<Book> Ready(long userId) => db.Books.Where(b => b.UserId == userId && b.Status == BookStatus.Ready);
}
