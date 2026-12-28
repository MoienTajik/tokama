using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// The password of the template database, so that every test database is past setup.
/// </summary>
public static class TestAccount
{
    public const string Password = "a test password 4Q";

    /// <summary>The session stamp that goes with a password set here.</summary>
    public const string Stamp = "the-template-session-stamp";

    private static readonly Lazy<string> _hash = new(() => Hash(Password, Tokama.Features.Auth.Password.Iterations));

    public static string Hash(string password, int iterations) =>
        new PasswordHasher<Account>(Options.Create(new PasswordHasherOptions { IterationCount = iterations }))
            .HashPassword(new Account(), password);

    public static Task SetAsync(TokamaDbContext db) => SetAsync(db, _hash.Value);

    /// <summary>What a password reset leaves: no password, the data stays.</summary>
    public static Task RemovePasswordAsync(TokamaDbContext db) => SetAsync(db, null);

    /// <summary>A new installation: no password, and none of what only a used one has.</summary>
    public static async Task ClearAsync(TokamaDbContext db)
    {
        await RemovePasswordAsync(db);
        await db.ApiKeys.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await db.Schedules.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await db.Subscriptions.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }

    public static Task SetAsync(TokamaDbContext db, string? hash)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stamp = hash is null ? null : Stamp;
        return db.Accounts.ExecuteUpdateAsync(
            set => set.SetProperty(a => a.PasswordHash, hash).SetProperty(a => a.SessionStamp, stamp), TestContext.Current.CancellationToken);
    }
}
