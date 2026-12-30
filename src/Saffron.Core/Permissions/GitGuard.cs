using System.Text;

namespace Saffron.Core.Permissions;

/// <summary>What the guard found in a command (feature 0004, section 6.2).</summary>
public enum GitGuardVerdict
{
    /// <summary>The command names no git: the guard says nothing and the thread's rules and the user decide.</summary>
    None,

    /// <summary>Every mention of git is a plain, built-in, read-only git command: it goes on to the thread's rules and the user.</summary>
    Plain,

    /// <summary>A plain git command that commits or publishes, or a forge CLI (<c>fixed:git_publish</c>, no Allow).</summary>
    Publish,

    /// <summary>Git is named, or a command word cannot be read, in a way Saffron cannot prove harmless (<c>fixed:git_unsure</c>).</summary>
    Unsure,
}

/// <summary>
/// Refuses commit, push and pull requests, and refuses when unsure (feature 0004, section 6.2; AC-5; D-23 to D-25; review B).
/// Pure, and **not the lock**: the sandbox is. ADR 0081 says which git folders it makes read-only (section 5.3), and the package
/// registries aside a run has no network, unless the user approved the run with it (ADR 0068): that run may reach a forge, with
/// any credential it can read (R-003). What the guard
/// guarantees is narrower: a command it calls Plain runs git only as the literal word <c>git</c> (no path) in command words of its own, never in a
/// substitution; holds no assignment of any variable, no builtin that changes the shell's state (<c>export</c>,
/// <c>unset</c>, <c>source</c>, <c>alias</c>, <c>hash</c>, <c>exec</c> and the rest of <see cref="StateBuiltins"/>) and no
/// function definition, so nothing in it changes which program <c>git</c> is or which configuration it reads from the
/// environment; and each git command is a built-in from a short list, in a form whose every option is on that
/// subcommand's known-safe list (none of which, on its own, rewrites a ref or config or names a program to run). It does
/// not prove the command harmless: the environment the CLI started with, earlier commands in the same session (a
/// <c>cd</c>, R-030), and the repository's own configuration (a <c>textconv</c> driver, a pager) still apply, and the
/// sandbox contains them.
/// <list type="number">
/// <item>Mentions: with every quote and backslash (and line continuation) removed, a run of name characters whose last
/// <c>/</c>-part is <c>git</c>, starts with <c>git-</c>, or is a forge CLI (<c>gh</c>, <c>hub</c>, <c>glab</c>), in any case.</item>
/// <item>Each mention must be the command word of a simple command, with no assignment before it, written as
/// a literal word, or a written-out argument of such a command; the command as a whole must be straight (<see cref="IsStraight"/>) or read whole
/// (<see cref="PlainCommand.IsReadBesideGit"/>), or a list (<see cref="IsList"/>); git's global options from a fixed set; a subcommand from a fixed positive list, with only its safe
/// options, every word before <c>--</c> read (<see cref="GitOptions"/>), and literal arguments (an expansion only after <c>--</c>). Anything else is unsure.</item>
/// <item>With a mention, any assignment, <c>export</c>, <c>declare</c>, <c>typeset</c>, <c>readonly</c> or <c>local</c> of
/// a name starting <c>GIT_</c> or <c>GH_</c> (any case), anywhere in the command, is unsure (review B1).</item>
/// <item>Publishing subcommands and forge CLIs are refused as publish.</item>
/// <item>Also unsure, with or without a mention: a command word (at any depth) that holds an expansion, a glob or a
/// brace, and <c>eval</c>; save, with no mention, in a command with a <c>[</c> test or a <c>{ …; }</c> group that is made only of
/// the few forms and commands <see cref="PlainCommand"/> lists (issue #35).</item>
/// </list>
/// </summary>
public static partial class GitGuard
{
    private const int DeepestNesting = 8;

    /// <summary>
    /// Built-in subcommands that go on to the user (rule 5), a positive list, each with the options its table holds
    /// (<see cref="GitOptions"/>; review B2; feature 0055, AC-6a). Left out because a form of them rewrites refs or config or runs a program:
    /// <c>config</c>, <c>reset</c>, <c>symbolic-ref</c>, <c>help</c>, <c>init</c>, <c>sparse-checkout</c>,
    /// <c>verify-commit</c>, <c>verify-tag</c>, and <c>fetch</c>, <c>ls-remote</c>, <c>archive</c> (<c>--upload-pack</c>,
    /// <c>--exec</c>). <c>branch</c>, <c>reflog</c> and <c>remote</c> are asked only in their listing forms (<see cref="SafeForm"/>).
    /// </summary>
    public static IReadOnlySet<string> AskedSubcommands { get; } =
        new HashSet<string>([.. GitOptions.Subcommands, "branch", "reflog", "remote"], StringComparer.Ordinal);

    /// <summary>
    /// Subcommands that make commits or publish them (step 3): section 6.2's list, plus the plumbing and bridges that
    /// push or commit by another name (<c>send-pack</c>, <c>http-push</c>, <c>fast-import</c>, <c>replay</c>,
    /// <c>imap-send</c>, the importers and <c>svn</c>/<c>p4</c>; departure X2c-B2).
    /// </summary>
    public static IReadOnlySet<string> PublishSubcommands { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "commit", "commit-tree", "merge", "pull", "push", "rebase", "cherry-pick", "revert", "am", "stash",
        "send-email", "request-pull", "subtree", "filter-branch", "filter-repo", "replace", "notes", "update-ref", "tag",
        "send-pack", "http-push", "fast-import", "replay", "imap-send", "quiltimport", "archimport", "cvsimport",
        "cvsexportcommit", "svn", "p4",
    };

    /// <summary>Forge command-line tools: every use is refused as publish (step 3; <c>hub</c> and <c>glab</c>: departure X2c-B1).</summary>
    private static readonly HashSet<string> Forges = new(StringComparer.Ordinal) { "gh", "hub", "glab" };

    /// <summary>
    /// Global options that take no value and change nothing about which repository or program git uses (rule 4; review
    /// round 3): output and pathspec reading only. <c>--bare</c> is not here: it makes git read another layout.
    /// </summary>
    private static readonly HashSet<string> GlobalFlags = new(StringComparer.Ordinal)
    {
        "--no-pager", "-P", "--no-replace-objects", "--literal-pathspecs", "--glob-pathspecs", "--noglob-pathspecs",
        "--icase-pathspecs", "--no-optional-locks",
    };

    /// <summary>Alone, it prints git's version, as the subcommand <c>version</c> does.</summary>
    private const string AsksItsVersion = "--version";

    /// <summary>
    /// Global options that point git at another repository, folder or program (review round 3): their value is skipped so
    /// a publishing subcommand is still seen, but the command is unsure. Any other option is unsure too.
    /// </summary>
    private static readonly string[] RedirectingValueOptions = ["-C", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--exec-path", "--config-env", "-c"];

    /// <summary>Whether a run of <paramref name="command"/>, once allowed, is of one the guard calls plain: git's user settings are then pinned (feature 0055, AC-8).</summary>
    internal static bool IsPlain(string command) => Check(command) == GitGuardVerdict.Plain;

    /// <summary>The widest reading of a command (<see cref="GitSurroundings.Widest"/>); what decides whether one may run is <see cref="Read"/>.</summary>
    internal static GitGuardVerdict Check(string command) => Read(command, GitSurroundings.Widest).Verdict;

    /// <summary>
    /// Reads <paramref name="command"/> as a whole. One that is unsure only for a <c>cd</c> or a mention is read again as a list
    /// (<see cref="IsList"/>; feature 0055, AC-6); where git's settings can't be pinned, only such a list without a build may stand beside git (AC-8).
    /// </summary>
    public static GitFinding Read(string command, GitSurroundings surroundings)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(surroundings);

        int mentions = CountMentions(command);
        Parsed parsed = Shell.Parse(command);

        // Never freed by the second reading, but for the one group of AC-7.
        bool unsure = parsed.Malformed && mentions > 0;
        unsure |= mentions > 0 && (SetsGitVariable(command, parsed) || ChangesShellState(parsed) || HasUnreadableAfterReservedWords(parsed) || DefinesFunction().IsMatch(command));
        unsure |= HasUnreadableCommandWord(parsed, depth: 0) && (mentions > 0 || !PlainCommand.HasTestOrGroupAndIsRead(command));

        bool publish = false;
        int accounted = 0;
        foreach (IReadOnlyList<Word> simple in parsed.Commands)
        {
            IReadOnlyList<Word> words = AfterReservedWords(simple);
            if (words is not [{ IsLiteral: true } program, ..])
            {
                continue;
            }

            string name = LastPart(program.Value);
            if (Forges.Contains(name))
            {
                publish = true;
                accounted++;
            }
            else if (name == "git")
            {
                accounted++;

                // Review round 2: a path (./git, /usr/bin/git) may name another program than the git on PATH.
                unsure |= program.Value != "git";
                switch (ClassifyGit(words))
                {
                    case GitGuardVerdict.Publish:
                        publish = true;
                        break;
                    case GitGuardVerdict.Unsure:
                        unsure = true;
                        break;
                    default:
                        // In a form its table holds, a word that is written out is only text to git: a path, a pattern or a revision.
                        accounted += words.Skip(1).Where(word => word.IsLiteral).Sum(word => CountMentions(word.Value));
                        break;
                }
            }
        }

        if (publish)
        {
            return new GitFinding(GitGuardVerdict.Publish);
        }

        if (mentions == 0)
        {
            return unsure ? new GitFinding(GitGuardVerdict.Unsure, GitCause.Unreadable) : new GitFinding(GitGuardVerdict.None);
        }

        bool alone = parsed.Commands.Count == 1 && parsed.Substitutions.Count == 0;
        bool plain = !unsure && mentions == accounted && !ChangesFolder(parsed) && !NamesGitSteeringPath(command) && !NamesGitVariable(parsed)
            && (IsStraight(parsed) || PlainCommand.IsReadBesideGit(command, IsPlainGit));
        if ((plain && (alone || surroundings.PinsSettings)) || (!unsure && IsList(command, surroundings)) || IsGroup(command))
        {
            return new GitFinding(GitGuardVerdict.Plain);
        }

        bool wouldDoWithANewerGit = plain || (!unsure && IsList(command, surroundings with { PinsSettings = true }));
        return new GitFinding(GitGuardVerdict.Unsure, wouldDoWithANewerGit ? GitCause.OldGit : CauseOf(command, parsed, surroundings, namedOtherwise: mentions > accounted));
    }

    private static bool IsPlainGit(IReadOnlyList<(string Text, bool Expands, bool Globs)> words) =>
        ClassifyGit([.. words.Select(word => new Word(word.Text, word.Expands, word.Globs, IsAssignment: false))]) == GitGuardVerdict.Plain;

    /// <summary>Rules 4 and 5, then step 3, for a simple command whose command word is git.</summary>
    private static GitGuardVerdict ClassifyGit(IReadOnlyList<Word> words)
    {
        if (words is [_, { IsLiteral: true, Value: AsksItsVersion }])
        {
            return GitGuardVerdict.Plain;
        }

        int index = 1;
        bool redirected = false;
        while (index < words.Count)
        {
            Word word = words[index];
            if (!word.IsLiteral)
            {
                return GitGuardVerdict.Unsure;
            }

            string value = word.Value;
            if (RedirectingValueOptions.Contains(value, StringComparer.Ordinal))
            {
                if (index + 1 >= words.Count || !words[index + 1].IsLiteral)
                {
                    return GitGuardVerdict.Unsure;
                }

                redirected = true;
                index += 2;
            }
            else if (RedirectingValueOptions.Any(option => option.StartsWith("--", StringComparison.Ordinal) && value.StartsWith(option + "=", StringComparison.Ordinal)) || value == "--bare")
            {
                redirected = true;
                index++;
            }
            else if (GlobalFlags.Contains(value))
            {
                index++;
            }
            else if (value.StartsWith('-'))
            {
                return GitGuardVerdict.Unsure;
            }
            else
            {
                break;
            }
        }

        if (index >= words.Count)
        {
            return GitGuardVerdict.Unsure;
        }

        if (redirected)
        {
            // Review round 3: another repository's config (one the agent wrote) would be behind git. Publish still wins.
            return PublishSubcommands.Contains(words[index].Value) ? GitGuardVerdict.Publish : GitGuardVerdict.Unsure;
        }

        string subcommand = words[index].Value;
        if (PublishSubcommands.Contains(subcommand))
        {
            return GitGuardVerdict.Publish;
        }

        if (!AskedSubcommands.Contains(subcommand))
        {
            return GitGuardVerdict.Unsure;
        }

        return SafeForm(subcommand, words.Skip(index + 1).ToList()) ? GitGuardVerdict.Plain : GitGuardVerdict.Unsure;
    }

    /// <summary>Review B2: the subcommand's arguments are a form that rewrites no ref or config and names no program.</summary>
    private static bool SafeForm(string subcommand, IReadOnlyList<Word> arguments)
    {
        string[] values = [.. arguments.TakeWhile(word => word.Value != "--" || !word.IsLiteral).Select(word => word.IsLiteral || ReadsAsWritten(word) ? word.Value : "\0")];
        if (subcommand is "branch" or "reflog" or "remote" && values.Length < arguments.Count)
        {
            // Not paths: what follows -- is a branch to make, or a command of its own.
            return false;
        }

        if (subcommand is "blame" or "annotate" && arguments.Skip(values.Length).Skip(1).Any(word => !word.IsLiteral || word.Value.StartsWith('-')))
        {
            // Unlike the others, it reads options after a -- too (GitOptionsGuardTests asks git).
            return false;
        }

        if (values.Contains("\0"))
        {
            // An argument that expands could be any option; only paths after -- may.
            return false;
        }

        switch (subcommand)
        {
            case "branch":
                // At the end, one that takes a commit takes HEAD.
                return values is ["--show-current"]
                    || GitOptions.Accepts(subcommand, values is [.., "--contains" or "--no-contains" or "--merged" or "--no-merged"] ? [.. values, "HEAD"] : values);
            case "reflog":
                return values.Length == 0 || (values.Length == 1 && values[0] == "show");
            case "remote":
                return values.Length == 0 || (values.Length == 1 && values[0] is "-v");
            default:
                return GitOptions.Accepts(subcommand, values);
        }
    }

    /// <summary>
    /// A word marked as globbing only for braces bash leaves alone (no comma, no <c>..</c> inside, as <c>@{u}</c> and
    /// <c>HEAD^{tree}</c>) and no <c>*</c>, <c>?</c> or <c>[</c>: it reads as written.
    /// </summary>
    private static bool ReadsAsWritten(Word word)
    {
        if (word.Expands || word.Value.IndexOfAny(['*', '?', '[']) >= 0)
        {
            return false;
        }

        foreach (System.Text.RegularExpressions.Match group in BraceGroup().Matches(word.Value))
        {
            string inside = group.Value[1..^1];
            if (inside.Contains(',', StringComparison.Ordinal) || inside.Contains("..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\{[^{}]*\}")]
    private static partial System.Text.RegularExpressions.Regex BraceGroup();

    /// <summary>
    /// Builtins that change the shell's state for the commands after them: the environment, what a name runs, how words
    /// are read (review round 2). With a git mention, any of them is unsure.
    /// </summary>
    private static readonly HashSet<string> StateBuiltins = new(StringComparer.Ordinal)
    {
        "export", "declare", "typeset", "readonly", "local", "unset", "source", ".", "hash", "alias", "enable", "builtin",
        "command", "shopt", "eval", "exec", "function", "pushd", "popd", "mapfile", "readarray", "getopts", "let", "trap", "compgen", "complete", "compopt", "bind", "fc", "history",
    };

    /// <summary>What only <see cref="PlainCommand.IsReadBesideGit"/> may find beside git: control flow, tests, and <c>read</c>.</summary>
    private static readonly HashSet<string> FlowWords = new(StringComparer.Ordinal)
    {
        "if", "then", "elif", "else", "fi", "while", "until", "do", "done", "for", "select", "case", "esac", "coproc", "[", "[[", "test", "read",
    };

    /// <summary>The builtins that change nothing git reads when their arguments are written out. Of the rest, <c>echo</c>, <c>:</c>, <c>true</c>, <c>false</c> and
    /// <c>pwd</c> may be given anything, <c>cd</c> has rules of its own, and the others are <see cref="StateBuiltins"/> or <see cref="FlowWords"/>.</summary>
    private static readonly HashSet<string> WrittenOutBuiltins = new(StringComparer.Ordinal)
    {
        "bg", "break", "caller", "continue", "dirs", "disown", "exit", "fg", "help", "jobs", "kill", "logout", "printf", "return", "set", "shift", "suspend", "times", "type", "ulimit",
        "umask", "unalias", "wait",
    };

    /// <summary>
    /// Review round 2 (Major): a simple command that is only assignments (<c>PATH=.:$PATH; git status</c>), one whose
    /// command word is a state builtin, or an assignment before any command word: each can change which program a later
    /// <c>git</c> is, or what it reads (PATH, HOME, XDG_CONFIG_HOME, a shell function).
    /// </summary>
    private static bool ChangesShellState(Parsed parsed)
    {
        foreach (IReadOnlyList<Word> simple in parsed.Commands)
        {
            IReadOnlyList<Word> words = AfterReservedWords(simple);
            if (words.Count > 0 && ((Shell.IsAssignment(words[0].Value) && words is not [{ Value: "IFS=" }, { Value: "read" }, ..]) || (StateBuiltins.Contains(words[0].Value) && !AsksWhereAProgramIs(words))
                || (words[0].Value == "set" && !SetsPlainly(words))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary><c>command -v name …</c>, which prints a path and runs nothing.</summary>
    private static bool AsksWhereAProgramIs(IReadOnlyList<Word> words) => words is [{ Value: "command" }, { Value: "-v" }, _, ..] && words.All(word => word.IsLiteral);

    private static bool SetsPlainly(IReadOnlyList<Word> words) =>
        words.All(word => word.IsLiteral) && PlainCommand.SetBesideGit().IsMatch(string.Join(' ', words.Skip(1).Select(word => word.Value)));

    /// <summary>
    /// Rule (a) of feature 0055 (infosec, M-1): commands one after the other, with no control flow but <c>!</c> and <c>time</c>, no test, no arithmetic, no
    /// expansion but the plain ones, and every builtin's arguments written out. So nothing here sets a variable, and what a file or a variable holds is given
    /// only to other programs.
    /// </summary>
    private static bool IsStraight(Parsed parsed) => !parsed.Evaluates && parsed.Commands.All(simple =>
    {
        IReadOnlyList<Word> words = AfterReservedWords(simple);
        return simple.SkipLast(words.Count).Concat(words.Take(1)).All(word => !FlowWords.Contains(word.Value)) && words is not [{ Value: "IFS=" }, ..]
            && (words.Count == 0 || !WrittenOutBuiltins.Contains(words[0].Value) || HasPlainArguments(words[0].Value, [.. words.Skip(1)]));
    });

    private static bool HasPlainArguments(string builtin, IReadOnlyList<Word> arguments) => builtin switch
    {
        "wait" => arguments is [{ Value: "$!" }] || arguments.All(word => word.IsLiteral && !word.Value.StartsWith('-')),
        "jobs" => arguments.All(word => word.IsLiteral && !word.Value.StartsWith('-')),
        "printf" => arguments.All(word => word.IsLiteral) && PlainCommand.HasPlainFormat([.. arguments.Select(word => word.Value)]),
        _ => arguments.All(word => word.IsLiteral),
    };

    /// <summary>
    /// A simple command without the reserved words before its command word (<c>!</c>, <c>if</c>, <c>then</c>, <c>time -p</c>; infosec over feature 0055, M-1). The one
    /// other the shell has there, <c>{</c>, is left: it reads as a command word that can't be read.
    /// </summary>
    private static IReadOnlyList<Word> AfterReservedWords(IReadOnlyList<Word> simple)
    {
        int first = 0;
        bool timed = false;
        while (first < simple.Count && simple[first].IsLiteral && (FolderCheck.KeepCommandPosition.Contains(simple[first].Value) || (timed && simple[first].Value.StartsWith('-'))))
        {
            timed = simple[first].Value == "time" || simple[first].Value.StartsWith('-');
            first++;
        }

        return [.. simple.Skip(first)];
    }

    /// <summary>A program's name after a reserved word that isn't written out: braces and substitutions can make a builtin of it.</summary>
    private static bool HasUnreadableAfterReservedWords(Parsed parsed) => parsed.Commands.Any(simple =>
        AfterReservedWords(simple) is [{ IsLiteral: false, Value: not ("[" or "[[") }, ..] words && words.Count < simple.Count);

    /// <summary>A <c>cd</c>, which only a list may hold beside git (<see cref="IsList"/>).</summary>
    private static bool ChangesFolder(Parsed parsed) => parsed.Commands.Any(simple => AfterReservedWords(simple) is [{ Value: ChangeFolder }, ..]);

    /// <summary>A command but git's own with a word that is or holds the name of a variable git or <c>gh</c> reads. Only a list may hold one beside git, as text.</summary>
    private static bool NamesGitVariable(Parsed parsed) => parsed.Commands.Any(simple => AfterReservedWords(simple) is not [{ IsLiteral: true, Value: "git" }, ..] && simple.Any(word => GitVariableName().IsMatch(word.Value)));

    [System.Text.RegularExpressions.GeneratedRegex("(^|[^A-Za-z0-9_])(GIT|GH)_[A-Za-z0-9]")]
    private static partial System.Text.RegularExpressions.Regex GitVariableName();

    /// <summary>A shell function definition, <c>name()</c> with or without the <c>function</c> keyword (review round 2).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(^|[\s;&|(){}])[A-Za-z_.][A-Za-z0-9_.:-]*[ \t]*\([ \t]*\)")]
    private static partial System.Text.RegularExpressions.Regex DefinesFunction();

    /// <summary>
    /// Review B1: with a mention, a <c>GIT_*</c> or <c>GH_*</c> name assigned, exported or declared anywhere (any case).
    /// Read from the text with quotes and backslashes removed, as the mentions are.
    /// </summary>
    private static bool SetsGitVariable(string command, Parsed parsed)
    {
        string text = Unquoted(command);
        if (!parsed.Malformed && !parsed.Evaluates && parsed.Substitutions.Count == 0 && parsed.Bodies.Count == 0)
        {
            // Read whole, with nothing inside anything else: to a plain git command such a name in its arguments is only text.
            text = string.Join('\n', parsed.Commands.Where(simple => AfterReservedWords(simple) is not [{ IsLiteral: true, Value: "git" }, ..] words || ClassifyGit(words) != GitGuardVerdict.Plain)
                .Select(simple => string.Join(' ', simple.Select(word => Unquoted(word.Value)))));
        }

        return AssignsGitVariable().IsMatch(text) || DeclaresGitVariable(text, out _);
    }

    private static readonly string[] Declarations = ["export", "declare", "typeset", "readonly", "local"];

    private static readonly string[] GitVariableStarts = ["GIT_", "GH_"];

    /// <summary>
    /// Whether a command in <paramref name="text"/> declares variables and has, after that word, one that starts <c>GIT_</c> or <c>GH_</c> (any case). One pass: a
    /// text of many such words must not take longer than its length.
    /// </summary>
    /// <param name="looks">How many places were looked at, for the test.</param>
    internal static bool DeclaresGitVariable(string text, out int looks)
    {
        looks = 0;
        bool declares = false;
        for (int index = 0; index < text.Length; index++)
        {
            looks++;
            if (text[index] is ';' or '&' or '|' or '\n')
            {
                declares = false;
            }
            else if (declares && text[index] is ' ' or '\t' && StartsAny(GitVariableStarts, index + 1) is not null)
            {
                return true;
            }
            else if (!declares && (index == 0 || !(char.IsAsciiLetterOrDigit(text[index - 1]) || text[index - 1] == '_')) && StartsAny(Declarations, index) is { } word)
            {
                int after = index + word.Length;
                declares = after < text.Length && text[after] is ' ' or '\t';
            }
        }

        return false;

        string? StartsAny(string[] words, int at) => Array.Find(words, word => string.Compare(text, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)(^|[^A-Za-z0-9_])(GIT|GH)_[A-Za-z0-9_]*\+?=")]
    private static partial System.Text.RegularExpressions.Regex AssignsGitVariable();

    /// <summary>Rule "also refused": a command word that holds an expansion, a glob or a brace, or <c>eval</c>, at any depth.</summary>
    private static bool HasUnreadableCommandWord(Parsed parsed, int depth)
    {
        foreach (IReadOnlyList<Word> simple in parsed.Commands)
        {
            Word? commandWord = simple.FirstOrDefault(word => !word.IsAssignment);
            if (commandWord is not null && (!commandWord.IsLiteral || commandWord.Value == "eval"))
            {
                return true;
            }
        }

        foreach (string nested in parsed.Substitutions)
        {
            if (depth >= DeepestNesting || HasUnreadableCommandWord(Shell.Parse(nested), depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Step 1: the mentions in the text with quotes, backslashes and line continuations removed. In a comment a backslash joins nothing, so a mention that
    /// joining hides counts too.
    /// </summary>
    private static int CountMentions(string command) => Math.Max(MentionsIn(Unquoted(command)), MentionsIn(WithoutQuotes(command)));

    private static int MentionsIn(string text)
    {
        int count = 0;
        int start = -1;
        for (int index = 0; index <= text.Length; index++)
        {
            bool inRun = index < text.Length && IsNameCharacter(text[index]);
            if (inRun && start < 0)
            {
                start = index;
            }
            else if (!inRun && start >= 0)
            {
                count += Mentions(text[start..index]) ? 1 : 0;
                start = -1;
            }
        }

        return count;
    }

    /// <summary>The path parts that steer git when written: a git folder, attributes (filters), submodules (review round 4) and the user's settings (feature 0055, AC-8).</summary>
    private static readonly HashSet<string> SteeringParts = new(StringComparer.OrdinalIgnoreCase) { ".git", ".gitattributes", ".gitmodules", ".gitconfig" };

    /// <summary>The user's settings in their other place, two parts of a path one after the other.</summary>
    private static readonly (string Folder, string In) SteeringFolder = (".config", "git");

    /// <summary>
    /// Review round 4 (Major): a word with a path part <c>.git</c>, <c>.gitattributes</c>, <c>.gitmodules</c> or <c>.gitconfig</c>, or
    /// <c>.config/git</c> (any case), read as the mentions are. In a folder with no repository pinned, an agent-made <c>.git</c> would put its config behind
    /// <c>git</c>; attributes and submodules name filters and nested repositories. <c>.gitignore</c> and <c>.github</c> do not.
    /// </summary>
    private static bool NamesGitSteeringPath(string command)
    {
        string text = Unquoted(command);
        int start = -1;
        for (int index = 0; index <= text.Length; index++)
        {
            bool inRun = index < text.Length && IsNameCharacter(text[index]);
            if (inRun && start < 0)
            {
                start = index;
            }
            else if (!inRun && start >= 0)
            {
                string[] parts = [.. text[start..index].Split('/').Where(part => part is not ("" or "."))];
                if (parts.Any(SteeringParts.Contains) || parts.Zip(parts.Skip(1)).Any(pair =>
                    pair.First.Equals(SteeringFolder.Folder, StringComparison.OrdinalIgnoreCase) && pair.Second.Equals(SteeringFolder.In, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                start = -1;
            }
        }

        return false;
    }

    /// <summary>A backslash before a line's end joins the lines, but for one that is itself written with a backslash.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\\)((?:\\\\)*)\\\n")]
    private static partial System.Text.RegularExpressions.Regex LineContinuation();

    private static string Unquoted(string command) => WithoutQuotes(LineContinuation().Replace(command, "$1"));

    private static string WithoutQuotes(string command) => command
        .Replace("'", string.Empty, StringComparison.Ordinal)
        .Replace("\"", string.Empty, StringComparison.Ordinal)
        .Replace("\\", string.Empty, StringComparison.Ordinal);

    private static bool Mentions(string run)
    {
        string last = LastPart(run).ToLowerInvariant();
        return last == "git" || last.StartsWith("git-", StringComparison.Ordinal) || Forges.Contains(last);
    }

    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '+' or '-' or '/';

    private static string LastPart(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? path : path[(slash + 1)..];
    }

    /// <summary>One shell word: its value with quotes removed, and whether it could be anything other than that value.</summary>
    private sealed record Word(string Value, bool Expands, bool Globs, bool IsAssignment)
    {
        public bool IsLiteral => !Expands && !Globs;
    }

    /// <param name="Commands">The simple commands at top level and in <c>( … )</c> subshells, in order.</param>
    /// <param name="Substitutions">The text inside every <c>$( )</c>, backticks and process substitution, and every expanding here-document body.</param>
    /// <param name="Malformed">An unclosed quote or substitution, or one whose end isn't certain.</param>
    /// <param name="Bodies">The text of every here-document.</param>
    /// <param name="WritesFile">Output is redirected to a file that is not <c>/dev/null</c>.</param>
    /// <param name="Evaluates">An expansion that isn't one of <see cref="PlainCommand"/>'s, arithmetic, or a <c>{name}&gt;</c>: each can assign or run.</param>
    /// <param name="HasSubshell">A <c>(</c> of its own.</param>
    private sealed record Parsed(IReadOnlyList<IReadOnlyList<Word>> Commands, IReadOnlyList<string> Substitutions, bool Malformed, IReadOnlyList<string> Bodies, bool WritesFile, bool Evaluates, bool HasSubshell);

    /// <summary>
    /// A small bash-like lexer (section 6.2, step 2): quotes, backslashes, the operators <c>; &amp;&amp; || | &amp;</c>,
    /// newline, <c>( )</c>, redirections, comments and here-documents. Substitutions are kept whole inside their word and
    /// returned for the unreadable check; it does not need to agree with bash in full, only never to call a word plain
    /// when bash could read it as something else.
    /// </summary>
    private sealed partial class Shell
    {
        private readonly string _text;
        private readonly List<IReadOnlyList<Word>> _commands = [];
        private readonly List<string> _substitutions = [];
        private readonly List<string> _bodies = [];
        private readonly List<Word> _words = [];
        private readonly List<(string Delimiter, bool StripTabs, bool Expands)> _pendingBodies = [];
        private readonly StringBuilder _value = new();
        private int _index;
        private bool _inWord;
        private bool _expands;
        private bool _globs;
        private bool _quoted;
        private bool _malformed;
        private Redirect _redirect;
        private bool _output;
        private bool _writesFile;
        private bool _evaluates;
        private bool _hasSubshell;
        private readonly int _depth;

        private enum Redirect { None, Target, HereDocument, StrippedHereDocument }

        private Shell(string text, int depth) => (_text, _depth) = (text, depth);

        public static Parsed Parse(string text) => Parse(text, depth: 0);

        private static Parsed Parse(string text, int depth)
        {
            Shell shell = new(text, depth);
            shell.Run();
            return new Parsed(shell._commands, shell._substitutions, shell._malformed, shell._bodies, shell._writesFile, shell._evaluates, shell._hasSubshell);
        }

        private void Run()
        {
            while (_index < _text.Length)
            {
                int start = _index;
                char c = _text[_index];
                char next = _index + 1 < _text.Length ? _text[_index + 1] : '\0';
                switch (c)
                {
                    case ' ' or '\t':
                        EndWord();
                        _index++;
                        break;
                    case '\n':
                        EndCommand();
                        _index++;
                        SkipHereDocumentBodies();
                        break;
                    case '#' when !_inWord:
                        while (_index < _text.Length && _text[_index] != '\n')
                        {
                            _index++;
                        }

                        // A comment ends here whatever it ends in; the count of mentions, which joins the lines, would miss what follows.
                        _malformed |= _index < _text.Length && _text[_index - 1] == '\\';
                        break;
                    case ';' or '(' or ')':
                        _hasSubshell |= c == '(';
                        _evaluates |= c == '(' && ContinuationsSkipped(_index + 1).StartsWith('(');
                        EndCommand();
                        _index++;
                        break;
                    case '&' when next == '>':
                        EndWord();
                        _index += 2;
                        _index += _index < _text.Length && _text[_index] == '>' ? 1 : 0;
                        _redirect = Redirect.Target;
                        _output = true;
                        break;
                    case '&' or '|':
                        EndCommand();
                        _index += next is '&' or '|' ? 2 : 1;
                        break;
                    case '<' or '>' when next == '(':
                        _index++;
                        Substitute(')');
                        break;
                    case '<' or '>':
                        StartRedirect();
                        break;
                    case '\\':
                        // A line continuation joins two lines into one word; any other escaped character is literal.
                        if (next != '\n')
                        {
                            Append(next == '\0' ? string.Empty : next.ToString(), quoted: true);
                        }

                        _index += 2;
                        break;
                    case '\'':
                        SingleQuoted();
                        break;
                    case '"':
                        DoubleQuoted();
                        break;
                    case '$':
                        Dollar();
                        break;
                    case '`':
                        Backtick();
                        break;
                    default:
                        _globs |= c is '*' or '?' or '[' or '{' or '}';
                        Append(c.ToString(), quoted: false);
                        _index++;
                        break;
                }

                // The text of a here-document starts after the next line's end: which that is isn't certain when a quote or a substitution holds one.
                _malformed |= _pendingBodies.Count > 0 && c is '\'' or '"' or '$' or '`' or '<' or '>' && _text.AsSpan(start.._index).Contains('\n');
            }

            EndCommand();
            if (_pendingBodies.Count > 0)
            {
                // A here-document whose line never ended: bash reads nothing more as commands.
                _pendingBodies.Clear();
            }
        }

        private void Append(string text, bool quoted)
        {
            _inWord = true;
            _quoted |= quoted;
            _value.Append(text);
        }

        private void EndWord()
        {
            if (!_inWord)
            {
                return;
            }

            string value = _value.ToString();
            switch (_redirect)
            {
                case Redirect.Target:
                    // A number is the stream another is joined to.
                    _writesFile |= _output && value != "/dev/null" && !value.All(char.IsAsciiDigit);
                    break;
                case Redirect.HereDocument or Redirect.StrippedHereDocument:
                    // Bash and this reader end the text at the same line only for a plain word.
                    _malformed |= _expands || !PlainDelimiter().IsMatch(value);
                    _pendingBodies.Add((value, _redirect == Redirect.StrippedHereDocument, !_quoted));
                    break;
                default:
                    bool assignment = (_words.Count == 0 || _words[^1].IsAssignment) && IsAssignment(value);
                    _words.Add(new Word(value, _expands, _globs, assignment));
                    break;
            }

            _redirect = Redirect.None;
            _value.Clear();
            _inWord = false;
            _expands = false;
            _globs = false;
            _quoted = false;
        }

        private void EndCommand()
        {
            EndWord();
            if (_words.Count > 0)
            {
                _commands.Add([.. _words]);
                _words.Clear();
            }
        }

        public static bool IsAssignment(string value)
        {
            int equals = value.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || !(char.IsAsciiLetter(value[0]) || value[0] == '_'))
            {
                return false;
            }

            string name = value[..equals].TrimEnd('+');
            return name.Length > 0 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_');
        }

        /// <summary>The text from <paramref name="start"/>, without the line continuations it starts with: bash joins what is around them.</summary>
        private ReadOnlySpan<char> ContinuationsSkipped(int start)
        {
            ReadOnlySpan<char> rest = _text.AsSpan(Math.Min(start, _text.Length));
            while (rest.StartsWith("\\\n"))
            {
                rest = rest[2..];
            }

            return rest;
        }

        private void StartRedirect()
        {
            _evaluates |= _inWord && _value is ['{', ..] && _value[^1] == '}';

            // A word of digits right before the operator is a file descriptor, not an argument.
            bool descriptor = _inWord && !_quoted && !_expands && _value.Length > 0 && _value.ToString().All(char.IsAsciiDigit);
            if (descriptor)
            {
                _value.Clear();
                _inWord = false;
            }
            else
            {
                EndWord();
            }

            int length = 1;
            Redirect kind = Redirect.Target;
            ReadOnlySpan<char> rest = _text.AsSpan(_index);
            if (rest.StartsWith("<<<"))
            {
                length = 3;
            }
            else if (rest.StartsWith("<<-"))
            {
                length = 3;
                kind = Redirect.StrippedHereDocument;
            }
            else if (rest.StartsWith("<<"))
            {
                length = 2;
                kind = Redirect.HereDocument;
            }
            else if (rest.Length > 1 && rest[1] is '>' or '&' or '|' or '<')
            {
                length = 2;
            }

            // Bash joins an operator that a line continuation parts, which could make a here-document of it.
            _malformed |= ContinuationsSkipped(_index + 1).Length < _text.Length - _index - 1 || ContinuationsSkipped(_index + length).Length < _text.Length - _index - length;
            _malformed |= length == 2 && rest[1] == '&' && ClosesAndGoesOn().IsMatch(_text, _index + length);
            _output = _text[_index] == '>';
            _index += length;
            _redirect = kind;
        }

        /// <summary>After <c>&gt;&amp;</c> or <c>&lt;&amp;</c>, a <c>-</c> is a word to bash whatever stands right after it, which then starts the next one.</summary>
        [System.Text.RegularExpressions.GeneratedRegex(@"\G(?:[ \t]|\\\n)*-[^ \t\n;&|<>()]")]
        private static partial System.Text.RegularExpressions.Regex ClosesAndGoesOn();

        [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9_.-]+\z")]
        private static partial System.Text.RegularExpressions.Regex PlainDelimiter();

        private void SkipHereDocumentBodies()
        {
            foreach ((string delimiter, bool stripTabs, bool expands) in _pendingBodies)
            {
                int bodyStart = _index;
                while (_index < _text.Length)
                {
                    int lineEnd = _text.IndexOf('\n', _index);
                    int end = lineEnd < 0 ? _text.Length : lineEnd;
                    string line = _text[_index..end];
                    if ((stripTabs ? line.TrimStart('\t') : line) == delimiter)
                    {
                        RecordBody(bodyStart, _index, expands);
                        _index = lineEnd < 0 ? _text.Length : lineEnd + 1;
                        bodyStart = -1;
                        break;
                    }

                    _index = lineEnd < 0 ? _text.Length : lineEnd + 1;
                }

                if (bodyStart >= 0)
                {
                    RecordBody(bodyStart, _index, expands);
                }
            }

            _pendingBodies.Clear();
        }

        /// <summary>An expanding here-document body runs its substitutions: they are read as if in double quotes.</summary>
        private void RecordBody(int start, int end, bool expands)
        {
            _bodies.Add(_text[start..end]);
            if (expands)
            {
                // Bash joins a line that ends in a backslash to the next, which may be the one that would end the text; and before a quote a backslash is only text.
                _malformed |= _text[start..end].Contains("\\\n", StringComparison.Ordinal) || _text[start..end].Contains("\\\"", StringComparison.Ordinal);
                Parsed body = Parse("\"" + _text[start..end].Replace("\"", "\\\"", StringComparison.Ordinal) + "\"", _depth);
                _substitutions.AddRange(body.Substitutions);
                _malformed |= body.Malformed;
                _evaluates |= body.Evaluates;
            }
        }

        private void SingleQuoted()
        {
            int close = _text.IndexOf('\'', _index + 1);
            if (close < 0)
            {
                _malformed = true;
                Append(_text[(_index + 1)..], quoted: true);
                _index = _text.Length;
                return;
            }

            Append(_text[(_index + 1)..close], quoted: true);
            _index = close + 1;
        }

        private void DoubleQuoted()
        {
            _index++;
            _inWord = true;
            _quoted = true;
            while (_index < _text.Length)
            {
                char c = _text[_index];
                switch (c)
                {
                    case '"':
                        _index++;
                        return;
                    case '\\' when _index + 1 < _text.Length:
                        char escaped = _text[_index + 1];
                        if (escaped != '\n')
                        {
                            _value.Append(escaped is '$' or '`' or '"' or '\\' ? escaped.ToString() : "\\" + escaped);
                        }

                        _index += 2;
                        break;
                    case '$':
                        Dollar(quoted: true);
                        break;
                    case '`':
                        Backtick();
                        break;
                    default:
                        _value.Append(c);
                        _index++;
                        break;
                }
            }

            _malformed = true;
        }

        private void Dollar(bool quoted = false)
        {
            _inWord = true;
            _expands = true;
            char next = _index + 1 < _text.Length ? _text[_index + 1] : '\0';

            // A line continuation after the dollar joins it to what follows.
            _evaluates |= next == '[' || ContinuationsSkipped(_index + 1).Length < _text.Length - _index - 1;
            switch (next)
            {
                case '(':
                    _evaluates |= ContinuationsSkipped(_index + 2).StartsWith('(');
                    _index++;
                    Substitute(')');
                    break;
                case '{':
                    int close = _text.IndexOf('}', _index + 2);
                    _malformed |= close < 0;
                    _evaluates |= !PlainCommand.Braced().IsMatch(_text, _index + 1);
                    _value.Append(close < 0 ? _text[_index..] : _text[_index..(close + 1)]);
                    _index = close < 0 ? _text.Length : close + 1;
                    break;
                case '\'' or '"' when !quoted:
                    // $'…' and $"…": quoted text that bash transforms; never a literal.
                    _index++;
                    if (next == '\'')
                    {
                        // A backslash in it can keep the quote after it from closing it.
                        int first = _text.IndexOf('\'', _index + 1);
                        _malformed |= first > 0 && _text.AsSpan(_index..first).Contains('\\');
                        SingleQuoted();
                    }
                    else
                    {
                        DoubleQuoted();
                    }

                    _expands = true;
                    break;
                default:
                    // $$ is a value of its own, but bash's search for the end of a quote may pair its second dollar with what follows.
                    _malformed |= next == '$' && ContinuationsSkipped(_index + 2) is ['(' or '{' or '[' or '\'' or '"', ..];
                    _value.Append('$');
                    _index++;
                    break;
            }
        }

        /// <summary>From an opening parenthesis at the index, to its match: the inner text is a substitution.</summary>
        private void Substitute(char closing)
        {
            _inWord = true;
            _expands = true;
            int start = _index + 1;
            int depth = 0;
            while (_index < _text.Length)
            {
                char c = _text[_index];
                if (c == '\\')
                {
                    _index += 2;
                    continue;
                }

                if (c is '\'' or '"')
                {
                    int close = _text.IndexOf(c, _index + 1);
                    if (close < 0)
                    {
                        break;
                    }

                    _index = close + 1;
                    continue;
                }

                depth += c == '(' ? 1 : 0;
                if (c == closing && --depth == 0)
                {
                    // Not read deeper than this: the text can nest as deep as it is long.
                    _malformed |= !CertainEnd().IsMatch(_text[start.._index]) || _depth >= DeepestNesting || Parse(_text[start.._index], _depth + 1).Malformed;
                    _substitutions.Add(_text[start.._index]);
                    _value.Append(_text[(start - 1).._index]);
                    _index++;
                    return;
                }

                _index++;
            }

            _malformed = true;
            _substitutions.Add(_text[Math.Min(start, _text.Length)..]);
            _index = _text.Length;
        }

        /// <summary>
        /// The text of a substitution whose end this reader and bash see at the same place: no backslash, backquote, comment, here-document, <c>case</c> outside quotes,
        /// <c>${</c> or <c>$[</c>, and in double quotes no substitution of its own.
        /// </summary>
        [System.Text.RegularExpressions.GeneratedRegex(@"^('[^'\\]*'|""([^""\\`$]|\$(?![({[]))*""|<(?!<)|\$(?![{[])|(?!\bcase\b)[^'""\\`#<$])*\z", System.Text.RegularExpressions.RegexOptions.Singleline)]
        private static partial System.Text.RegularExpressions.Regex CertainEnd();

        private void Backtick()
        {
            _inWord = true;
            _expands = true;
            int index = _index + 1;
            while (index < _text.Length && _text[index] != '`')
            {
                index += _text[index] == '\\' ? 2 : 1;
            }

            if (index >= _text.Length)
            {
                _malformed = true;
                _substitutions.Add(_text[Math.Min(_index + 1, _text.Length)..]);
                _index = _text.Length;
                return;
            }

            _substitutions.Add(_text[(_index + 1)..index]);
            _index = index + 1;
        }
    }
}
