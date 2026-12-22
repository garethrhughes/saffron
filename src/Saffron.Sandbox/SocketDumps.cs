using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// The host's Unix sockets for one command, from <c>NETLINK_SOCK_DIAG</c> dumps (feature 0023, infosec F-4). One dump is not
/// a single moment across its datagrams: a socket can move between parts of the list while it is read and be missed. So the
/// sockets listed are those of two dumps together, and a socket is taken to have closed only when two further dumps both
/// leave it out, and still to be open only by two made after it was looked for. A dump that cannot be made or read refuses the
/// command; a further one that cannot leaves the socket listed.
/// </summary>
internal sealed class SocketDumps(Func<byte[], IReadOnlyList<byte[]>> dump, Func<uint> nextSequence, CancellationToken cancellationToken = default)
{
    /// <summary>How many times one listing's sockets are looked for again, two dumps each: a service whose connections close one after another could ask for one each.</summary>
    public const int MostFurther = 10;

    private readonly HashSet<string> _listed = new(StringComparer.Ordinal);
    private Further? _again;
    private int _further;

    /// <summary>
    /// Every socket either of two dumps lists, once each. A listener and each connection it accepted have one name and one file
    /// between them, and are each listed: only the listener may be left when one of them is asked about (infosec M-1, issue #63).
    /// </summary>
    public IReadOnlyList<DiagSocket> Listed() => [.. Once().Concat(Once()).Where(socket => _listed.Add(Key(socket)))];

    /// <summary>
    /// This socket is in one of two further dumps, or they could not be made. It is known by its own inode, not by its file's
    /// alone (issue #63): a file system gives a removed file's number to the next one made, so another program's new socket was
    /// taken for one that had closed. A socket <see cref="Listed"/> did not list, with this one's name and file, counts as this
    /// one: no one else asks about it, and it may be the listener of this closed connection, missed by both dumps. A further dump
    /// made for an earlier socket proves only that one is gone: what it still lists may have closed since, so it is looked for again, at most <see cref="MostFurther"/> times for one listing;
    /// after that a socket the last of them lists counts as open, and refuses the command (infosec L-1).
    /// </summary>
    public bool StillListed(DiagSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (_again is not null && !_again.Has(socket))
        {
            return false;
        }

        if (++_further > MostFurther)
        {
            return true;
        }

        try
        {
            List<DiagSocket> found = [.. Once().Concat(Once())];
            _again = new([.. found.Select(Key)], [.. found.Where(each => !_listed.Contains(Key(each))).Select(PlaceOf)]);
        }
        catch (SandboxStartException)
        {
            return true;
        }

        return _again.Has(socket);
    }

    /// <summary>The sockets of the further dumps, and the name and file of each that <see cref="Listed"/> did not list.</summary>
    private sealed record Further(HashSet<string> Sockets, HashSet<string> NotListed)
    {
        public bool Has(DiagSocket socket) => Sockets.Contains(Key(socket)) || NotListed.Contains(PlaceOf(socket));
    }

    private IReadOnlyList<DiagSocket> Once()
    {
        cancellationToken.ThrowIfCancellationRequested();
        uint sequence = nextSequence();
        try
        {
            return UnixDiag.Parse(dump(UnixDiag.Request(sequence)), sequence);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }
    }

    /// <summary>One socket: its own inode, and its name and file.</summary>
    private static string Key(DiagSocket socket) => socket.SocketInode.ToString(System.Globalization.CultureInfo.InvariantCulture) + '|' + PlaceOf(socket);

    /// <summary>A name and a file, which a listener shares with its connections.</summary>
    private static string PlaceOf(DiagSocket socket) =>
        string.Join(
            '|',
            socket.IsAbstract ? "a" : "p",
            socket.Name is null ? "-" : Encoding.Latin1.GetString(socket.Name),
            socket.FileInode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            socket.FileDevice?.ToString() ?? "-");
}
