using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Web;

public static class CrossSite
{
    /// <summary>
    /// Whether the browser says that another site caused this request. A page cannot change <c>Sec-Fetch-Site</c>.
    /// <c>none</c> is a typed address or a bookmark. Browsers send the header only to https and localhost, and a client
    /// that sends none passes: this is never the only check of a request.
    /// </summary>
    public static bool FromAnotherSite(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var site = request.Headers["Sec-Fetch-Site"];
        return site.Count > 0 && site != "same-origin" && site != "none";
    }
}
