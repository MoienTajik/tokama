using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;

namespace Tokama.Features.Auth.Account;

/// <summary>A new password, and with it the end of every session: the two are one write.</summary>
internal static class PasswordChange
{
    /// <summary>
    /// Stores <paramref name="newHash"/> and a new session stamp, which also disconnects the browser extension. Null,
    /// and nothing written, when <paramref name="oldHash"/> is no longer the stored one: a change or a reset came first.
    /// </summary>
    /// <returns>The new stamp.</returns>
    public static async Task<string?> ReplaceAsync(TokamaDbContext db, string oldHash, string newHash, CancellationToken ct)
    {
        var stamp = SessionStamp.New();
        var replaced = await db.Accounts
            .Where(a => a.Id == Shared.Data.Entities.Account.OnlyId && a.PasswordHash == oldHash)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, newHash).SetProperty(a => a.SessionStamp, stamp), ct);
        return replaced == 0 ? null : stamp;
    }
}
