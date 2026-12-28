using System.Net;
using System.Net.Sockets;

namespace Tokama.Shared.Web;

/// <summary>The rate-limit partition of a visitor, for the slices that limit by client address.</summary>
internal static class ClientAddress
{
    public static string PartitionKey(IPAddress? address)
    {
        if (address is null)
        {
            return "none";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return "4:" + address;
        }

        // One /64 is one visitor: an IPv6 customer controls the whole prefix.
        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return "6:" + new IPAddress(bytes) + "/64";
    }
}
