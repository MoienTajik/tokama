using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Scheduling;

namespace Tokama.Features.Books.Components.BookNext;

/// <summary>The line "Next book" in the top card of the schedule page: nothing while the book is off.</summary>
public sealed class BookNextViewComponent(BookStore store, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (await store.GetAsync(ct) is not { Enabled: true } row)
        {
            return Content(string.Empty);
        }

        var zone = await store.ZoneAsync(ct);
        var (next, now) = (store.NextTime(row, zone), time.GetUtcNow());
        return View(
            "/Features/Books/Components/BookNext/Default.cshtml",
            new BookNextModel(TimeText.When(next, now, zone, standalone: true), TimeText.In(next, now, zone)));
    }
}

public sealed record BookNextModel(string Time, string? In);
