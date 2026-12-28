using System.Net;
using IPNetwork = System.Net.IPNetwork;

namespace Tokama.Shared.SafeHttp;

internal static class IpRules
{
    private static readonly IPNetwork[] _blockedV4 = Parse(
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24",
        "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4");

    // IPv6 is default-deny: only 2000::/3 (global unicast) is allowed, minus these. Everything else
    // (::/128, ::1, ::/96, fc00::/7, fe80::/10, fec0::/10, ff00::/8, 64:ff9b:1::/48, ...) is refused by that rule.
    private static readonly IPNetwork[] _blockedV6 = Parse("2001::/23", "2001:db8::/32", "3fff::/20");

    // For the owner's mail server (Shared/Email), never for feeds.
    private static readonly IPNetwork[] _homeNetwork = Parse(
        "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "::1/128", "fc00::/7");

    // Most clouds serve their metadata on link-local, some also inside private ranges: this list does not cover those.
    private static readonly IPNetwork[] _neverAllowed = Parse(
        "0.0.0.0/8", "169.254.0.0/16", "224.0.0.0/4", "240.0.0.0/4", "::/128", "fe80::/10", "ff00::/8");

    private static readonly IPNetwork[] _ownNetwork = Parse(
        "10.0.0.0/8", "100.64.0.0/10", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7");

    // Metadata addresses of two cloud providers inside those ranges.
    private static readonly IPNetwork[] _metadata = Parse("100.100.100.200/32", "fd00:ec2::254/128");

    private static readonly IPNetwork[] _neverRead = Parse(
        "0.0.0.0/8", "127.0.0.0/8", "169.254.0.0/16", "224.0.0.0/4", "240.0.0.0/4", "::/128", "::1/128", "fe80::/10", "ff00::/8");

    private static readonly IPNetwork _nat64 = IPNetwork.Parse("64:ff9b::/96");
    private static readonly IPNetwork _sixToFour = IPNetwork.Parse("2002::/16");
    private static readonly IPNetwork _globalUnicast = IPNetwork.Parse("2000::/3");

    public static bool IsBlocked(IPAddress address)
    {
        // Must stay FIRST. IPNetwork.Contains gives wrong answers for IPv4-mapped addresses against any IPv6 network
        // (for example ::ffff:10.0.0.1 is "in" 2000::/3), so a mapped address must be unwrapped to its IPv4 before any
        // IPv6 range check. Moving this below the 2000::/3 check makes the guard fail open.
        // Never use IPNetwork for ::ffff:0:0/96 either: it does not match mapped addresses.
        if (address.IsIPv4MappedToIPv6)
        {
            return IsBlocked(address.MapToIPv4());
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return Contains(_blockedV4, address);
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return true;
        }

        var bytes = new byte[16];
        if (!address.TryWriteBytes(bytes, out _))
        {
            return true;
        }

        // Runs before the 2000::/3 rule: the prefix is outside it.
        if (_nat64.Contains(address))
        {
            return IsBlocked(new IPAddress(bytes.AsSpan(12, 4)));
        }

        if (!_globalUnicast.Contains(address))
        {
            return true;
        }

        if (_sixToFour.Contains(address))
        {
            return IsBlocked(new IPAddress(bytes.AsSpan(2, 4)));
        }

        return Contains(_blockedV6, address);
    }

    /// <summary>An address on the owner's own network or machine, where mail may travel without TLS.</summary>
    public static bool IsHomeNetwork(IPAddress address) => Contains(_homeNetwork, Unwrap(address));

    /// <summary>No mail server has such an address.</summary>
    public static bool IsNeverAllowed(IPAddress address)
    {
        var unwrapped = Unwrap(address);
        return unwrapped.AddressFamily is not (System.Net.Sockets.AddressFamily.InterNetwork or System.Net.Sockets.AddressFamily.InterNetworkV6)
            || Contains(_neverAllowed, unwrapped);
    }

    // IPv4-mapped and NAT64 addresses reach the IPv4 address inside them. See the note in IsBlocked.
    private static IPAddress Unwrap(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && _nat64.Contains(address)
            ? new IPAddress(address.GetAddressBytes().AsSpan(12, 4))
            : address;
    }

    /// <summary>
    /// Private, Tailscale and Docker addresses: what the owner can allow for a feed. Not loopback, not link-local, and not
    /// the known metadata addresses inside those ranges. Never a reason by itself to connect: that takes a
    /// <see cref="HomeHost"/>.
    /// </summary>
    public static bool IsOwnNetwork(IPAddress address)
    {
        var unmapped = Unmap(address);
        return Contains(_ownNetwork, unmapped) && !Contains(_metadata, unmapped);
    }

    /// <summary>
    /// This machine, link-local, multicast, broadcast and the unspecified address. Not all cloud metadata is here: some
    /// providers serve it inside the private ranges, which <see cref="IsOwnNetwork"/> leaves out.
    /// </summary>
    public static bool IsNeverRead(IPAddress address) => Contains(_neverRead, Unmap(address));

    // Before any range check, see the note in IsBlocked. NAT64 and 6to4 forms are not unwrapped: they stay refused.
    private static IPAddress Unmap(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool Contains(IPNetwork[] networks, IPAddress address)
    {
        foreach (var network in networks)
        {
            if (network.Contains(address))
            {
                return true;
            }
        }

        return false;
    }

    private static IPNetwork[] Parse(params string[] cidrs) => [.. cidrs.Select(IPNetwork.Parse)];
}
