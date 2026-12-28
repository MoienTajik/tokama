using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Saves;

public sealed class IndexModel(SavedLibrary library)
    : SavedListModel(library)
{
    public override bool Archived => false;

    public async Task<IActionResult> OnPostArchiveAsync(long saveId, int from, CancellationToken ct) =>
        Back(await Library.ArchiveAsync(saveId, archived: true, ct), from);

    public async Task<IActionResult> OnPostWriteAsync(long saveId, int from, CancellationToken ct) =>
        Back(await Library.WriteAgainAsync(saveId, ct), from);
}
