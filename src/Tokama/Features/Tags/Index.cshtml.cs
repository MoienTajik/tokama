using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tokama.Features.Tags.Components;
using Tokama.Shared.Feeds;

namespace Tokama.Features.Tags;

public sealed class IndexModel(TagCatalog catalog, TagStore store, IEnumerable<IFeedCatalog> feeds) : PageModel
{
    public PickerModel Picker { get; private set; } = null!;

    public string? Refusal { get; private set; }

    public Task OnGetAsync(CancellationToken ct) => LoadAsync(null, ct);

    public async Task<IActionResult> OnPostAsync(string[] keys, CancellationToken ct)
    {
        (Refusal, var added) = await store.SaveAsync(keys, feeds.SingleOrDefault(), ct);
        if (Refusal is null)
        {
            if (added)
            {
                TempData[TagsTopViewComponent.AddedFlag] = true;
            }

            return LocalRedirect("/feeds");
        }

        await LoadAsync(keys, ct);
        return Page();
    }

    /// <param name="posted">After a refusal, the reader's ticks, so they are not lost.</param>
    private async Task LoadAsync(string[]? posted, CancellationToken ct)
    {
        var ticked = posted ?? [.. (await store.ChosenTagsAsync(ct)).Select(t => t.Key)];
        Picker = new PickerModel(catalog.Tags, ticked.ToHashSet(StringComparer.Ordinal), FirstRun: false);
    }
}
