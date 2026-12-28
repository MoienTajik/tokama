using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Saves.DigestNote;

/// <summary>
/// At most <see cref="SavesOptions.NotesPerDay"/> model calls for notes in 24 hours, a failed call included: it was
/// paid for. It bounds the bill when something saves pages without end, such as a stolen extension code.
/// </summary>
public sealed class NoteBudget(TokamaDbContext db, TimeProvider time, IOptions<SavesOptions> options)
{
    private static readonly TimeSpan _window = TimeSpan.FromHours(24);

    /// <summary>The calls that may be made now, never below 0.</summary>
    public async Task<int> FreeAsync(CancellationToken ct)
    {
        var since = time.GetDbNow() - _window;
        var made = await db.SaveNoteCalls.CountAsync(c => c.CalledAt > since, ct);
        return Math.Max(0, options.Value.NotesPerDay - made);
    }

    /// <summary>Written before the call it counts. Not cancelled halfway.</summary>
    public async Task RecordAsync()
    {
        var now = time.GetDbNow();
        var since = now - _window;
        await db.SaveNoteCalls.Where(c => c.CalledAt <= since).ExecuteDeleteAsync(CancellationToken.None);
        db.SaveNoteCalls.Add(new SaveNoteCall { CalledAt = now });
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
