using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using Tokama.Features.Books;
using Tokama.Features.Books.Epub;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Books;

public sealed class BookShelfTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A ready book with the shared example, from two saves and two picks.</summary>
    private async Task<long> BookAsync(BooksSeed reader)
    {
        long[] ids = [await reader.SaveAsync("one"), await reader.SaveAsync("two"), await reader.PickAsync("three"), await reader.PickAsync("four")];
        await using var context = db.NewContext();
        var book = new Book
        {
            UserId = reader.UserId,
            Status = BookStatus.Ready,
            BookDate = new DateOnly(2026, 12, 20),
            CreatedAt = BooksSeed.Now,
            ReadyAt = BooksSeed.Now,
            Title = "A book",
            Cover = BookFiles.Covers[0].Name,
            Content = EpubFileTests.Example(),
        };
        context.Books.Add(book);
        await context.SaveChangesAsync(Ct);
        context.BookSources.AddRange(ids.Select((id, i) => new BookSource
        {
            BookId = book.Id,
            Number = (short)(i + 1),
            Kind = i < 2 ? BookPieceKind.Save : BookPieceKind.Pick,
            SourceId = id,
            Title = $"source {i + 1}",
        }));
        await context.SaveChangesAsync(Ct);
        return book.Id;
    }

    [Fact]
    public async Task A_book_is_listed_downloaded_and_deleted_and_its_pieces_stay_out()
    {
        var reader = await BooksSeed.CreateAsync(db);
        var mine = await BookAsync(reader);
        await using var context = db.NewContext();
        var shelf = new BookShelf(context, NullLogger<BookShelf>.Instance);

        var listed = Assert.Single(await shelf.ListAsync(reader.UserId, int.MinValue, Ct));
        Assert.Equal((mine, 2, 2, 2), (listed.Id, listed.Content!.Chapters.Count, listed.Saves, listed.Picks));
        Assert.Empty(await shelf.ListAsync(reader.UserId, int.MaxValue, Ct));
        var (file, name) = (await shelf.FileAsync(reader.UserId, mine, Ct))!.Value;
        Assert.Equal("tokama-book-2026-12-20.epub", name);
        using (var zip = new ZipArchive(new MemoryStream(file)))
        {
            Assert.NotNull(zip.GetEntry("OEBPS/cover.jpg"));
        }

        Assert.True(await shelf.DeleteAsync(reader.UserId, mine, Ct));

        Assert.Empty(await shelf.ListAsync(reader.UserId, 1, Ct));
        Assert.Empty(await new BookPieces(context).ListAsync(reader.UserId, BooksSeed.Now, Ct));
    }
}
