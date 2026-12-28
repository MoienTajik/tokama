using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;

namespace Tokama.Features.Auth;

/// <summary>
/// Runs on every request that carries a session cookie. There is no session table: the cookie is valid while the
/// account's <see cref="SessionStamp"/> equals the one in the cookie.
/// </summary>
internal sealed class SessionValidator(TokamaDbContext db)
{
    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        if (context.Principal is not { } principal || !SessionClaims.TryReadUser(principal, out _))
        {
            await RejectAsync(context);
            return;
        }

        // Compared here and not in the query: there a missing stamp would equal the missing one of a reset account.
        var stamp = await db.Accounts.Select(a => a.SessionStamp).SingleAsync(context.HttpContext.RequestAborted);
        if (!SessionStamp.Matches(stamp, SessionStamp.Of(principal)))
        {
            await RejectAsync(context);
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(AuthSchemes.Cookie);
    }
}
