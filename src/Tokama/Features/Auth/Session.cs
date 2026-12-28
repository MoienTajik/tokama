using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Tokama.Shared.Auth;

namespace Tokama.Features.Auth;

internal static class Session
{
    /// <summary>The session cookie, and the mark that this browser has signed in before.</summary>
    public static Task SignInAsync(HttpContext http, KnownBrowserCookie knownBrowser, string stamp)
    {
        knownBrowser.Renew(http);
        return http.SignInAsync(
            AuthSchemes.Cookie,
            SessionClaims.Create(stamp),
            new AuthenticationProperties { IsPersistent = true });
    }
}
