using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;

namespace Tokama.Features.Auth;

/// <summary>
/// <c>tokama reset-password</c>: removes the password and ends every session, so that <c>/setup</c> opens again. Only
/// somebody who can run a program beside the app reaches this; no page and no endpoint does.
/// </summary>
public sealed class PasswordReset(TokamaDbContext db, DatabaseFile database)
{
    public const string Done = "The password is removed and every browser is signed out. Open Tokama now and choose a new one. "
        + "Until you do, anyone who can open the page can choose it.";

    /// <summary>What to tell the person who ran it. The same when there was no password.</summary>
    public async Task<string> RunAsync()
    {
        // The command runs beside the app and never makes or changes the database: that is the app's start.
        if (await database.StateAsync(CancellationToken.None) != DatabaseState.Current)
        {
            throw new DatabaseStartException("Start Tokama once before you reset the password.");
        }

        // One statement needs no transaction. It has one for the failure: without it a database that cannot be reached
        // arrives wrapped, and the command names the wrong cause.
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Without a stamp no session and no code of the browser extension works.
        await db.Accounts.Where(a => a.Id == Shared.Data.Entities.Account.OnlyId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, (string?)null).SetProperty(a => a.SessionStamp, (string?)null));

        await transaction.CommitAsync();
        return Done;
    }
}
