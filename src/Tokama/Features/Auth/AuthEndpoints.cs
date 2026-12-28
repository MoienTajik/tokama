using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;

namespace Tokama.Features.Auth;

/// <summary>The endpoints that are not pages. Both check the antiforgery token.</summary>
internal static class AuthEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/signout", (Delegate)SignOutAsync).RequireAntiforgery();
        endpoints.MapPost("/settings/account/signout-all", SignOutAllAsync).RequireAntiforgery();
    }

    private static async Task<IResult> SignOutAsync(HttpContext http)
    {
        await http.SignOutAsync(AuthSchemes.Cookie);
        return Results.LocalRedirect("/signin?notice=signedout");
    }

    private static async Task<IResult> SignOutAllAsync(
        HttpContext http, ICurrentUser user, TokamaDbContext db, ILogger<AuthFeature> logger)
    {
        var userId = user.UserId;
        var stamp = SessionStamp.New();

        // Without a password there is no stamp to replace, and the two are null together.
        await db.Accounts.Where(a => a.SessionStamp != null)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.SessionStamp, stamp), http.RequestAborted);
        AuthLog.SessionsRevoked(logger, userId);
        await http.SignOutAsync(AuthSchemes.Cookie);
        return Results.LocalRedirect("/signin?notice=signedout-all");
    }
}
