using System.Globalization;
using System.Security.Claims;
using Tokama.Shared.Auth;

namespace Tokama.Features.Auth;

/// <summary>The claims of the session cookie: the user's id and the <see cref="SessionStamp"/> it was made with.</summary>
internal static class SessionClaims
{
    public static ClaimsPrincipal Create(long userId, string stamp) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
                new Claim(SessionStamp.Claim, stamp),
            ],
            AuthSchemes.Cookie));

    /// <summary>False when the user's id is missing or not a number.</summary>
    public static bool TryReadUser(ClaimsPrincipal principal, out long userId) =>
        long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out userId);
}
