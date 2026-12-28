using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Tokama.Shared.Auth;
using Tokama.Shared.Web;
using Tokama.Shared.Web.Styling;

namespace Tokama.Features.Appearance;

/// <summary>
/// <c>POST /theme</c>: writes the theme cookie and returns the reader to the page the menu was on. Public: a
/// per-browser cookie, no account data.
/// </summary>
internal static class ThemeEndpoint
{
    private const int _returnUrlLimit = 2000;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/theme", Handle).AllowAnonymous().RequireAntiforgery();

    private static IResult Handle(
        [FromForm] string? theme, [FromForm] string? returnUrl, StyleBundle styles, HttpContext context)
    {
        if (!ThemeChoices.In(styles).Any(choice => choice.Name == theme))
        {
            return Results.BadRequest();
        }

        ThemeCookie.Write(context.Response, theme!);
        context.Response.Headers.Location =
            returnUrl is { Length: <= _returnUrlLimit } && LocalPath.IsLocal(returnUrl) ? returnUrl : "/";
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }
}
