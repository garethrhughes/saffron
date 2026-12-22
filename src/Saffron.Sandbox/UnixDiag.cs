using System.Buffers.Binary;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// One Unix socket as a <c>NETLINK_SOCK_DIAG</c> dump gives it (ADR 0067, point 2, as built).
/// </summary>
/// <param name="Name">The name as the kernel keeps it, raw: a path without its ending NUL, or an abstract name without its leading NUL; null when it has none.</param>
/// <param name="IsAbstract">The name is abstract (it began with a NUL byte): it has no place in any file system.</param>
/// <param name="FileInode">The inode of the socket's file (<c>UNIX_DIAG_VFS</c>, the low 32 bits); null when it has no file: unnamed or abstract. An accepted connection has its listener's name and file.</param>
/// <param name="FileDevice">The file system the socket's file is on; null when it has none.</param>
/// <param name="SocketInode">The socket's own inode (<c>udiag_ino</c>): what a holder's descriptor links to, <c>socket:[N]</c>; the only thing that tells a listener from its connections here.</param>
/// <param name="Listening">It is in the kernel's listening state. For a count only: a datagram socket never is, and is reached all the same.</param>
internal sealed record DiagSocket(byte[]? Name, bool IsAbstract, uint? FileInode, HostDevice? FileDevice, uint SocketInode = 0, bool Listening = false);

/// <summary>
/// The <c>NETLINK_SOCK_DIAG</c> request for every Unix socket with its name and file (<c>UDIAG_SHOW_NAME | UDIAG_SHOW_VFS</c>),
/// and the reader of its answer. Pure: the dump itself is <see cref="Posix.DumpUnixSockets"/>, and a test feeds raw datagrams.
/// Anything not as the kernel writes it refuses the command (<see cref="SandboxReasons.HostSocketUnsafe"/>).
/// </summary>
internal static class UnixDiag
{
    private const int HeaderLength = 16;
    private const int RequestLength = 24;
    private const int MessageLength = 16;
    private const int AttributeHeader = 4;

    private const ushort SockDiagByFamily = 20;
    private const ushort Noop = 1;
    private const ushort Error = 2;
    private const ushort Done = 3;
    private const ushort RequestFlag = 0x1;
    private const ushort DumpFlags = 0x300;
    private const ushort DumpInterrupted = 0x10;

    private const byte UnixFamily = 1;
    private const uint EveryState = 0xFFFFFFFF;
    private const uint ShowName = 0x1;
    private const uint ShowFile = 0x2;
    private const byte ListenState = 10;
    private const ushort NameAttribute = 0;
    private const ushort FileAttribute = 1;

    /// <summary>The request, numbered <paramref name="sequence"/>.</summary>
    public static byte[] Request(uint sequence)
    {
        byte[] request = new byte[HeaderLength + RequestLength];
        Span<byte> span = request;
        BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)request.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], SockDiagByFamily);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], RequestFlag | DumpFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], sequence);
        span[HeaderLength] = UnixFamily;
        BinaryPrimitives.WriteUInt32LittleEndian(span[(HeaderLength + 4)..], EveryState);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(HeaderLength + 12)..], ShowName | ShowFile);
        return request;
    }

    /// <summary>The datagram holds the message that ends a dump (done or an error), or cannot be read: either way nothing more is to be waited for.</summary>
    public static bool Ends(byte[] datagram)
    {
        ArgumentNullException.ThrowIfNull(datagram);
        int at = 0;
        while (at + HeaderLength <= datagram.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(datagram.AsSpan(at));
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(datagram.AsSpan(at + 4));
            if (type is Done or Error || length < HeaderLength || length > datagram.Length - at)
            {
                return true;
            }

            at += Aligned((int)length);
        }

        return at != datagram.Length;
    }

    /// <summary>Every socket the datagrams of the dump numbered <paramref name="sequence"/> list, in order. Throws when they are not a whole, well-made dump.</summary>
    public static IReadOnlyList<DiagSocket> Parse(IReadOnlyList<byte[]> datagrams, uint sequence)
    {
        ArgumentNullException.ThrowIfNull(datagrams);
        List<DiagSocket> sockets = [];
        for (int index = 0; index < datagrams.Count; index++)
        {
            ReadOnlySpan<byte> datagram = datagrams[index];
            int at = 0;
            while (at < datagram.Length)
            {
                if (datagram.Length - at < HeaderLength)
                {
                    throw Unsafe();
                }

                uint length = BinaryPrimitives.ReadUInt32LittleEndian(datagram[at..]);
                ushort type = BinaryPrimitives.ReadUInt16LittleEndian(datagram[(at + 4)..]);
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(datagram[(at + 6)..]);
                uint numbered = BinaryPrimitives.ReadUInt32LittleEndian(datagram[(at + 8)..]);
                if (length < HeaderLength || length > datagram.Length - at || numbered != sequence || (flags & DumpInterrupted) != 0)
                {
                    throw Unsafe();
                }

                ReadOnlySpan<byte> body = datagram.Slice(at + HeaderLength, (int)length - HeaderLength);
                switch (type)
                {
                    case Done:
                        // The end, its code 0 (a dump cut short by an error ends with the error's code): nothing may follow it.
                        return body.Length >= sizeof(int) && BinaryPrimitives.ReadInt32LittleEndian(body) == 0
                            && Aligned(at + (int)length) >= datagram.Length && index == datagrams.Count - 1 ? sockets : throw Unsafe();
                    case SockDiagByFamily:
                        sockets.Add(Socket(body));
                        break;
                    case Noop:
                        break;
                    default:
                        // An error, or a message no dump of this kind holds.
                        throw Unsafe();
                }

                at = Aligned(at + (int)length);
            }
        }

        // No end: the dump was cut short.
        throw Unsafe();
    }

    private static DiagSocket Socket(ReadOnlySpan<byte> body)
    {
        if (body.Length < MessageLength || body[0] != UnixFamily)
        {
            throw Unsafe();
        }

        byte[]? name = null;
        bool isAbstract = false;
        uint? inode = null;
        HostDevice? device = null;
        int at = MessageLength;
        while (at < body.Length)
        {
            if (body.Length - at < AttributeHeader)
            {
                throw Unsafe();
            }

            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(body[at..]);
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(body[(at + 2)..]);
            if (length < AttributeHeader || length > body.Length - at)
            {
                throw Unsafe();
            }

            ReadOnlySpan<byte> value = body.Slice(at + AttributeHeader, length - AttributeHeader);
            if (type == NameAttribute)
            {
                (name, isAbstract) = Name(value);
            }
            else if (type == FileAttribute)
            {
                if (value.Length < 8)
                {
                    throw Unsafe();
                }

                inode = BinaryPrimitives.ReadUInt32LittleEndian(value);
                device = HostDevice.FromKernel(BinaryPrimitives.ReadUInt32LittleEndian(value[4..]));
            }

            at = Aligned(at + length);
        }

        return new DiagSocket(name, isAbstract, inode, device, BinaryPrimitives.ReadUInt32LittleEndian(body[4..]), Listening: body[2] == ListenState);
    }

    /// <summary>
    /// The name, raw. An abstract name starts with a NUL byte and may hold anything. A path name ends with the NUL the kernel
    /// added (one, at the end) and holds no other: anything else is not a name the kernel would keep.
    /// </summary>
    private static (byte[]? Name, bool IsAbstract) Name(ReadOnlySpan<byte> value)
    {
        if (value.Length == 0)
        {
            return (null, false);
        }

        if (value[0] == 0)
        {
            return (value[1..].ToArray(), true);
        }

        ReadOnlySpan<byte> path = value[^1] == 0 ? value[..^1] : value;
        return path.Contains((byte)0) ? throw Unsafe() : (path.ToArray(), false);
    }

    private static int Aligned(int length) => (length + 3) & ~3;

    private static SandboxStartException Unsafe() => new(SandboxReasons.HostSocketUnsafe);
}
