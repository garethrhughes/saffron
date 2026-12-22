using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a command the user's configuration names reaches into a folder an agent can write (<see cref="AgentTrees"/>; infosec over
/// feature 0035, M-1 and M-2). A commit or push that would run such a thing, as the user and with their SSH agent, is refused.
/// The git folders are not the tree: Saffron's sandbox keeps agents out of them. A path counts as inside when it is so as written or
/// once every link on the way is followed; one that cannot be resolved counts as inside. Nothing here is logged.
/// </summary>
internal static partial class WorkTreeReach
{
    /// <summary>What a shell splits a command's words at, besides white space.</summary>
    private static readonly char[] ShellBreaks = [';', '&', '|', '(', ')', '<', '>', '{', '}', '`'];

    /// <summary>The ways a command names its working folder, which is the work tree's top for every program git runs for a commit or a push.</summary>
    private static readonly string[] WorkingFolderWords = ["${PWD}", "$PWD", "$(pwd)", "`pwd`"];

    /// <summary>
    /// A command (a configuration hook's, a credential helper, <c>core.sshCommand</c>, ...) names a path inside one of the folders: a word of it
    /// with a <c>/</c> (or <c>~/</c>, or the working folder by <c>$PWD</c> or <c>$(pwd)</c>) that resolves there from the top of the tree git runs in, or a
    /// bare word that is a file at the top, which a shell would open as an argument. A credential helper's leading <c>!</c>, quotes and
    /// <c>name=</c> before a value are looked through. A path a command builds some other way at run time is not seen (risk R-086).
    /// </summary>
    public static bool CommandReaches(string command, AgentTrees trees)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(trees);
        string top = trees.RunsIn;
        string text = command.TrimStart().TrimStart('!');
        foreach (string word in WorkingFolderWords)
        {
            text = text.Replace(word, top, StringComparison.Ordinal);
        }

        foreach (char shellBreak in ShellBreaks)
        {
            text = text.Replace(shellBreak, ' ');
        }

        foreach (string raw in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string word = raw.Replace("\"", string.Empty, StringComparison.Ordinal).Replace("'", string.Empty, StringComparison.Ordinal);
            int equals = word.LastIndexOf('=');
            if (WordReaches(word, top, trees) || (equals >= 0 && WordReaches(word[(equals + 1)..], top, trees)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// As <see cref="CommandReaches"/>, for a filter's command (issue #47), except that the plain arguments of git-lfs and git-crypt
    /// (<c>git-lfs clean -- %f</c>, <c>"git-crypt" smudge</c>) are not taken for files: they are subcommands, and a project may well have a
    /// file named <c>clean</c>. Only for a command that is that one program and such words, with nothing else a shell would read.
    /// </summary>
    public static bool FilterReaches(string command, AgentTrees trees)
    {
        ArgumentNullException.ThrowIfNull(command);
        Match known = KnownFilter().Match(command);
        return CommandReaches(known.Success ? known.Groups["program"].Value : command, trees);
    }

    [GeneratedRegex("""\A"?(?<program>(?:[A-Za-z0-9._/~-]*/)?git-(?:lfs|crypt))"?(?: +[A-Za-z0-9%=_-]+)*\z""", RegexOptions.CultureInvariant)]
    private static partial Regex KnownFilter();

    /// <summary>A path a configuration value names, <c>~/</c> taken from the user's home and a relative one from <paramref name="from"/>.</summary>
    public static string FullPath(string written, string from)
    {
        ArgumentNullException.ThrowIfNull(written);
        string expanded = written == "~" || written.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), written[1..].TrimStart('/'))
            : written;
        return Path.GetFullPath(expanded, from);
    }

    private static bool WordReaches(string word, string top, AgentTrees trees)
    {
        if (word.Length == 0)
        {
            return false;
        }

        if (word.Contains('/', StringComparison.Ordinal) || word == "~")
        {
            return trees.Contains(FullPath(word, top));
        }

        // A bare word is looked for at the top only as a file: a program a shell finds by PATH, never there.
        string atTop = Path.Combine(top, word);
        return (File.Exists(atTop) || new FileInfo(atTop).LinkTarget is not null) && trees.Contains(atTop);
    }
}
