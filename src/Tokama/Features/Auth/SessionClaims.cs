using System.Security.Claims;
using Tokama.Shared.Auth;

namespace Tokama.Features.Auth;

/// <summary>
/// The claims of the session cookie: the <see cref="SessionStamp"/> it was made with, and a name that is the same in
/// every session. Nothing reads the name. Antiforgery binds a form to it, so a form that is open in another tab is
/// still taken after a new sign-in.
/// </summary>
internal static class SessionClaims
{
    public static ClaimsPrincipal Create(string stamp) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "owner"),
                new Claim(SessionStamp.Claim, stamp),
            ],
            AuthSchemes.Cookie));
}
