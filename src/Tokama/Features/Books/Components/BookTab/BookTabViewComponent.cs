using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Auth;

namespace Tokama.Features.Books.Components.BookTab;

/// <summary>
/// The book's tabs on the Saved pages: "Next book" while the book is on, "Books" while it is on or a book is there to
/// download.
/// </summary>
public sealed class BookTabViewComponent(ICurrentUser user, BookStore store, BookShelf shelf) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!user.IsAuthenticated)
        {
            return Content(string.Empty);
        }

        var on = await store.IsOnAsync(user.UserId, HttpContext.RequestAborted);
        return on || await shelf.HasReadyAsync(user.UserId, HttpContext.RequestAborted)
            ? View("/Features/Books/Components/BookTab/Default.cshtml", on)
            : Content(string.Empty);
    }
}
