using Microsoft.EntityFrameworkCore;

namespace Tokama.Shared.Data;

/// <summary>
/// Makes writers that count first and write after take turns, on the one <c>account</c> row. Only inside a
/// transaction, as its first statement: a transaction that already holds another lock can deadlock with one that
/// holds this one. Taking it twice in one transaction is harmless.
/// </summary>
public static class AccountLock
{
    public static async Task TakeAsync(TokamaDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);

        // Without a transaction the lock would end with its own statement.
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The account lock needs a transaction.");
        }

        var rows = await db.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, a => a.PasswordHash), ct);
        if (rows != 1)
        {
            throw new InvalidOperationException("The account row is missing.");
        }
    }
}
