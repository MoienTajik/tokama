using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Text;

namespace Tokama.Features.Books.Components.BookSpend;

/// <summary>What the reader's books cost this month and last, on <c>/settings/api-key</c>. A failed or stopped book was billed too.</summary>
public sealed class BookSpendViewComponent(TokamaDbContext db, ICurrentUser currentUser, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!currentUser.IsAuthenticated)
        {
            return Content(string.Empty);
        }

        var userId = currentUser.UserId;
        var now = time.GetUtcNow();
        var monthStart = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var before = monthStart.AddMonths(-1);
        var spent = await (
            from b in db.Books
            where b.UserId == userId && b.CreatedAt >= before
            group b.CostUsd by b.CreatedAt >= monthStart into month
            select new { Current = month.Key, Sum = month.Sum() }).ToListAsync(HttpContext.RequestAborted);

        var line = MonthSpend.Line(
            "Books cost", spent.Where(m => m.Current).Sum(m => m.Sum), spent.Where(m => !m.Current).Sum(m => m.Sum), now);
        return line is null ? Content(string.Empty) : View("/Features/Books/Components/BookSpend/Default.cshtml", line);
    }
}
