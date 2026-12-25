using System.Net;
using System.Net.Sockets;
using Saffron.Core.Commands.Registry;

namespace Saffron.Core.Connections;

/// <summary>
/// Which address a web server's name may lead to, or be (feature 0042, AC-6). A project's chooses among public ones only, by the rule of the registry proxy
/// (R-080), so that a repository can't point Saffron into the user's own network. The user's own may lead into that too, for a company's network or a VPN. An
/// IPv4 address inside an IPv6 one is judged as itself. Pure.
/// </summary>
public static class WebPlaces
{
    private const int Version4Length = 4;

    public static bool MayBeContacted(IPAddress address, bool isUsersOwn)
    {
        ArgumentNullException.ThrowIfNull(address);
        return RegistryAddresses.IsReachable(address) || (isUsersOwn && IsPrivate(address));
    }

    /// <summary>A private or CGNAT address of version 4, or a unique-local one of version 6.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        byte[] bytes = (Version4In(address) ?? address).GetAddressBytes();
        return bytes.Length == Version4Length
            ? bytes is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [100, >= 64 and <= 127, ..]
            : (bytes[0] & 0xFE) == 0xFC;
    }

    /// <summary>The IPv4 address <paramref name="address"/> carries: mapped, compatible, NAT64's well-known prefix or 6to4. Null when it carries none.</summary>
    internal static IPAddress? Version4In(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.Equals(IPAddress.IPv6Loopback) || IsUnspecified(address))
        {
            return null;
        }

        byte[] bytes = address.GetAddressBytes();
        bool isCompatible = bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0;
        bool isNat64 = bytes is [0x00, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0, ..];
        return address.IsIPv4MappedToIPv6 || isCompatible || isNat64 ? new IPAddress(bytes.AsSpan(12, Version4Length))
            : bytes is [0x20, 0x02, ..] ? new IPAddress(bytes.AsSpan(2, Version4Length))
            : null;
    }

    internal static bool IsUnspecified(IPAddress address) => address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
}
