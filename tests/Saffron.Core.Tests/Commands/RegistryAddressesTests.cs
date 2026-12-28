using System.Net;
using Saffron.Core.Commands.Registry;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-4: the proxy refuses a resolved address that is loopback, private (RFC 1918, ULA), link-local, CGNAT,
/// multicast, unspecified, or IPv4-mapped to any of these, so no DNS answer can reach the user's own network. One case per range,
/// at its edges.
/// </summary>
public sealed class RegistryAddressesTests
{
    [Theory]
    [InlineData("0.0.0.0")] // unspecified, 0.0.0.0/8
    [InlineData("0.255.255.255")]
    [InlineData("10.0.0.0")] // RFC 1918
    [InlineData("10.255.255.255")]
    [InlineData("100.64.0.0")] // CGNAT, 100.64/10
    [InlineData("100.127.255.255")]
    [InlineData("127.0.0.1")] // loopback, 127/8
    [InlineData("127.255.255.254")]
    [InlineData("169.254.0.1")] // link-local, cloud metadata
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.0")] // RFC 1918, 172.16/12
    [InlineData("172.31.255.255")]
    [InlineData("192.0.0.1")] // IETF protocol assignments
    [InlineData("192.0.2.1")] // documentation
    [InlineData("192.168.0.1")] // RFC 1918
    [InlineData("192.168.255.255")]
    [InlineData("198.18.0.1")] // benchmarking, 198.18/15
    [InlineData("198.19.255.255")]
    [InlineData("198.51.100.1")] // documentation
    [InlineData("203.0.113.1")] // documentation
    [InlineData("224.0.0.1")] // multicast
    [InlineData("239.255.255.255")]
    [InlineData("240.0.0.1")] // reserved
    [InlineData("255.255.255.255")] // broadcast
    public void A_private_or_special_ipv4_address_is_refused(string address)
    {
        RegistryAddresses.IsReachable(IPAddress.Parse(address)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("::")] // unspecified
    [InlineData("::1")] // loopback
    [InlineData("::10.0.0.1")] // IPv4-compatible
    [InlineData("::ffff:127.0.0.1")] // IPv4-mapped loopback
    [InlineData("::ffff:10.0.0.1")] // IPv4-mapped RFC 1918
    [InlineData("::ffff:169.254.169.254")] // IPv4-mapped link-local
    [InlineData("::ffff:100.64.0.1")] // IPv4-mapped CGNAT
    [InlineData("::ffff:0.0.0.0")] // IPv4-mapped unspecified
    [InlineData("::ffff:224.0.0.1")] // IPv4-mapped multicast
    [InlineData("fc00::1")] // ULA, fc00::/7
    [InlineData("fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff")]
    [InlineData("fe80::1")] // link-local, fe80::/10
    [InlineData("febf:ffff::1")]
    [InlineData("fec0::1")] // site-local (deprecated)
    [InlineData("ff02::1")] // multicast
    [InlineData("ff0e::1")]
    [InlineData("2001:db8::1")] // documentation
    [InlineData("2001:0::1")] // Teredo
    [InlineData("64:ff9b::10.0.0.1")] // NAT64 to a private address
    [InlineData("64:ff9b:1::1")] // local-use NAT64
    [InlineData("2002:0a00:0001::1")] // 6to4 of 10.0.0.1
    [InlineData("2002:7f00:0001::1")] // 6to4 of 127.0.0.1
    [InlineData("100::1")] // discard
    [InlineData("4000::1")] // outside global unicast, 2000::/3
    public void A_private_or_special_ipv6_address_is_refused(string address)
    {
        RegistryAddresses.IsReachable(IPAddress.Parse(address)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("9.255.255.255")] // just below 10/8
    [InlineData("11.0.0.0")] // just above 10/8
    [InlineData("100.63.255.255")] // just below CGNAT
    [InlineData("100.128.0.0")] // just above CGNAT
    [InlineData("172.15.255.255")] // just below 172.16/12
    [InlineData("172.32.0.0")] // just above 172.16/12
    [InlineData("104.16.0.1")]
    [InlineData("223.255.255.255")] // just below multicast
    [InlineData("::ffff:104.16.0.1")] // IPv4-mapped public
    [InlineData("2606:4700::6810:1")]
    [InlineData("2a04:4e42::223")]
    [InlineData("64:ff9b::104.16.0.1")] // NAT64 to a public address
    [InlineData("2002:6810:0001::1")] // 6to4 of a public address
    public void A_public_address_is_reachable(string address)
    {
        RegistryAddresses.IsReachable(IPAddress.Parse(address)).ShouldBeTrue();
    }

    [Fact]
    public void A_scoped_ipv6_address_is_judged_by_its_address()
    {
        RegistryAddresses.IsReachable(IPAddress.Parse("fe80::1%2")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("198.51.99.7", true)]
    [InlineData("::ffff:198.51.99.7", true)]
    [InlineData("198.51.100.7", false)]
    [InlineData("::ffff:198.51.100.7", false)]
    public void An_IPv4_address_in_an_IPv6_one_is_on_the_network_it_is_on_itself(string address, bool on) =>
        RegistryAddresses.AnyOn([IPNetwork.Parse("198.51.99.0/24")], [IPAddress.Parse(address)]).ShouldBe(on);
}
