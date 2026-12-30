using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Onboarding.Components.OnboardingStrip;

/// <summary>Shows on the three step pages until a digest has run.</summary>
public sealed class OnboardingStripViewComponent(TokamaDbContext db, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        // The path is checked before any query, so no other page pays for the strip.
        var path = Request.Path.Value ?? "/";
        if (!SetupStrip.IsOn(path))
        {
            return Content(string.Empty);
        }

        var ct = HttpContext.RequestAborted;
        // Worked or failed: from then on "your first digest comes" is not true. A skipped run only said what was missing.
        if (await db.Digests.AnyAsync(d => d.Status == DigestStatus.Ok || d.Status == DigestStatus.Failed, ct))
        {
            return Content(string.Empty);
        }

        var state = await SetupState.ReadAsync(db, ct);
        var next = SetupStrip.AllDone(state)
            ? await db.Schedules.Select(s => new NextDigest(s.NextDueAt, s.TimeZone)).SingleOrDefaultAsync(ct)
            : null;
        var strip = SetupStrip.For(path, state, next, time.GetUtcNow());
        return View("/Features/Onboarding/Components/OnboardingStrip/Default.cshtml", strip);
    }
}
