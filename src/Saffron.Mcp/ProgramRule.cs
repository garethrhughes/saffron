using System.Text;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp;

/// <summary>
/// What Saffron does not start for the user outside the sandbox: a program an agent can change (infosec over stream A, F-2). The one place
/// this is decided, at each start, against the very path that is started.
///
/// It looks at the program, each path among the arguments, each program an argument names on <c>PATH</c>, and what a script's first line
/// says it is run by. It cannot know what a program goes on to load by itself, as <c>python -m x</c> does (R-092).
/// </summary>
internal static class ProgramRule
{
    /// <summary>As many scripts run by scripts as the kernel follows.</summary>
    private const int MostScripts = 5;

    private const int FirstLineBytes = 256;
    private const int LongestName = 255;
    private const int LongestPath = 4096;

    private static readonly char[] Between = ['=', ',', ':', ';', '"', '\'', ' ', '\t', '\r', '\n'];

    /// <param name="folder">The folder the server is started in, for a relative path.</param>
    /// <param name="path">The server's <c>PATH</c>.</param>
    /// <param name="open">Opens a regular file (<see cref="IFileIdentityReader.OpenRegularFile"/>); null refuses everything, as nothing can be read to tell.</param>
    public static bool AgentsCanChange(string program, IReadOnlyList<string> arguments, string folder, string? path, AgentFolders agents, Func<string, string, FileOpening>? open)
    {
        if (open is null)
        {
            return true;
        }

        Queue<(string Path, int Depth)> pending = new([(program, 0), .. arguments.SelectMany(argument => PathsIn(argument, folder, path)).Select(one => (one, 0))]);
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (pending.TryDequeue(out (string Path, int Depth) next))
        {
            if (!seen.Add(next.Path))
            {
                continue;
            }

            if (agents.Reach(next.Path))
            {
                return true;
            }

            if (next.Depth < MostScripts && FirstLine(next.Path, open) is string first)
            {
                foreach (string named in PathsIn(first, folder, path))
                {
                    pending.Enqueue((named, next.Depth + 1));
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <paramref name="path"/>, a <c>PATH</c>, without each folder that is where agents write, or is reached through a link there. A relative or empty
    /// entry goes too: it means whatever folder the server is in then.
    /// </summary>
    public static string WithoutAgentFolders(string path, AgentFolders agents) =>
        string.Join(Path.PathSeparator, path.Split(Path.PathSeparator).Where(folder => Path.IsPathFullyQualified(folder) && !agents.Reach(folder)));

    /// <summary>Every path <paramref name="text"/> can be read as: itself, what follows a first <c>=</c> or begins at a first slash, and each piece of it.</summary>
    private static IEnumerable<string> PathsIn(string text, string folder, string? path)
    {
        IEnumerable<string> pieces = text.Split(Between, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(text)
            .Append(text[(text.IndexOf('=', StringComparison.Ordinal) + 1)..]);
        foreach (string piece in pieces.Distinct(StringComparer.Ordinal))
        {
            string named = piece;
            if (piece.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(piece, UriKind.Absolute, out Uri? address) && address.IsFile)
            {
                named = address.LocalPath;
            }

            if (named.Length == 0 || named.Length > LongestPath || named.Contains('\0', StringComparison.Ordinal) || named.Split('/').Any(part => Encoding.UTF8.GetByteCount(part) > LongestName))
            {
                // No file has such a name, so it leads nowhere.
                continue;
            }

            int slash = named.IndexOf('/', StringComparison.Ordinal);
            if (slash < 0)
            {
                if (CommandPath.Find(named, path) is string found)
                {
                    yield return found;
                }

                continue;
            }

            yield return Path.Combine(folder, named);
            if (slash > 0)
            {
                yield return named[slash..];
            }
        }
    }

    /// <summary>What a script says it is run by, after the <c>#!</c>; null when it is not a script, or not a file this user can read.</summary>
    private static string? FirstLine(string path, Func<string, string, FileOpening> open)
    {
        if (FolderPaths.Resolved(path) is not string real || Path.GetDirectoryName(real) is not string holder)
        {
            return null;
        }

        FileOpening opening = open(holder, Path.GetFileName(real));
        if (opening.Handle is null)
        {
            return null;
        }

        using (opening.Handle)
        {
            byte[] bytes = new byte[FirstLineBytes];
            try
            {
                int read = RandomAccess.Read(opening.Handle, bytes, fileOffset: 0);
                string text = Encoding.UTF8.GetString(bytes, 0, read);
                return text.StartsWith("#!", StringComparison.Ordinal) ? text[2..].Split('\n')[0].Trim() : null;
            }
            catch (IOException)
            {
                return null;
            }
        }
    }
}
