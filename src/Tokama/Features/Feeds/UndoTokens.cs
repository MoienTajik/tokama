using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Tokama.Features.Feeds;

public enum UndoState
{
    /// <summary>A token of a removed feed, in time.</summary>
    Ok,

    /// <summary>Such a token, and only the time has passed.</summary>
    Expired,

    /// <summary>Not a token that was given out.</summary>
    Invalid,
}

/// <summary>
/// The handle a removed feed leaves behind: a data-protected, time-limited token. Undo and the "Removed"
/// notice take it and never a bare feed id, so no request can follow or show a feed that was not removed.
/// The expiry is checked against <see cref="TimeProvider"/> (not <c>ToTimeLimitedDataProtector</c>, which reads the
/// system clock). This slice does not call <c>AddDataProtection</c>: the key ring is the host's.
/// </summary>
public sealed class UndoTokens(IDataProtectionProvider provider, TimeProvider time)
{
    private const string _purpose = "Tokama.Features.Feeds.Undo.v1";

    public string Create(long feedId)
    {
        var expires = time.GetUtcNow().Add(FeedsLimits.UndoWindow).ToUnixTimeSeconds();
        return Protector().Protect(string.Create(CultureInfo.InvariantCulture, $"{feedId}:{expires}"));
    }

    public UndoState TryRead(string? token, out long feedId)
    {
        feedId = 0;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 512)
        {
            return UndoState.Invalid;
        }

        string payload;
        try
        {
            payload = Protector().Unprotect(token);
        }
        catch (CryptographicException)
        {
            return UndoState.Invalid;
        }

        var parts = payload.Split(':');
        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var feed) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expires))
        {
            return UndoState.Invalid;
        }

        feedId = feed;
        return time.GetUtcNow().ToUnixTimeSeconds() > expires ? UndoState.Expired : UndoState.Ok;
    }

    private IDataProtector Protector() => provider.CreateProtector(_purpose);
}
