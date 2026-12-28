using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Books.Components.BookTab;

/// <summary>
/// The book's tabs on the Saved pages: "Next book" while the book is on, "Books" while it is on or a book is there to
/// download.
/// </summary>
public sealed class BookTabViewComponent(BookStore store, BookShelf shelf) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var on = await store.IsOnAsync(HttpContext.RequestAborted);
        return on || await shelf.HasReadyAsync(HttpContext.RequestAborted)
            ? View("/Features/Books/Components/BookTab/Default.cshtml", on)
            : Content(string.Empty);
    }
}
