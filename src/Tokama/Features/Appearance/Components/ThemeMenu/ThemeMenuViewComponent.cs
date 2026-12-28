using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Web.Styling;

namespace Tokama.Features.Appearance.Components.ThemeMenu;

internal sealed record ThemeMenuModel(ThemeChoice Current, IReadOnlyList<ThemeChoice> Choices, string ReturnUrl);

public sealed class ThemeMenuViewComponent(StyleBundle styles) : ViewComponent
{
    public IViewComponentResult Invoke()
    {
        var choices = ThemeChoices.In(styles);
        var theme = ThemeCookie.Read(Request, styles);
        // Nobody is sent back to an error page.
        string returnUrl = HttpContext.Response.StatusCode >= StatusCodes.Status400BadRequest
            ? "/"
            : Request.PathBase + Request.Path + Request.QueryString;

        return View(
            "/Features/Appearance/Components/ThemeMenu/Default.cshtml",
            new ThemeMenuModel(choices.Single(choice => choice.Name == theme), choices, returnUrl));
    }
}
