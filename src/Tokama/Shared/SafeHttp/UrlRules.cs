using System.Globalization;
using System.Net;
using Tokama.Shared.Text;

namespace Tokama.Shared.SafeHttp;

internal static class UrlRules
{
    private static readonly string[] _blockedSuffixes = [".local", ".internal", ".railway.internal"];

    /// <summary>Returns null when the URL is allowed.</summary>
    /// <param name="home">The host and port the owner allowed, or null. It lifts the rules for names, ports and private addresses for itself only.</param>
    public static SafeHttpError? Check(Uri url, bool allowLoopback, HomeHost? home = null)
    {
        if (!TryHost(url, out var host, out var ip))
        {
            return SafeHttpError.InvalidUrl;
        }

        if (ip is null)
        {
            if (IsThisMachine(host))
            {
                return SafeHttpError.Blocked;
            }

            if (home?.Matches(url) == true)
            {
                return null;
            }

            // A name without a dot (postgres, redis) can only mean an internal service: refuse it before any
            // DNS lookup, so the answer cannot reveal which internal names exist.
            return !host.Contains('.', StringComparison.Ordinal) || IsBlockedName(host)
                ? SafeHttpError.Blocked
                : PortCheck(url);
        }

        if ((allowLoopback && IPAddress.IsLoopback(ip)) || (IpRules.IsOwnNetwork(ip) && home?.Matches(url) == true))
        {
            return null;
        }

        return IpRules.IsBlocked(ip) ? SafeHttpError.Blocked : PortCheck(url);
    }

    /// <summary>
    /// The host of an http or https address without user info: a name in lower case and punycode without the dot at the
    /// end, or an IP address, with an IPv4 address inside IPv6 taken out. False when there is none.
    /// </summary>
    public static bool TryHost(Uri url, out string name, out IPAddress? ip)
    {
        name = "";
        ip = null;
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        // With user info, or a host that cannot be written back: reading IdnHost below would throw for such a host.
        if (!CanonicalUrl.CanWriteBack(url))
        {
            return false;
        }

        switch (url.HostNameType)
        {
            case UriHostNameType.IPv4:
                ip = IPAddress.Parse(url.Host);
                break;
            case UriHostNameType.IPv6:
                if (url.IdnHost.Contains('%', StringComparison.Ordinal) ||
                    !IPAddress.TryParse(url.Host.Trim('[', ']'), out ip))
                {
                    return false;
                }

                break;
            case UriHostNameType.Dns:
                var host = url.IdnHost;
                if (host.EndsWith('.'))
                {
                    host = host[..^1];
                }

                if (host.Length == 0 || host.EndsWith('.'))
                {
                    return false;
                }

                try
                {
                    host = new IdnMapping().GetAscii(host).ToLowerInvariant();
                }
                catch (ArgumentException)
                {
                    return false;
                }

                if (!IPAddress.TryParse(host, out ip))
                {
                    name = host;
                }

                break;
            default:
                return false;
        }

        if (ip is { IsIPv4MappedToIPv6: true })
        {
            ip = ip.MapToIPv4();
        }

        return true;
    }

    public static bool IsThisMachine(string host) =>
        host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal);

    private static SafeHttpError? PortCheck(Uri url) => url.Port is 80 or 443 ? null : SafeHttpError.Blocked;

    private static bool IsBlockedName(string host)
    {
        foreach (var suffix in _blockedSuffixes)
        {
            if (host.EndsWith(suffix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
