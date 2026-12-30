namespace Saffron.Core.Permissions;

/// <summary>Why the guard refuses a command as unsure (feature 0055, AC-9). It only words a refusal: nothing here lets a command through.</summary>
public static partial class GitGuard
{
    /// <summary>The programs an agent writes a file's text with.</summary>
    private static readonly HashSet<string> TextWriters = new(StringComparer.Ordinal) { "cat", "tee", "echo", "printf" };

    /// <summary>What the shell reads as a program's name in a group or a test.</summary>
    private static readonly HashSet<string> GroupWords = new(StringComparer.Ordinal) { "{", "}", "[", "[[" };

    /// <summary>The first cause of <see cref="GitCause"/>'s order that holds for a command with a mention of git.</summary>
    private static GitCause CauseOf(string command, Parsed parsed, GitSurroundings surroundings, bool namedOtherwise)
    {
        string withoutBodies = parsed.Bodies.Where(body => body.Length > 0).Aggregate(command, (text, body) => text.Replace(body, string.Empty, StringComparison.Ordinal));
        IReadOnlyList<Word>[] gits = [.. parsed.Commands.Select(AfterReservedWords).Where(IsRunGit)];
        return 0 switch
        {
            _ when NamesGitSteeringPath(withoutBodies) => GitCause.SteeringFile,
            _ when WritesAboutGit(parsed) => GitCause.WrittenText,
            _ when SetsGitVariable(command, parsed) || NamesGitVariable(parsed)
                || parsed.Commands.Any(simple => AfterReservedWords(simple) is [var first, ..] && Shell.IsAssignment(first.Value) && first.Value != "IFS=") => GitCause.Variable,
            _ when ChangesShellState(parsed) || DefinesFunction().IsMatch(command) => GitCause.ShellState,
            _ when gits.Any(PointsElsewhere) => GitCause.Elsewhere,
            _ when gits.Any(words => ClassifyGit(words) != GitGuardVerdict.Plain) => GitCause.Form,
            _ when parsed.HasSubshell || parsed.Commands.Any(simple => AfterReservedWords(simple) is [var first, ..] && GroupWords.Contains(first.Value) && (first.Value != "[" || first == simple[0])) => GitCause.Group,
            _ when parsed.Malformed || HasUnreadableCommandWord(parsed, depth: 0) || HasUnreadableAfterReservedWords(parsed) => GitCause.Unreadable,
            _ when parsed.Evaluates || parsed.Commands.Any(simple => FlowWords.Contains(simple[0].Value)) => GitCause.Flow,
            _ when !ChangesToWrittenFolders(command, parsed, surroundings) => GitCause.Folder,
            _ when ChangesFolder(parsed) && gits.Any(words => !IsListedSubcommand(words)) => GitCause.Subcommand,
            _ when namedOtherwise && parsed.Commands.All(simple => AfterReservedWords(simple) is [{ Value: ChangeFolder }, ..] or [] || IsRunGit(AfterReservedWords(simple))) => GitCause.Named,
            _ when gits.Length == 0 => GitCause.Named,
            _ => GitCause.Beside,
        };
    }

    /// <summary>A command that prints text, with git in that text or in a here-document, and a file to write.</summary>
    private static bool WritesAboutGit(Parsed parsed)
    {
        IReadOnlyList<Word>[] writers = [.. parsed.Commands.Where(simple => TextWriters.Contains(simple[0].Value))];
        return (parsed.WritesFile || writers.Any(simple => simple[0].Value == "tee"))
            && ((writers.Length > 0 && parsed.Bodies.Any(Names))
                || writers.Any(simple => simple[0].Value is "echo" or "printf" && simple.Skip(1).Any(word => Names(word.Value))));
    }

    /// <summary>One of git's own options, before its subcommand, that points it at another folder, repository or setting.</summary>
    private static bool PointsElsewhere(IReadOnlyList<Word> words) => words.Skip(1).TakeWhile(word => word.Value.StartsWith('-'))
        .Any(word => word.Value == "--bare" || RedirectingValueOptions.Any(option => word.Value == option || word.Value.StartsWith(option + "=", StringComparison.Ordinal)));

    private static bool IsRunGit(IReadOnlyList<Word> words) => words is [{ IsLiteral: true, Value: "git" }, ..];

    /// <summary>Whether every <c>cd</c> is to one written-out folder that stays in the working folder.</summary>
    private static bool ChangesToWrittenFolders(string command, Parsed parsed, GitSurroundings surroundings)
    {
        IReadOnlyList<Word>[] changes = [.. parsed.Commands.Select(AfterReservedWords).Where(words => words is [{ Value: ChangeFolder }, ..])];
        if (!changes.All(simple => simple is [_, { IsLiteral: true, Value: [not ('-' or '~'), ..] }]))
        {
            return false;
        }

        List<string> joins = [];
        IReadOnlyList<FolderChange> folders = ShellWords.Parts(command, joins) is { } parts ? FolderChanges(parts, joins) : [.. changes.Select(simple => new FolderChange(simple[1].Value, Taken: true))];
        return changes.Length == 0 || surroundings.StaysInside(folders);
    }
}
