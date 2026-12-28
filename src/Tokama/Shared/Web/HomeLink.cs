using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Shared.Web;

/// <summary>Where "home" is. The logo, the error page's Home button and the redirect from <c>/</c> all read it, so they cannot differ.</summary>
public static class HomeLink
{
    /// <summary>The first Main link in the signed-in shell. <c>null</c> means there is none.</summary>
    public static NavLink? For(NavLinks nav, bool signedInChrome)
    {
        ArgumentNullException.ThrowIfNull(nav);
        return signedInChrome && nav.For(NavArea.Main) is [var first, ..] ? first : null;
    }
}
