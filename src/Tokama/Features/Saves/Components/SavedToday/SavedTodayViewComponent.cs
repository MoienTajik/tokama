using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;

namespace Tokama.Features.Saves.Components.SavedToday;

/// <summary>"Saved by you" on <c>/today</c>: what the reader saved for the digest on the page, or nothing.</summary>
public sealed class SavedTodayViewComponent(ICurrentUser user, TokamaDbContext db, SavedLibrary library) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!user.IsAuthenticated)
        {
            return Content("");
        }

        var ct = HttpContext.RequestAborted;
        var profileId = await ProfileLookup.DefaultIdAsync(db, user, ct);
        var (rows, underDigest) = await library.TodayAsync(profileId, ct);
        return rows.Count == 0
            ? Content("")
            : View("/Features/Saves/Components/SavedToday/Default.cshtml", new SavedTodayModel(rows, underDigest));
    }
}

public sealed record SavedTodayModel(IReadOnlyList<SavedRow> Rows, bool UnderDigest);
