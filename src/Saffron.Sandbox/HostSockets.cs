using System.Text.RegularExpressions;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0067, point 2 (feature 0023, AC-2): commands may make Unix sockets, so every host socket a command could still see is
/// covered. The host's path sockets are read from <c>/proc/net/unix</c> (the host's network namespace, which Saffron runs
/// in); each that a command's mounts would show is laid over with an empty, read-only file after every other mount, so
/// connecting to it fails. Abstract sockets are cut off by the command's own network namespace. Anything that cannot be
/// read or resolved safely refuses the command (<see cref="SandboxReasons.HostSocketUnsafe"/>): it never runs uncovered.
/// Nothing about a path is logged; the caller logs a count.
/// </summary>
internal static partial class HostSockets
{
    /// <summary>Where the kernel lists the Unix sockets of the reading process's network namespace.</summary>
    public const string ProcNetUnix = "/proc/net/unix";

    private const string HeaderStart = "Num ";

    /// <summary>The mount options whose last argument is a place in the sandbox where nothing of the host shows.</summary>
    private static readonly Dictionary<string, int> Hiding = new(StringComparer.Ordinal)
    {
        ["--tmpfs"] = 1,
        ["--dev"] = 1,
        ["--proc"] = 1,
        ["--ro-bind-data"] = 2,
        ["--bind-data"] = 2,
    };

    /// <summary>The mount options that show a host folder (their first argument) at a place (their second).</summary>
    private static readonly HashSet<string> Showing = new(StringComparer.Ordinal) { "--ro-bind", "--bind", "--dev-bind" };

    /// <summary>Options that change no mount, by how many arguments they take.</summary>
    private static readonly Dictionary<string, int> Other = new(StringComparer.Ordinal)
    {
        ["--unshare-all"] = 0,
        ["--die-with-parent"] = 0,
        ["--new-session"] = 0,
        ["--perms"] = 1,

        // Makes an empty folder where none is: a folder already there is left as it was, showing what it showed.
        ["--dir"] = 1,
    };

    /// <summary>Where the mounts end: what follows is the command's own setup.</summary>
    private static readonly HashSet<string> MountsEnd = new(StringComparer.Ordinal) { "--chdir", "--clearenv", "--setenv", "--seccomp", "--" };

    /// <summary>
    /// The path of each socket <paramref name="text"/> (the whole of <c>/proc/net/unix</c>) names, in order, or null when it
    /// cannot be read safely: no header, a line that is not a record (a name holding a line break puts the rest of it on a
    /// line of its own), a name that is not absolute, or one holding a control character. Abstract names (<c>@</c>) and
    /// sockets with no name are left out.
    /// </summary>
    public static IReadOnlyList<string>? PathsIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Split('\n');
        if (lines.Length == 0 || !lines[0].StartsWith(HeaderStart, StringComparison.Ordinal))
        {
            return null;
        }

        List<string> paths = [];
        foreach (string line in lines.Skip(1))
        {
            if (line.Length == 0)
            {
                continue;
            }

            Match record = Record().Match(line);
            if (!record.Success)
            {
                return null;
            }

            if (!record.Groups["path"].Success)
            {
                continue;
            }

            string path = record.Groups["path"].Value;
            if (path.StartsWith('@'))
            {
                continue;
            }

            if (!path.StartsWith('/') || path.Any(char.IsControl))
            {
                return null;
            }

            paths.Add(path);
        }

        return paths;
    }

    /// <summary>
    /// The paths in the sandbox at which each of <paramref name="hostPaths"/> is still there, as <paramref name="mounts"/> (a
    /// command's bwrap arguments) lay out its file system, each socket resolved on the host first. A path not there, or that is
    /// now a folder or a link, is not a socket and is left out. Throws <see cref="SandboxStartException"/> with
    /// <see cref="SandboxReasons.HostSocketUnsafe"/> for one that cannot be resolved (a folder on the way that cannot be read,
    /// too many links) or a mount option this reader does not know.
    /// </summary>
    public static IReadOnlyList<string> Covers(IReadOnlyList<string> mounts, IEnumerable<string> hostPaths)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(hostPaths);
        List<(string Target, string? Source)> laid = Laid(mounts);
        SortedSet<string> covers = new(StringComparer.Ordinal);
        foreach (string host in hostPaths)
        {
            if (Resolved(host) is string socket)
            {
                covers.UnionWith(SeenAt(laid, socket));
            }
        }

        return [.. covers];
    }

    /// <summary>The paths in the sandbox at which the host path <paramref name="host"/> shows, as <paramref name="mounts"/> lay it out.</summary>
    public static IReadOnlyList<string> SeenAt(IReadOnlyList<string> mounts, string host)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentException.ThrowIfNullOrEmpty(host);
        return SeenAt(Laid(mounts), host);
    }

    private static List<string> SeenAt(List<(string Target, string? Source)> laid, string host)
    {
        List<string> seen = [];
        for (int index = 0; index < laid.Count; index++)
        {
            if (laid[index].Source is not string source || !BwrapArguments.IsInside(host, source))
            {
                continue;
            }

            string below = host[source.TrimEnd('/').Length..];
            string at = laid[index].Target.TrimEnd('/') + below;

            // Shown here only when no later mount lays anything over this place.
            if (!laid.Skip(index + 1).Any(later => BwrapArguments.IsInside(at, later.Target)) && !seen.Contains(at, StringComparer.Ordinal))
            {
                seen.Add(at);
            }
        }

        return seen;
    }

    /// <summary>Each mount in order: where it is in the sandbox, and the host folder it shows there (null for one that shows nothing of the host).</summary>
    private static List<(string Target, string? Source)> Laid(IReadOnlyList<string> arguments)
    {
        List<(string, string?)> laid = [];
        for (int index = 0; index < arguments.Count;)
        {
            string option = arguments[index];
            if (MountsEnd.Contains(option))
            {
                return laid;
            }

            if (Showing.Contains(option) && index + 2 < arguments.Count)
            {
                laid.Add((arguments[index + 2], arguments[index + 1]));
                index += 3;
            }
            else if (Hiding.TryGetValue(option, out int count) && index + count < arguments.Count)
            {
                laid.Add((arguments[index + count], null));
                index += count + 1;
            }
            else if (Other.TryGetValue(option, out int skip))
            {
                index += skip + 1;
            }
            else
            {
                // An option added to the arguments but not here: the reader would be wrong about what shows. Fail closed.
                throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
            }
        }

        return laid;
    }

    /// <summary>
    /// The socket as the kernel reaches it: its folder resolved through its links, then its own entry, not followed. Null when
    /// nothing that could be a socket is there now (no entry, a folder, a link), or when the kernel refuses this user the way
    /// to it: a command runs as the same user with no capability over the host's files, so it cannot reach it either, and no
    /// mount can show it (bwrap makes each mount as that user). Throws when its folder cannot be resolved for any other reason.
    /// </summary>
    private static string? Resolved(string host)
    {
        string name = Path.GetFileName(host);
        if (name is "" or "." or ".." || Path.GetDirectoryName(host) is not string parent)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        }

        if (FolderPaths.Resolved(parent) is not string folder)
        {
            return OutOfReach(host) ? null : throw new SandboxStartException(SandboxReasons.HostSocketUnsafe);
        }

        string path = Path.Combine(folder, name);
        try
        {
            FileInfo entry = new(path);
            FileAttributes attributes = entry.Attributes;
            if ((int)attributes == -1 || attributes.HasFlag(FileAttributes.Directory) || entry.LinkTarget is not null)
            {
                return null;
            }

            return path;
        }
        catch (UnauthorizedAccessException)
        {
            // Its folder cannot be searched by this user: out of every command's reach, as above.
            return null;
        }
        catch (IOException failure)
        {
            throw new SandboxStartException(SandboxReasons.HostSocketUnsafe, failure);
        }
    }

    /// <summary>The kernel refuses this user a look at <paramref name="host"/>: a folder on the way to it cannot be searched.</summary>
    private static bool OutOfReach(string host)
    {
        try
        {
            _ = new FileInfo(host).Attributes;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// One record of <c>/proc/net/unix</c> (<c>unix_seq_show</c>): the address, refcount, protocol, flags, type, state and
    /// inode (padded on the left), then a space and the name when the socket has one; the name is the rest of the line.
    /// </summary>
    [GeneratedRegex(@"^[0-9A-Fa-f]+: [0-9A-Fa-f]{8} [0-9A-Fa-f]{8} [0-9A-Fa-f]{8} [0-9A-Fa-f]{4} [0-9A-Fa-f]{2} +[0-9]+(?: (?<path>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Record();
}
