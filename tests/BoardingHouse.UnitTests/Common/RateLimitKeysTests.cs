using System.Net;
using BoardingHouse.Api.Common.RateLimiting;

namespace BoardingHouse.UnitTests.Common;

public class RateLimitKeysTests
{
    [Theory]
    [InlineData("203.0.113.5", "ip:203.0.113.5")]
    [InlineData("::ffff:203.0.113.5", "ip:203.0.113.5")]
    [InlineData("2001:db8:1:2:3:4:5:6", "ip:2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff::1", "ip:2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "ip:2001:db8:1:3::/64")]
    public void ForAddress_GroupsTheAddressesOfOneClient(string address, string expected) =>
        Assert.Equal(expected, RateLimitKeys.ForAddress(IPAddress.Parse(address)));

    [Fact]
    public void ForAddress_NoAddress_UsesOneSharedKey() =>
        Assert.Equal("ip:unknown", RateLimitKeys.ForAddress(null));
}
