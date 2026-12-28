using System.Net;
using Tokama.Shared.Web;

namespace Tokama.Tests.Shared.Web;

public sealed class ClientAddressTests
{
    [Theory]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("fe80::1%3", "fe80::1", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("203.0.113.7", "2001:db8::1", false)]
    public void Partition_is_one_per_visitor(string first, string second, bool same)
    {
        var a = ClientAddress.PartitionKey(IPAddress.Parse(first));
        var b = ClientAddress.PartitionKey(IPAddress.Parse(second));

        Assert.Equal(same, a == b);
    }

    [Fact]
    public void No_address_is_one_shared_partition() => Assert.Equal("none", ClientAddress.PartitionKey(null));
}
