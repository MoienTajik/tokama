using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Features.Saves;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Books;

/// <summary>
/// One reader and what their book is written from. "Now" is <see cref="DigestPageSeed.Now"/>: Monday 2026-12-21
/// 12:00 UTC, 13:00 in Amsterdam, the zone of the reader's schedule.
/// </summary>
internal sealed class BooksSeed
{
    private readonly TestDb _db;
    private long _feed;
    private long _digest;
    private int _rank;
    private int _books;

    private BooksSeed(TestDb db, DigestPageSeed reader)
    {
        _db = db;
        Reader = reader;
    }

    public static DateTimeOffset Now => DigestPageSeed.Now;

    public DigestPageSeed Reader { get; }

    public long UserId => Reader.UserId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<BooksSeed> CreateAsync(TestDb db) => new(db, await DigestPageSeed.CreateAsync(db));

    public Task<long> SaveAsync(
        string title, DateTimeOffset? at = null, string? url = null, bool text = true, SaveKind kind = SaveKind.Page,
        bool archived = false) =>
        SavesPageKit.SeedAsync(_db, title, at ?? Now.AddDays(-1), url, text, kind, archived);

    /// <summary>A pick with its item and the reader's rating. Without <paramref name="item"/> the item was pruned.</summary>
    public async Task<long> PickAsync(
        string title, DateTimeOffset? ratedAt = null, string? url = null, PickRating? rating = PickRating.WorthIt,
        bool item = true)
    {
        if (_feed == 0)
        {
            _feed = await Reader.FeedAsync();
        }

        if (_digest == 0)
        {
            _digest = await Reader.DigestAsync();
        }

        long? itemId = null;
        if (item)
        {
            itemId = await Reader.ItemAsync(_feed, title, url);
            await Reader.SqlAsync($"UPDATE items SET canonical_url = url WHERE id = {itemId}");
        }

        var pickId = await Reader.PickAsync(_digest, ++_rank, title, p =>
        {
            p.ItemId = itemId;
            p.Url = url;
        });
        await Reader.StateAsync(pickId, rating, ratedAt: ratedAt ?? Now.AddDays(-1));
        return pickId;
    }

    /// <summary>Long enough to write from.</summary>
    public static string LongText { get; } = string.Concat(Enumerable.Repeat("More of the text follows. ", 40));

    /// <summary>A pick that can fill up a thin week, in a digest of its own: unrated, with a text, a day before <see cref="DigestPageSeed.ThisMorning"/>.</summary>
    public async Task<long> FillerAsync(
        string title, PickWeight weight = PickWeight.High, int rank = 1, DateTimeOffset? started = null, string? url = null,
        int characters = 900, PickRating? rating = null, DateTimeOffset? ratedAt = null, DigestStatus status = DigestStatus.Ok)
    {
        if (_feed == 0)
        {
            _feed = await Reader.FeedAsync();
        }

        var address = url ?? $"https://site.example/{Guid.NewGuid():N}";
        var itemId = await Reader.ItemAsync(_feed, title, address);
        await Reader.SqlAsync($"UPDATE items SET canonical_url = url, text = {new string('x', characters)} WHERE id = {itemId}");
        var digest = await Reader.DigestAsync(status, started: started ?? DigestPageSeed.ThisMorning.AddDays(-1));
        var pickId = await Reader.PickAsync(digest, rank, title, p => (p.ItemId, p.Url, p.Weight) = (itemId, address, weight));
        if (rating is not null)
        {
            await Reader.StateAsync(pickId, rating, ratedAt: ratedAt);
        }

        return pickId;
    }

    /// <summary>A ready book of this reader that was written from one piece.</summary>
    public async Task UsedAsync(BookPieceKind kind, long sourceId)
    {
        await using var context = _db.NewContext();
        var book = new Book
        {
            UserId = UserId,
            Status = BookStatus.Ready,
            BookDate = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-7 * ++_books),
            CreatedAt = Now,
        };
        context.Books.Add(book);
        await context.SaveChangesAsync(Ct);
        context.BookSources.Add(new BookSource { BookId = book.Id, Number = 1, Kind = kind, SourceId = sourceId });
        await context.SaveChangesAsync(Ct);
    }

    public async Task ExcludeAsync(BookPieceKind kind, long sourceId)
    {
        await using var context = _db.NewContext();
        context.BookExclusions.Add(new BookExclusion { UserId = UserId, Kind = kind, SourceId = sourceId });
        await context.SaveChangesAsync(Ct);
    }

    public async Task<List<BookExclusion>> ExclusionsAsync()
    {
        await using var context = _db.NewContext();
        return await context.BookExclusions.AsNoTracking().Where(x => x.UserId == UserId)
            .OrderBy(x => x.SourceId).ThenBy(x => x.Kind).ToListAsync(Ct);
    }

    public async Task<BookSettings?> SettingsAsync()
    {
        await using var context = _db.NewContext();
        return await context.BookSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == UserId, Ct);
    }
}
