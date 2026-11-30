using System.Net.Sockets;
using System.Runtime.InteropServices;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Linux.Bridge;

/// <summary>
/// The peer of a connected Unix socket from the kernel (<c>SO_PEERCRED</c>; feature 0003, section 2.4, check 1):
/// <c>struct ucred</c>, three native 32-bit fields, pid, uid and gid, as they were when the peer connected. Anything that
/// cannot be read is null, and the hub refuses (<c>peer_user</c>).
/// </summary>
public sealed class SoPeerCredReader : IPeerCredentialReader
{
    private const int SolSocket = 1;
    private const int SoPeerCred = 17;
    private const int UcredBytes = 12;

    public PeerCredential? Read(Socket connected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        if (connected.AddressFamily != AddressFamily.Unix || !connected.Connected)
        {
            return null;
        }

        Span<byte> credential = stackalloc byte[UcredBytes];
        try
        {
            if (connected.GetRawSocketOption(SolSocket, SoPeerCred, credential) != UcredBytes)
            {
                return null;
            }
        }
        catch (SocketException)
        {
            return null;
        }

        int pid = MemoryMarshal.Read<int>(credential);
        uint user = MemoryMarshal.Read<uint>(credential[4..]);
        uint group = MemoryMarshal.Read<uint>(credential[8..]);
        return pid > 0 ? new PeerCredential(pid, user, group) : null;
    }
}
