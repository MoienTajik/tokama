using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Auth;

namespace Tokama.Features.Books.Components.BookOffer;

/// <summary>
/// The offer on <c>/today</c>: shown while the book is off, the reader never answered it and has 5 pieces. "Turn on" and
/// "Not now" both end it.
/// </summary>
public sealed class BookOfferViewComponent(
    ICurrentUser user, BookStore store, BookPieces pieces, BookCost cost, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (!user.IsAuthenticated || !await store.CanOfferAsync(user.UserId, ct))
        {
            return Content(string.Empty);
        }

        var mine = await pieces.ListAsync(user.UserId, time.GetUtcNow(), ct);
        if (mine.Count < BookStore.DefaultMinimum)
        {
            return Content(string.Empty);
        }

        var estimate = await cost.SentenceAsync(mine, BookStore.DefaultMinimum, ct);
        return View("/Features/Books/Components/BookOffer/Default.cshtml", new BookOfferModel(mine.Count, estimate));
    }
}

public sealed record BookOfferModel(int Pieces, string? Estimate);
