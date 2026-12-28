using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Books.Components.BookOffer;

/// <summary>
/// The offer on <c>/today</c>: shown while the book is off, the reader never answered it and has 5 pieces. "Turn on" and
/// "Not now" both end it.
/// </summary>
public sealed class BookOfferViewComponent(
    BookStore store, BookPieces pieces, BookCost cost, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (!await store.CanOfferAsync(ct))
        {
            return Content(string.Empty);
        }

        var mine = await pieces.ListAsync(time.GetUtcNow(), ct);
        if (mine.Count < BookStore.DefaultMinimum)
        {
            return Content(string.Empty);
        }

        var estimate = await cost.SentenceAsync(mine, BookStore.DefaultMinimum, ct);
        return View("/Features/Books/Components/BookOffer/Default.cshtml", new BookOfferModel(mine.Count, estimate));
    }
}

public sealed record BookOfferModel(int Pieces, string? Estimate);
