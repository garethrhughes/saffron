using System.Net;
using System.Net.Sockets;

namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0025, AC-4 (ADR 0068, point 6): which resolved addresses the proxy may connect to, so no DNS answer can reach the
/// user's own network or this computer. IPv4: everything but loopback, RFC 1918, CGNAT, link-local, 0/8, multicast, reserved,
/// broadcast, the documentation, benchmarking and protocol blocks. IPv6: global unicast (2000::/3) only, less documentation,
/// Teredo, and 6to4 or NAT64 forms of an IPv4 address that is refused; IPv4-mapped and IPv4-compatible forms are judged as
/// IPv4. Pure.
/// </summary>
public static class RegistryAddresses
{
    /// <summary>IPv4 blocks never reached: (first address, prefix length).</summary>
    private static readonly (uint Network, int Prefix)[] RefusedV4 =
    [
        (0x00000000, 8), // 0/8, unspecified and "this network"
        (0x0A000000, 8), // 10/8
        (0x64400000, 10), // 100.64/10, CGNAT
        (0x7F000000, 8), // 127/8, loopback
        (0xA9FE0000, 16), // 169.254/16, link-local and cloud metadata
        (0xAC100000, 12), // 172.16/12
        (0xC0000000, 24), // 192.0.0/24, protocol assignments
        (0xC0000200, 24), // 192.0.2/24, documentation
        (0xC0586300, 24), // 192.88.99/24, 6to4 relay
        (0xC0A80000, 16), // 192.168/16
        (0xC6120000, 15), // 198.18/15, benchmarking
        (0xC6336400, 24), // 198.51.100/24, documentation
        (0xCB007100, 24), // 203.0.113/24, documentation
        (0xE0000000, 4), // 224/4, multicast
        (0xF0000000, 4), // 240/4, reserved and broadcast
    ];

    /// <summary>Whether the proxy may connect to <paramref name="address"/>.</summary>
    public static bool IsReachable(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            return IsReachableV4(address.MapToIPv4().GetAddressBytes());
        }

        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsReachableV4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsReachableV6(address.GetAddressBytes()),
            _ => false,
        };
    }

    /// <summary>Whether any of <paramref name="addresses"/> is on one of <paramref name="networks"/>, an IPv4 address in an IPv6 one judged as itself.</summary>
    public static bool AnyOn(IReadOnlyList<IPNetwork> networks, IReadOnlyList<IPAddress> addresses) =>
        addresses.Select(address => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).Any(address => networks.Any(network => network.Contains(address)));

    private static bool IsReachableV4(ReadOnlySpan<byte> bytes)
    {
        uint value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        return !RefusedV4.Any(block => (value & Mask(block.Prefix)) == block.Network);
    }

    private static uint Mask(int prefix) => prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);

    private static bool IsReachableV6(byte[] bytes)
    {
        // ::/96, IPv4-compatible (and so :: and ::1): never reached.
        if (bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0)
        {
            return false;
        }

        // 64:ff9b::/96, NAT64: as the IPv4 address it carries. 64:ff9b:1::/48, local-use NAT64: never.
        if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b)
        {
            return bytes.AsSpan(4, 8).IndexOfAnyExcept((byte)0) < 0 && IsReachableV4(bytes.AsSpan(12, 4));
        }

        // Only global unicast, 2000::/3: ULA (fc00::/7), link-local and site-local (fe80::/9 to fec0::/10), multicast (ff00::/8),
        // the discard prefix (100::/64) and all else are outside it.
        if ((bytes[0] & 0xE0) != 0x20)
        {
            return false;
        }

        // 2001::/32, Teredo; 2001:db8::/32, documentation.
        if (bytes[0] == 0x20 && bytes[1] == 0x01 && ((bytes[2] == 0x00 && bytes[3] == 0x00) || (bytes[2] == 0x0d && bytes[3] == 0xb8)))
        {
            return false;
        }

        // 2002::/16, 6to4: as the IPv4 address it carries.
        return bytes[0] != 0x20 || bytes[1] != 0x02 || IsReachableV4(bytes.AsSpan(2, 4));
    }
}
