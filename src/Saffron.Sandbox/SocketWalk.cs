using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0067, point 2, as built: before each command, every folder a command may write and shares with the host (the working
/// folder), and the rest of its work tree shown read-only (infosec F-3, F-5), is walked on the host side for socket files,
/// and each is covered, whoever holds it and whatever its name. A listener there belongs to something outside the sandbox
/// (a command's own sockets end with its pid namespace), and covering a socket no one listens on changes nothing. Links are
/// not followed. A folder on the same mount is entered whatever device <c>statx</c> gives it (a Btrfs subvolume), as is a
/// writable mount inside (<see cref="Enters"/>); a read-only one is not. More than <see cref="MostEntries"/> entries or
/// <see cref="Deepest"/> levels refuses the command (<see cref="SandboxReasons.FolderTooLarge"/>); so does a socket whose
/// path is not UTF-8 text, or a folder it cannot open that this user may search or owns (<see cref="PassesOver"/>;
/// <see cref="SandboxReasons.HostSocketUnsafe"/>). The same walk finds the git folders there (<see cref="GitFolderSearch"/>), and the files
/// some commands are shown empty (<see cref="SecretFileSearch"/>).
/// </summary>
internal static class SocketWalk
{
    /// <summary>
    /// Accepted by the owner (Gareth Hughes, 2026-12-15; feature 0023): a checkout holding fifteen worktrees, about 136,000 entries, walks in
    /// about 0.35 s with a warm cache, and is walked, not refused; nothing is skipped, as a command can rename a socket into
    /// any folder it can write, <c>.git</c> among them.
    /// </summary>
    public const int MostEntries = 1_000_000;

    /// <summary>Accepted by the owner with <see cref="MostEntries"/>: deeper than any real project nests.</summary>
    public const int Deepest = 256;

    private const byte UnknownType = 0;
    private const byte FolderType = 4;
    private const byte SocketType = 12;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The host path of each socket file in <paramref name="roots"/> (absolute, resolved folders).</summary>
    public static IReadOnlyList<string> Find(IReadOnlyList<string> roots, int mostEntries = MostEntries, int deepest = Deepest) =>
        Walk(roots, mostEntries, deepest).Sockets;

    /// <summary>
    /// Review B-1: a folder the walk cannot open is passed over only when this user can neither search it nor owns it. One
    /// it may search but not read could hold a socket a command reaches by its name; one it owns, a command in a writable
    /// folder may <c>chmod</c> back and connect. Only a folder's owner (with no capability, as every command is) may change
    /// its mode, so another user's (a container's volume, uid 999, mode 0700) stays out of reach.
    /// </summary>
    public static bool PassesOver(bool canSearch, uint owner, uint user) => !canSearch && owner != user;

    /// <summary>
    /// Whether a folder on mount <paramref name="to"/>, inside one on mount <paramref name="from"/>, is walked: always on the
    /// same mount; on another, when <paramref name="mounts"/> lists it writable, or does not list it or the kernel gave no id
    /// (walked rather than missed). A read-only mount inside is not walked: a command cannot put a socket there.
    /// </summary>
    public static bool Enters(ulong from, ulong to, MountTable? mounts) =>
        from == 0 || to == 0 || from == to || (mounts?.Writable(to) ?? true);

    /// <summary>As <see cref="Find"/>, with how many entries the walk read; <paramref name="git"/> and <paramref name="secrets"/> are shown each folder as it is listed.</summary>
    public static (IReadOnlyList<string> Sockets, int Entries) Walk(IReadOnlyList<string> roots, int mostEntries = MostEntries, int deepest = Deepest, MountTable? mounts = null, GitFolderSearch? git = null, SecretFileSearch? secrets = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        List<string> found = [];
        int seen = 0;
        foreach (string root in roots)
        {
            int descriptor;
            try
            {
                descriptor = Posix.OpenFolder(Posix.FromRoot, Encoding.UTF8.GetBytes(root));
            }
            catch (UnauthorizedAccessException failure)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }

            if (descriptor < 0)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }

            try
            {
                Limits limits = new(mostEntries, deepest, mounts, git, secrets, cancellationToken);
                Walk(descriptor, Encoding.UTF8.GetBytes(root.TrimEnd('/')), Posix.Fstat(descriptor).MountId, 0, ref seen, limits, found);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Infosec D-1: anything inside that cannot be looked at (a folder this user may read but not search) refuses.
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }
            finally
            {
                Posix.Close(descriptor);
            }
        }

        return (found, seen);
    }

    private sealed record Limits(int MostEntries, int Deepest, MountTable? Mounts, GitFolderSearch? Git, SecretFileSearch? Secrets, CancellationToken Stop);

    private static void Walk(int folder, byte[] path, ulong mount, int depth, ref int seen, Limits limits, List<string> found)
    {
        limits.Stop.ThrowIfCancellationRequested();
        List<(byte[] Name, byte Type)> entries = Posix.Entries(folder);
        limits.Git?.Look(folder, path, entries);
        limits.Secrets?.Look(folder, path, entries);
        foreach ((byte[] name, byte listed) in entries)
        {
            if (++seen > limits.MostEntries)
            {
                throw new SandboxStartException(SandboxReasons.FolderTooLarge);
            }

            byte type = listed;
            if (type == UnknownType)
            {
                // A file system that does not say: ask. An entry gone since is not there to reach.
                if (Posix.LstatAt(folder, name) is not EntryStat stat)
                {
                    continue;
                }

                type = stat.IsSocket ? SocketType : stat.IsDirectory ? FolderType : (byte)8;
            }

            byte[] below = [.. path, (byte)'/', .. name];
            if (type == SocketType)
            {
                found.Add(Text(below));
            }
            else if (type == FolderType)
            {
                Enter(folder, name, below, mount, depth + 1, ref seen, limits, found);
            }
        }
    }

    private static void Enter(int parent, byte[] name, byte[] path, ulong mount, int depth, ref int seen, Limits limits, List<string> found)
    {
        if (depth > limits.Deepest)
        {
            throw new SandboxStartException(SandboxReasons.FolderTooLarge);
        }

        int child;
        try
        {
            child = Posix.OpenFolder(parent, name);
        }
        catch (UnauthorizedAccessException failure)
        {
            // Gone since it was listed: nothing to enter. Otherwise see PassesOver.
            if (Posix.LstatAt(parent, name) is EntryStat locked && !PassesOver(Posix.CanSearch(parent, name), locked.Uid, Posix.EffectiveUser))
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }

            return;
        }

        if (child < 0)
        {
            // No longer a folder (replaced by a link or removed since it was listed): nothing to enter.
            return;
        }

        try
        {
            ulong inside = Posix.Fstat(child).MountId;
            // A read-only mount can hold no socket a command made, but it can hold a secret.
            if (Enters(mount, inside, limits.Secrets is null ? limits.Mounts : null))
            {
                Walk(child, path, inside, depth, ref seen, limits, found);
            }
        }
        finally
        {
            Posix.Close(child);
        }
    }

    private static string Text(byte[] path)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(path);
        }
        catch (DecoderFallbackException failure)
        {
            throw Unusable(path, failure);
        }

        return text.Any(char.IsControl) ? throw Unusable(path, null) : text;
    }

    /// <summary>The socket file is named on the user's row (issue #31), as near as its bytes can be drawn.</summary>
    private static SandboxStartException Unusable(byte[] path, Exception? failure)
    {
        HostSocketAtFault fault = new(Encoding.UTF8.GetString(path)) { NameUnusable = true };
        return failure is null
            ? new SandboxStartException(SandboxReasons.HostSocketUnsafe) { Socket = fault }
            : new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure) { Socket = fault };
    }
}
