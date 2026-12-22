namespace Saffron.Sandbox;

/// <summary>
/// Where the host-socket cover reads the host (ADR 0067, point 2, as built): the <c>NETLINK_SOCK_DIAG</c> dump, given the
/// request; <c>/proc/self/mountinfo</c>; the host's files, each entry's device its mount's in the table given (none: as
/// <c>statx</c> gives it); the folders anyone may write that are hidden as <c>/tmp</c> is; and who holds a socket. A test
/// gives its own.
/// </summary>
internal sealed record HostSocketSources(
    Func<byte[], IReadOnlyList<byte[]>> Dump, Func<string> MountInfo, Func<MountTable?, IHostFiles> Files, IReadOnlyList<string> SharedFolderCandidates)
{
    /// <summary>Who holds a socket, by its own inode (infosec N-1): a new table for each listing, read only if a socket needs it (C-2), until the start is stopped.</summary>
    public Func<CancellationToken, IProcessTable> Processes { get; init; } = static stop => new SystemProcessTable(stop: stop);

    /// <summary>Hidden wherever it is a folder, sticky or not.</summary>
    public const string AlwaysHidden = "/var/tmp";

    /// <summary>
    /// The usual places a distribution leaves a folder anyone may write under a shown one: a bounded list, checked each
    /// command. <c>/tmp</c>, <c>/run</c> (and <c>/run/lock</c>) and <c>/dev/shm</c> are the sandbox's own already.
    /// </summary>
    public static IReadOnlyList<string> UsualSharedFolders { get; } = [AlwaysHidden, "/var/crash", "/var/lib/php/sessions", "/var/metrics"];

    public static HostSocketSources System { get; } =
        new(Posix.DumpUnixSockets, static () => MountTable.Decode(File.ReadAllBytes(HostSockets.MountInfo)), static mounts => new SystemHostFiles(mounts), UsualSharedFolders);
}
