using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tokama.Shared.Feeds;

namespace Tokama.Features.Tags;

/// <summary>
/// A chosen tag: its feeds in the file of this version, and which of them the reader has. An update can bring more; they
/// are added only when the reader says so. Only a chosen tag of the file has a page.
/// </summary>
public sealed class TagModel(TagStore store, IEnumerable<IFeedCatalog> feeds) : PageModel
{
    public CatalogTag Entry { get; private set; } = null!;

    public IReadOnlyList<TagFeedRow> Feeds { get; private set; } = [];

    /// <summary>How many were just added; 0 shows nothing.</summary>
    public int Added { get; private set; }

    public string? Refusal { get; private set; }

    public async Task<IActionResult> OnGetAsync(string key, int? added, CancellationToken ct)
    {
        // Without the Feeds feature nothing can be added.
        if (feeds.SingleOrDefault() is null || await store.ChosenTagAsync(key, ct) is not { } tag)
        {
            return NotFound();
        }

        // Only a number this page can have sent: a tag has at most 15 feeds.
        Added = added is >= 1 and <= TagRules.MaxFeedsPerTag ? added.Value : 0;
        return await ShowAsync(tag, ct);
    }

    public Task<IActionResult> OnPostAddAsync(string key, string? feed, CancellationToken ct) =>
        AddAsync(key, tag => tag.Feeds.Contains(feed, StringComparer.Ordinal), feed, ct);

    public Task<IActionResult> OnPostAddNewAsync(string key, CancellationToken ct) => AddAsync(key, _ => true, null, ct);

    /// <param name="allowed">Whether the post may ask this of this tag: only its addresses of the file are ever added.</param>
    private async Task<IActionResult> AddAsync(string key, Func<CatalogTag, bool> allowed, string? address, CancellationToken ct)
    {
        if (feeds.SingleOrDefault() is not { } catalog || await store.ChosenTagAsync(key, ct) is not { } tag || !allowed(tag))
        {
            return NotFound();
        }

        if (await store.AddAsync(tag, address, catalog, ct) is not { } added)
        {
            Refusal = $"The feeds of {tag.Label} would take you over {catalog.Max} feeds.";
            return await ShowAsync(tag, ct);
        }

        return LocalRedirect(added > 0 ? $"/feeds/tags/{tag.Key}?added={added}" : $"/feeds/tags/{tag.Key}");
    }

    private async Task<IActionResult> ShowAsync(CatalogTag tag, CancellationToken ct)
    {
        Entry = tag;
        Feeds = await store.OpenAsync(tag, keepOrder: Added > 0 || Refusal is not null, ct);
        return Page();
    }
}
