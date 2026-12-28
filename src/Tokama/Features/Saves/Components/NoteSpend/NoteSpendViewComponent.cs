using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Text;

namespace Tokama.Features.Saves.Components.NoteSpend;

/// <summary>What the notes cost this month and last, under the digests' line on <c>/settings/api-key</c>.</summary>
public sealed class NoteSpendViewComponent(TokamaDbContext db, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var now = time.GetUtcNow();
        var monthStart = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var before = monthStart.AddMonths(-1);
        var spent = await (
            from n in db.SaveDigestNotes
            where n.WrittenAt >= before
            group n.CostUsd by n.WrittenAt >= monthStart into month
            select new { Current = month.Key, Sum = month.Sum() }).ToListAsync(HttpContext.RequestAborted);

        var line = MonthSpend.Line(
            "Summaries of your saved pages cost", spent.Where(m => m.Current).Sum(m => m.Sum), spent.Where(m => !m.Current).Sum(m => m.Sum), now);
        return line is null ? Content(string.Empty) : View("/Features/Saves/Components/NoteSpend/Default.cshtml", line);
    }
}
