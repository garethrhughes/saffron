using System.Text;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp;

/// <param name="Refusal">Why the program is not started, one of <see cref="ConnectionCodes"/>; null when it may be.</param>
/// <param name="Granted">The entries of the allowed folders that were needed.</param>
internal sealed record ProgramVerdict(string? Refusal, IReadOnlyList<string> Granted)
{
    /// <summary>With <see cref="ConnectionCodes.FolderNotAllowed"/>: each folder the user would have to allow, by its real path.</summary>
    public IReadOnlyList<string> NotAllowed { get; init; } = [];
}

/// <summary>
/// What Saffron does not start for the user outside the sandbox: a program an agent can change (infosec over stream A, F-2), and, until
/// the user allows it, one that is given a folder agents can change (ADR 0083, amendment 1). The one place this is decided, at each
/// start, against the very path that is started.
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

    /// <summary>As many separators as are looked past for the end of a path that is there. A path with more in it is not seen whole: it is refused, unless a shorter part of it is a folder the user allowed, which it is then read as.</summary>
    private const int MostCuts = 32;

    private static readonly string[] HomeSigns = ["~", "$HOME", "${HOME}"];

    private static readonly char[] Between = ['=', ',', ':', ';', '"', '\'', ' ', '\t', '\r', '\n'];

    /// <param name="allowed">The folders the user lets this server be given, and no other: not one that holds or is in one of them.</param>
    /// <param name="values">What the server is given in its environment besides Saffron's own.</param>
    /// <param name="home">What a value's <c>~</c> or <c>$HOME</c> is.</param>
    /// <param name="folder">The folder the server is started in, for a relative path.</param>
    /// <param name="path">The server's <c>PATH</c>.</param>
    /// <param name="open">Opens a regular file (<see cref="IFileIdentityReader.OpenRegularFile"/>); null refuses everything, as nothing can be read to tell.</param>
    public static ProgramVerdict Check(
        string program, IReadOnlyList<string> arguments, IReadOnlyList<string> allowed, IReadOnlyList<string> values, string? home, string folder, string? path, AgentFolders agents, Func<string, string, FileOpening>? open)
    {
        ProgramVerdict refused = new(ConnectionCodes.AgentsCanChange, []);
        if (open is null)
        {
            return refused;
        }

        List<string> elsewhere = [program];
        List<string> granted = [];
        List<string> notAllowed = [];
        string? refusal = null;
        (string Without, IReadOnlyList<string> There)[] read = [.. arguments.Select(argument => TakenApart(argument, folder))];
        bool[] code = Launchers.CodeArguments(program, arguments, [.. read.Select(one => one.Without)]);
        ILookup<string?, string> entries = allowed.ToLookup(agents.FolderWithin, StringComparer.Ordinal);
        for (int index = 0; index < arguments.Count; index++)
        {
            foreach (string named in read[index].There.Concat(PathsIn(read[index].Without, folder, path, agents)))
            {
                if (!agents.Reach(named))
                {
                    elsewhere.Add(named);
                }
                else if (agents.FolderWithin(named) is not string real)
                {
                    return refused;
                }
                else if (code[index])
                {
                    refusal = ConnectionCodes.FolderMayBeCode;
                }
                else if (entries[real].FirstOrDefault() is string entry)
                {
                    granted.Add(entry);
                }
                else
                {
                    notAllowed.Add(real);
                }
            }
        }

        if (AnyInTheirs(elsewhere, folder, path, agents, open))
        {
            return refused;
        }

        refusal ??= values.Any(value => LeadsToTheirs(AtHome(value, home), folder, path, agents, open)) ? ConnectionCodes.ValueMayBeCode : null;
        return refusal is null && notAllowed.Count > 0
            ? new ProgramVerdict(ConnectionCodes.FolderNotAllowed, []) { NotAllowed = [.. notAllowed.Distinct(StringComparer.Ordinal)] }
            : new ProgramVerdict(refusal, [.. granted.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>Whether anything <paramref name="value"/> can be read as is in a folder of theirs, or run by what is: what a program does with a value can't be told.</summary>
    private static bool LeadsToTheirs(string value, string folder, string? path, AgentFolders agents, Func<string, string, FileOpening> open)
    {
        (string without, IReadOnlyList<string> there) = TakenApart(value, folder);
        return AnyInTheirs([.. there, .. PathsIn(without, folder, path, agents)], folder, path, agents, open);
    }

    /// <summary><paramref name="value"/> with the home folder where a shell, or the program itself, would put it.</summary>
    private static string AtHome(string value, string? home)
    {
        string? sign = HomeSigns.FirstOrDefault(sign => value.StartsWith(sign, StringComparison.Ordinal) && (value.Length == sign.Length || value[sign.Length] == '/'));
        return sign is null || home is null ? value : home + value[sign.Length..];
    }

    /// <summary>Whether one of <paramref name="programs"/>, or what a script among them is run by, is in a folder of theirs.</summary>
    private static bool AnyInTheirs(IReadOnlyList<string> programs, string folder, string? path, AgentFolders agents, Func<string, string, FileOpening> open)
    {
        Queue<(string Path, int Depth)> pending = new(programs.Select(one => (one, 0)));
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
                foreach (string named in PathsIn(first, folder, path, agents))
                {
                    pending.Enqueue((named, next.Depth + 1));
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <paramref name="argument"/> without the paths in it that are there, each taken whole with the spaces and commas in it, and those paths.
    /// A <c>/</c> stands where a folder was, so that what is beside it stays apart.
    /// </summary>
    private static (string Without, IReadOnlyList<string> There) TakenApart(string argument, string folder)
    {
        StringBuilder rest = new();
        List<string> there = [];
        int start = 0;
        while (start < argument.Length)
        {
            int next = argument.IndexOfAny(Between, start);
            int slash = argument.IndexOf('/', start, (next < 0 ? argument.Length : next) - start);
            int end = LongestThere(argument, start, folder);
            if (end < 0 && slash > start)
            {
                // After an option of one letter, as in -d/path.
                rest.Append(argument, start, slash - start);
                start = slash;
                end = LongestThere(argument, start, folder);
            }

            if (end >= 0)
            {
                string path = Path.Combine(folder, argument[start..end]);
                there.Add(path);
                rest.Append(Directory.Exists(path) ? "/" : argument[start..end]);
                next = end < argument.Length ? end : -1;
                start = end;
            }

            int after = next < 0 ? argument.Length : next + 1;
            rest.Append(argument, start, after - start);
            start = after;
        }

        return (rest.ToString(), there);
    }

    /// <summary>Where the longest path that is there and begins at <paramref name="start"/> ends; -1 when none does.</summary>
    private static int LongestThere(string text, int start, string folder)
    {
        int longest = -1;
        int end = start;
        for (int cuts = 0; cuts < MostCuts && end < text.Length; cuts++)
        {
            end = text.IndexOfAny(Between, end + 1);
            end = end < 0 ? text.Length : end;
            if (Path.Exists(Path.Combine(folder, text[start..end])))
            {
                longest = end;
            }
        }

        return longest;
    }

    /// <summary>
    /// <paramref name="path"/>, a <c>PATH</c>, without each folder that is where agents write, or is reached through a link there. A relative or empty
    /// entry goes too: it means whatever folder the server is in then.
    /// </summary>
    public static string WithoutAgentFolders(string path, AgentFolders agents) =>
        string.Join(Path.PathSeparator, path.Split(Path.PathSeparator).Where(folder => Path.IsPathFullyQualified(folder) && !agents.Reach(folder)));

    /// <summary>Every path <paramref name="text"/> can be read as: itself, what follows a first <c>=</c> or begins at a first slash, and each piece of it.</summary>
    private static IEnumerable<string> PathsIn(string text, string folder, string? path, AgentFolders agents)
    {
        foreach ((string named, int pathEnd) in agents.NamedIn(text))
        {
            // A path with a space in it is whole only from here.
            int end = named.IndexOfAny(Between, pathEnd);
            yield return end < 0 ? named : named[..end];
        }

        foreach (string named in PathsOfAddress(text))
        {
            yield return named;
        }

        IEnumerable<string> pieces = text.Split(Between, StringSplitOptions.RemoveEmptyEntries).Prepend(text).Append(AfterEquals(text));
        foreach (string piece in pieces.Distinct(StringComparer.Ordinal))
        {
            if (AsPath(piece) is not string named)
            {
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

    /// <summary>What a <c>file:</c> address in <paramref name="text"/> leads to, a repository's <c>git+file:</c> included: decoded, without a <c>#</c> or <c>?</c> part, and with and without a revision.</summary>
    private static IEnumerable<string> PathsOfAddress(string text)
    {
        const string Scheme = "file://";
        int at = text.IndexOf(Scheme, StringComparison.OrdinalIgnoreCase);
        string bare = at < 0 ? string.Empty : FromSlash(text[(at + Scheme.Length)..]).Split('#', '?')[0];
        return new[] { bare, bare.LastIndexOf('@') is > 0 and int revision ? bare[..revision] : bare }
            .Select(Uri.UnescapeDataString).Distinct(StringComparer.Ordinal).Where(one => AsPath(one) is not null);
    }

    private static string AfterEquals(string text) => text[(text.IndexOf('=', StringComparison.Ordinal) + 1)..];

    /// <summary>What is from the first slash on, as after an option of one letter; nothing when there is none.</summary>
    private static string FromSlash(string text) => text.IndexOf('/', StringComparison.Ordinal) is >= 0 and int slash ? text[slash..] : string.Empty;

    /// <summary><paramref name="text"/> as a path, a <c>file:</c> address included; null when no file can have such a name, so it leads nowhere.</summary>
    private static string? AsPath(string text)
    {
        string named = text.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(text, UriKind.Absolute, out Uri? address) && address.IsFile ? address.LocalPath : text;
        return named.Length is 0 or > LongestPath || named.Contains('\0', StringComparison.Ordinal) || named.Split('/').Any(part => Encoding.UTF8.GetByteCount(part) > LongestName)
            ? null
            : named;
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
