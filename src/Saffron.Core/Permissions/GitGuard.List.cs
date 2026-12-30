using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// The guard's second reading (feature 0054, AC-6 and AC-7): a command it is unsure of only for a <c>cd</c> or a mention is read whole by
/// <see cref="ShellWords"/>, and is plain only when every part is on one of the lists here. It fails closed.
/// </summary>
public static partial class GitGuard
{
    private const string ChangeFolder = "cd";

    /// <summary>The subcommands that may stand in a list, with the options of their own table: those that only read, and a listing <c>branch</c>.</summary>
    private static readonly HashSet<string> ListedSubcommands = new(StringComparer.Ordinal) { "status", "diff", "log", "show", "ls-files", "rev-parse", "blame", "grep", "branch", AsksItsVersion };

    /// <summary>
    /// Whether every part of <paramref name="command"/> is a <c>cd</c> to one written-out folder in the working folder, a listed git command, a reading
    /// command, or a known build. A mention of git is text only in git's own and the last two's arguments, in <c>command -v</c>'s, and in a <c>cd</c>'s where no git runs, and a name that steers git only in a reading command's.
    /// <para>
    /// On Linux a <c>cd</c> cannot change which repository git uses: every run has <c>GIT_DIR</c>, <c>GIT_WORK_TREE</c> and
    /// <c>GIT_CEILING_DIRECTORIES</c> pinned (<see cref="Commands.CommandPolicy"/>). A Mac's sandbox (ADR 0090, proposal 0005) must pin them too, and
    /// this must be checked again there, before its commands run.
    /// </para>
    /// </summary>
    private static bool IsList(string command, GitSurroundings surroundings)
    {
        List<string> joins = [];
        if (ShellWords.Parts(WithoutParentheses(command), joins) is not { } parts)
        {
            return false;
        }

        bool namesGitInAFolder = false;
        bool git = false;
        bool build = false;
        foreach (IReadOnlyList<ShellWord> words in parts)
        {
            if (IsGit(words[0]))
            {
                if (!IsListedGit(words))
                {
                    return false;
                }

                git = true;
                continue;
            }

            // By its text alone, as the guard has always read a command: which program answers to a name is the sandbox's search path's.
            if (CommandAllowances.PartOf(words, static _ => true) is not { } part)
            {
                return false;
            }

            if (part.Program == ChangeFolder)
            {
                if (part.UnderTimeout || !CommandAllowances.IsReading(part.Program, part.Arguments) || NamesGitSteeringPath(part.Arguments[0].Text))
                {
                    return false;
                }

                namesGitInAFolder |= Names(part.Arguments[0].Text);
            }
            else if (part is { Program: "command", UnderTimeout: false, Arguments: [{ Text: "-v" }, _, ..] })
            {
                // Which words these are, ChangesShellState has read: it prints where a program is.
                if (part.Arguments.Any(argument => NamesGitSteeringPath(argument.Text)))
                {
                    return false;
                }
            }
            else if (!CommandAllowances.IsReading(part.Program, part.Arguments))
            {
                if (!BuildArguments.Accepts(part.Program, part.Arguments) || part.Arguments.Any(argument => NamesGitSteeringPath(argument.Text)))
                {
                    return false;
                }

                build = true;
            }
        }

        List<FolderChange> folders = FolderChanges(parts, joins);
        return !(git && (namesGitInAFolder || (build && !surroundings.PinsSettings))) && (folders.Count == 0 || surroundings.StaysInside(folders));
    }

    /// <summary>
    /// Each <c>cd</c> of a list, and whether it is sure to be tried where the commands after it run: not in a pipeline, and after nothing but other such <c>cd</c>s
    /// since the last <c>;</c>, joined by <c>&amp;&amp;</c>.
    /// </summary>
    private static List<FolderChange> FolderChanges(IReadOnlyList<IReadOnlyList<ShellWord>> parts, List<string> joins)
    {
        List<FolderChange> changes = [];
        bool taken = false;
        for (int index = 0; index < parts.Count; index++)
        {
            string before = index == 0 ? ";" : joins[index - 1];
            bool isChange = parts[index][0].Text == ChangeFolder && parts[index].Count > 1;
            taken = isChange && (before == ";" || (before == "&&" && taken)) && (index == joins.Count || joins[index] != "|");
            if (isChange)
            {
                changes.Add(new FolderChange(parts[index][1].Text, taken));
            }
        }

        return changes;
    }

    /// <summary>The list in the one <c>( … )</c> that is the whole command, which runs as it would without them; otherwise the command.</summary>
    private static string WithoutParentheses(string command) => OneSubshell().Match(command) is { Success: true } whole ? whole.Groups["inside"].Value : command;

    /// <summary>
    /// AC-7: the whole command is one <c>{ …; }</c> of listed git commands, with at most one <c>&gt;</c>, to a written-out path under <c>/tmp/</c>.
    /// </summary>
    private static bool IsGroup(string command)
    {
        Match group = OneGroup().Match(command);
        if (!group.Success || command.Count(character => character == '>') > 1)
        {
            return false;
        }

        string target = group.Groups["target"].Value;
        return !target.Split('/').Contains("..") && !Names(target)
            && ShellWords.Parts(group.Groups["inside"].Value) is { } parts && parts.All(words => IsGit(words[0]) && IsListedGit(words));
    }

    private static bool IsGit(ShellWord word) => word is { Text: "git", Quoted: false };

    /// <summary>A listed subcommand in a listed form, with nothing in it that steers git. Any other name in it is text.</summary>
    private static bool IsListedGit(IReadOnlyList<ShellWord> words)
    {
        IReadOnlyList<Word> read = [.. words.Select(word => new Word(word.Text, Expands: false, word.HasGlob, IsAssignment: false))];
        return ClassifyGit(read) == GitGuardVerdict.Plain
            && IsListedSubcommand(read)
            && !words.Skip(1).Any(word => NamesGitSteeringPath(word.Text));
    }

    /// <summary>For a git command whose form is plain.</summary>
    private static bool IsListedSubcommand(IReadOnlyList<Word> words) => ListedSubcommands.Contains(words.Skip(1).First(word => !GlobalFlags.Contains(word.Value)).Value);

    private static bool Names(string word) => CountMentions(word) > 0 || NamesGitSteeringPath(word);

    [GeneratedRegex(@"\A[ \t]*\((?<inside>[^(){}\n]+)\)[ \t\n]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex OneSubshell();

    [GeneratedRegex(@"\A[ \t]*\{[ \t]+(?<inside>[^{}\n]+);[ \t]*\}([ \t]*>[ \t]*(?<target>/tmp/([A-Za-z0-9._-]+/)*[A-Za-z0-9._-]+))?[ \t\n]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex OneGroup();
}
