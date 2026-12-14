using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0067, point 2, as built: before each command, every folder a command may write and shares with the host (the working
/// folder) is walked on the host side for socket files, and each is covered, whoever holds it and whatever its name. A
/// listener there belongs to something outside the sandbox (a command's own sockets end with its pid namespace), and
/// covering a socket no one listens on changes nothing. Links are not followed and no other mount is entered. More than
/// <see cref="MostEntries"/> entries or <see cref="Deepest"/> levels, a socket whose path is not UTF-8 text, or a folder
/// this user may search but not read refuses the command (<see cref="SandboxReasons.HostSocketUnsafe"/>).
/// </summary>
internal static class SocketWalk
{
    /// <summary>
    /// Decided on record (2026-12-15): a checkout holding fifteen worktrees, about 136,000 entries, walks in about 0.35 s
    /// with a warm cache, and is walked, not refused; nothing is skipped, as a command can rename a socket into any folder
    /// it can write, <c>.git</c> among them.
    /// </summary>
    public const int MostEntries = 1_000_000;
    public const int Deepest = 64;

    private const byte UnknownType = 0;
    private const byte FolderType = 4;
    private const byte SocketType = 12;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The host path of each socket file in <paramref name="roots"/> (absolute, resolved folders).</summary>
    public static IReadOnlyList<string> Find(IReadOnlyList<string> roots, int mostEntries = MostEntries, int deepest = Deepest) =>
        Walk(roots, mostEntries, deepest).Sockets;

    /// <summary>As <see cref="Find"/>, with how many entries the walk read.</summary>
    public static (IReadOnlyList<string> Sockets, int Entries) Walk(IReadOnlyList<string> roots, int mostEntries = MostEntries, int deepest = Deepest)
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
                HostDevice device = Posix.Fstat(descriptor).Device;
                Walk(descriptor, Encoding.UTF8.GetBytes(root.TrimEnd('/')), device, 0, ref seen, mostEntries, deepest, found);
            }
            catch (IOException failure)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
            }
            finally
            {
                Posix.Close(descriptor);
            }
        }

        return (found, seen);
    }

    private static void Walk(int folder, byte[] path, HostDevice device, int depth, ref int seen, int mostEntries, int deepest, List<string> found)
    {
        foreach ((byte[] name, byte listed) in Posix.Entries(folder))
        {
            if (++seen > mostEntries)
            {
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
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
                Enter(folder, name, below, device, depth + 1, ref seen, mostEntries, deepest, found);
            }
        }
    }

    private static void Enter(int parent, byte[] name, byte[] path, HostDevice device, int depth, ref int seen, int mostEntries, int deepest, List<string> found)
    {
        if (depth > deepest)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        }

        int child;
        try
        {
            child = Posix.OpenFolder(parent, name);
        }
        catch (UnauthorizedAccessException failure)
        {
            // A folder this user cannot search is out of every command's reach too; one it can search but not read could
            // hold a socket a command reaches by its name, and Saffron cannot see it.
            if (Posix.CanSearch(parent, name))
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
            // Another mount (another file system) inside the shared folder is not entered.
            if (Posix.Fstat(child).Device == device)
            {
                Walk(child, path, device, depth, ref seen, mostEntries, deepest, found);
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
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }

        return text.Any(char.IsControl) ? throw new SandboxStartException(SandboxReasons.HostSocketUnsafe) : text;
    }
}
