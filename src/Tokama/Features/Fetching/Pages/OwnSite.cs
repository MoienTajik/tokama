using Tokama.Shared.Text;

namespace Tokama.Features.Fetching.Pages;

/// <summary>
/// Whether an address is on the feed's own site: on the host of the feed or of its site, without a leading <c>www.</c>.
/// A product rule, not a protection: the feed itself says what its site is. What protects other sites is the rate
/// (<see cref="PageHosts"/>, <see cref="HostThrottle"/>, robots.txt).
/// </summary>
internal static class OwnSite
{
    public static bool Is(Uri address, string feedUrl, string? siteUrl) => IsOn(address, feedUrl) || IsOn(address, siteUrl);

    /// <summary>The name of a site: the host in lower case, without a leading <c>www.</c> or a dot at the end.</summary>
    public static string Name(Uri url)
    {
        var host = url.IdnHost.ToLowerInvariant().TrimEnd('.');
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    /// <summary>Whether two addresses are on one host, by <see cref="Name"/>. False when the second is no address.</summary>
    public static bool IsOn(Uri address, string? of) => WebAddress.TryParse(of, out var site) && Name(address) == Name(site);
}
