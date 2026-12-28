using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Auth;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Web;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// <c>GET /test/signin</c> gives the client the app's own session cookie, without a sign-in form. Only for hosts in <see cref="TestSignIn.Cookie"/>. It is middleware in front of the app, not an endpoint, so
/// the tests that walk the endpoints do not see it.
/// </summary>
public sealed class TestCookieSignIn : IStartupFilter
{
    public const string Path = "/test/signin";

    public static void Register(IServiceCollection services) => services.AddSingleton<IStartupFilter, TestCookieSignIn>();

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseWhen(context => context.Request.Path.StartsWithSegments(Path), branch =>
        {
            // In front of the app, so it needs the app's own cookie policy: the name and the flag of the session cookie.
            branch.UseCookiePolicy(SchemeCookies.Policy());
            branch.Run(SignInAsync);
        });
        next(app);
    };

    private static async Task SignInAsync(HttpContext context)
    {
        var stamp = await context.RequestServices.GetRequiredService<TokamaDbContext>().Accounts.AsNoTracking()
            .Select(a => a.SessionStamp)
            .SingleAsync(context.RequestAborted);
        await context.SignInAsync(
            AuthSchemes.Cookie, SessionClaims.Create(TestOwner.Id, stamp!), new AuthenticationProperties { IsPersistent = true });
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }
}
