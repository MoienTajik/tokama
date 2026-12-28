using Microsoft.AspNetCore.Mvc;

namespace Tokama.Features.Saves;

public sealed class ArchiveModel(SavedLibrary library)
    : SavedListModel(library)
{
    public override bool Archived => true;

    public async Task<IActionResult> OnPostMoveBackAsync(long saveId, int from, CancellationToken ct) =>
        Back(await Library.ArchiveAsync(saveId, archived: false, ct), from);

    public async Task<IActionResult> OnPostDeleteAsync(long saveId, int from, CancellationToken ct) =>
        Back(await Library.DeleteAsync(saveId, ct), from);
}
