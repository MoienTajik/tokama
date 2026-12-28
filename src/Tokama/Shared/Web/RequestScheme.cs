using System.Net;
using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Web;

/// <summary>
/// Whether the browser reached Tokama over https. The only code that reads <c>X-Forwarded-Proto</c>. The answer decides
/// the <c>Secure</c> flag and the names of the cookies (<see cref="SchemeCookies"/>), and the scheme of
/// <see cref="Address"/>. A request with a forged header changes only what its own sender is shown or saves.
/// </summary>
public static class RequestScheme
{
    /// <summary>True on an https connection, or when the first value of the proxy's header says https.</summary>
    public static bool IsHttps(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IsHttps)
        {
            return true;
        }

        var forwarded = request.Headers["X-Forwarded-Proto"].ToString();
        var comma = forwarded.IndexOf(',', StringComparison.Ordinal);
        return forwarded.AsSpan(0, comma < 0 ? forwarded.Length : comma).Trim()
            .Equals("https", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The address this browser uses for Tokama, as <c>scheme://host[:port]</c>. Behind a proxy that ends https, the
    /// request's own scheme is http, so <c>HttpRequest.Scheme</c> is banned.
    /// </summary>
    public static string Address(HttpRequest request) =>
        (IsHttps(request) ? "https://" : "http://") + request.Host.ToUriComponent();

    /// <summary>
    /// Plain http to another machine. Judged by the host, not the client address: in Docker a browser on the same
    /// machine arrives from the bridge's address.
    /// </summary>
    public static bool CrossesNetworkInClear(HttpRequest request)
    {
        if (IsHttps(request))
        {
            return false;
        }

        var host = request.Host.Host;
        return !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            && !(IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
    }
}
