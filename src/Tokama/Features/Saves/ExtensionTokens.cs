using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Saves;

public sealed record ExtensionTokenRow(
    long Id, DateTimeOffset CreatedAt, DateTimeOffset? ConnectedAt, DateTimeOffset? LastUsedAt, ExtensionBrowser? Browser, ExtensionSystem? System)
{
    /// <summary>A code that no extension has used: it is not a connected browser yet.</summary>
    public bool Unused => ConnectedAt is null;
}

/// <summary>
/// The tokens of the browser extension. A token (<c>tks_</c> and 32 random bytes) is returned once and never stored or
/// logged. A plain SHA-256 is enough for 256 random bits. The one that the settings page shows works once: within
/// <see cref="UnusedLifetime"/> an extension trades it for another, which it keeps and no page ever shows. A token lives
/// only as long as the sessions it was made in:
/// "Sign out everywhere" writes a new <see cref="SessionStamp"/>, and that ends it without Auth knowing this table.
/// </summary>
public sealed class ExtensionTokens(TokamaDbContext db, IOptions<SavesOptions> options, TimeProvider time) : IExtensionTokenCheck
{
    public static readonly TimeSpan UnusedLifetime = TimeSpan.FromMinutes(15);

    private long? _signedInWith;
    private byte[]? _signedInUnused;

    /// <summary>The token that signed this request in has not connected an extension yet.</summary>
    public bool SignedInUnused => _signedInUnused is not null;

    /// <summary>
    /// Makes a token for the session with <paramref name="stamp"/>, and deletes the dead and the unused ones.
    /// No token when "Sign out everywhere" came since (<c>SessionEnded</c>), so that a request that waited for
    /// that cannot make one that outlives it; none either at <c>Saves:MaxTokens</c> live ones.
    /// </summary>
    public async Task<(string? Token, bool SessionEnded)> CreateAsync(string? stamp, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Locked, so that two requests cannot both count below the limit, and the stamp cannot change meanwhile.
        await AccountLock.TakeAsync(db, ct);
        var current = await db.Accounts.Select(a => a.SessionStamp).SingleAsync(ct);
        if (!SessionStamp.Matches(current, stamp))
        {
            return (null, true);
        }

        await db.ExtensionTokens.Where(t => t.SessionStamp != current).ExecuteDeleteAsync(ct);
        // A code nobody has used is replaced, not piled up: without the extension each press would leave one behind.
        await db.ExtensionTokens.Where(t => t.ConnectedAt == null).ExecuteDeleteAsync(ct);
        if (await db.ExtensionTokens.CountAsync(ct) >= options.Value.MaxTokens)
        {
            return (null, false);
        }

        var token = NewToken();
        db.ExtensionTokens.Add(new ExtensionToken { TokenHash = Hash(token), SessionStamp = current!, CreatedAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (token, false);
    }

    /// <summary>A code that nobody used in time is deleted here: it can do nothing, and nobody can do anything with it.</summary>
    public async Task<List<ExtensionTokenRow>> ListAsync(CancellationToken ct)
    {
        var madeAfter = time.GetUtcNow() - UnusedLifetime;
        await db.ExtensionTokens.Where(t => t.ConnectedAt == null && t.CreatedAt <= madeAfter).ExecuteDeleteAsync(ct);
        var current = await db.Accounts.Select(a => a.SessionStamp).SingleAsync(ct);
        if (string.IsNullOrEmpty(current))
        {
            return [];
        }

        return await db.ExtensionTokens
            .Where(t => t.SessionStamp == current)
            .OrderByDescending(t => t.Id)
            .Select(t => new ExtensionTokenRow(t.Id, t.CreatedAt, t.ConnectedAt, t.LastUsedAt, t.Browser, t.System))
            .ToListAsync(ct);
    }

    /// <summary>False when there is no such token.</summary>
    public async Task<bool> RevokeAsync(long tokenId, CancellationToken ct) =>
        await db.ExtensionTokens.Where(t => t.Id == tokenId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>
    /// As for the session cookie: the account still has the stamp the token was made with. A token
    /// that never connected is no token after <see cref="UnusedLifetime"/>.
    /// </summary>
    public async Task<bool> IsValidAsync(string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var madeAfter = time.GetUtcNow() - UnusedLifetime;
        var found = await db.ExtensionTokens
            .Where(t => t.TokenHash == hash && (t.ConnectedAt != null || t.CreatedAt > madeAfter))
            .Select(t => new
            {
                t.Id,
                t.ConnectedAt,
                t.SessionStamp,
                Current = db.Accounts.Select(a => a.SessionStamp).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(ct);
        if (found is not null && !SessionStamp.Matches(found.Current, found.SessionStamp))
        {
            found = null;
        }
        _signedInWith = found?.Id;
        _signedInUnused = found is { ConnectedAt: null } ? hash : null;
        return found is not null;
    }

    /// <summary>Sets <c>last_used_at</c> of the token that signed this request in.</summary>
    public Task MarkUsedAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.ExtensionTokens
            .Where(t => t.Id == _signedInWith)
            .ExecuteUpdateAsync(update => update.SetProperty(t => t.LastUsedAt, now), ct);
    }

    /// <summary>
    /// Stores what the token that signed this request in says it is; the newest request wins. A token that never
    /// connected is replaced by a new one, which is returned: from this moment the old text opens nothing.
    /// </summary>
    /// <returns>Refused when another request connected with the same text first.</returns>
    public async Task<(bool Refused, string? NewToken)> ConnectAsync(ExtensionBrowser? browser, ExtensionSystem? system, CancellationToken ct)
    {
        var signedIn = db.ExtensionTokens.Where(t => t.Id == _signedInWith);
        if (_signedInUnused is not { } unused)
        {
            await signedIn.ExecuteUpdateAsync(update => update.SetProperty(t => t.Browser, browser).SetProperty(t => t.System, system), ct);
            return (false, null);
        }

        var token = NewToken();
        var hash = Hash(token);
        var now = time.GetUtcNow();
        // One statement that names the old hash: of two requests with one text, only one changes the row.
        var changed = await signedIn.Where(t => t.ConnectedAt == null && t.TokenHash == unused).ExecuteUpdateAsync(
            update => update
                .SetProperty(t => t.TokenHash, hash)
                .SetProperty(t => t.ConnectedAt, now)
                .SetProperty(t => t.Browser, browser)
                .SetProperty(t => t.System, system),
            ct);
        return changed == 1 ? (false, token) : (true, null);
    }

    /// <summary>Deletes the token that signed this request in.</summary>
    public Task RemoveSignedInAsync(CancellationToken ct) =>
        db.ExtensionTokens.Where(t => t.Id == _signedInWith).ExecuteDeleteAsync(ct);

    private static string NewToken() => "tks_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
