using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Pruning.Components.CopyMissing;

/// <summary>One line on Today while nightly copies have stopped: without it, a person finds out on the day they need one.</summary>
public sealed class CopyMissingViewComponent(CopyWatch watch) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync() =>
        await watch.FindAsync(HttpContext.RequestAborted) is { } gap
            ? View("/Features/Pruning/Components/CopyMissing/Default.cshtml", gap)
            : Content(string.Empty);
}
