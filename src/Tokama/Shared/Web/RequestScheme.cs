using System.Net;
using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Web;

/// <summary>
/// Whether the browser reached Tokama over https. The only code that reads <c>X-Forwarded-Proto</c>, and the answer
/// decides only the <c>Secure</c> flag and the names of the cookies (<see cref="SchemeCookies"/>): never an address, a
/// redirect or a link. A forged header over plain http therefore breaks only the forger's own cookies.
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
