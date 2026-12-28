using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Tokama.Shared.Auth;

/// <summary>
/// <c>account.session_stamp</c>: a session cookie and a code of the browser extension hold the value they were made
/// with, and work while the account holds the same one. Every way to end sessions writes a new value. It is a secret
/// of the installation: never logged and never seeded.
/// </summary>
public static class SessionStamp
{
    /// <summary>The claim of the session cookie that holds the stamp.</summary>
    public const string Claim = "sv";

    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Null without the claim.</summary>
    public static string? Of(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindFirst(Claim)?.Value;
    }

    /// <summary>False when either side is missing or empty: two missing stamps are not the same stamp.</summary>
    public static bool Matches(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(a, b, StringComparison.Ordinal);
}
