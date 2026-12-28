using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Web.Styling;

/// <summary>The theme a browser picked, kept in a cookie. The value is only ever one of <see cref="StyleBundle.Themes"/>.</summary>
public static class ThemeCookie
{
    public const string Name = "tokama-theme";

    /// <summary>Follows the browser's <c>prefers-color-scheme</c>.</summary>
    public const string Default = "system";

    /// <summary>The cookie's value when it names a known theme, otherwise <see cref="Default"/>.</summary>
    public static string Read(HttpRequest request, StyleBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(bundle);

        return request.Cookies.TryGetValue(Name, out var value) && value is not null
            && bundle.Themes.Contains(value, StringComparer.Ordinal)
            ? value
            : Default;
    }

    public static void Write(HttpResponse response, string theme)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Append(Name, theme, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
        });
    }
}
