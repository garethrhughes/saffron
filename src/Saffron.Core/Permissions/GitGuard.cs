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
/// Pure, and **not the lock**: the sandbox's read-only git folders (section 5.3) and no network are. What the guard
/// guarantees is narrower: a command it calls Plain names git only as the literal word <c>git</c> (no path) in top-level
/// command words; holds no assignment of any variable, no builtin that changes the shell's state (<c>export</c>,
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
/// <item>Each mention must be the command word of a top-level simple command, with no assignment before it, written as
/// a literal word; git's global options from a fixed set; a subcommand from a fixed positive list, with only its safe
/// options, and literal arguments (an expansion only after <c>--</c>). Anything else is unsure.</item>
/// <item>With a mention, any assignment, <c>export</c>, <c>declare</c>, <c>typeset</c>, <c>readonly</c> or <c>local</c> of
/// a name starting <c>GIT_</c> or <c>GH_</c> (any case), anywhere in the command, is unsure (review B1).</item>
/// <item>Publishing subcommands and forge CLIs are refused as publish.</item>
/// <item>Also unsure, with or without a mention: a command word (at any depth) that holds an expansion, a glob or a
/// brace, and <c>eval</c>. <c>[</c> is an ordinary command word and <c>{ …; }</c> the commands inside it, but beside either
/// a mention is unsure, and so is anything not read for certain (<see cref="IsReadWhole"/>; issue #35).</item>
/// </list>
/// </summary>
public static partial class GitGuard
{
    private const int DeepestNesting = 8;

    /// <summary>
    /// Built-in subcommands that go on to the user (rule 5), a positive list, each with the options it may carry
    /// (<see cref="SafeOptions"/>; review B2). Left out because a form of them rewrites refs or config or runs a program:
    /// <c>config</c>, <c>reset</c>, <c>symbolic-ref</c>, <c>help</c>, <c>init</c>, <c>sparse-checkout</c>,
    /// <c>verify-commit</c>, <c>verify-tag</c>, and <c>fetch</c>, <c>ls-remote</c>, <c>archive</c> (<c>--upload-pack</c>,
    /// <c>--exec</c>). <c>branch</c>, <c>reflog</c> and <c>remote</c> are asked only in their listing forms.
    /// </summary>
    public static IReadOnlySet<string> AskedSubcommands { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "add", "annotate", "apply", "blame", "branch", "cat-file", "check-attr", "check-ignore", "check-mailmap",
        "check-ref-format", "checkout", "cherry", "clean", "count-objects", "describe", "diff", "diff-files",
        "diff-index", "diff-tree", "for-each-ref", "fsck", "grep", "log", "ls-files", "ls-tree", "merge-base", "mv",
        "name-rev", "range-diff", "reflog", "remote", "restore", "rev-list", "rev-parse", "rm", "shortlog", "show",
        "show-branch", "show-ref", "status", "switch", "var", "version", "whatchanged",
    };

    /// <summary>
    /// Long options (the name before any <c>=</c>) a listed subcommand may carry: display, selection and plumbing queries.
    /// Not here, so unsure: <c>--ext-diff</c>, <c>--textconv</c>, <c>--filters</c>, <c>--exec</c>, <c>--output</c>,
    /// <c>--open-files-in-pager</c>, <c>--show-signature</c>, and every option not recognised (review B2).
    /// </summary>
    private static readonly HashSet<string> SafeLongOptions = new(StringComparer.Ordinal)
    {
        "--all", "--short", "--branch", "--porcelain", "--untracked-files", "--ignored", "--quiet", "--patch",
        "--stat", "--shortstat", "--numstat", "--name-only", "--name-status", "--summary", "--no-patch", "--oneline", "--graph",
        "--decorate", "--no-decorate", "--abbrev-commit", "--abbrev", "--pretty", "--format", "--date", "--relative-date",
        "--reverse", "--follow", "--first-parent", "--no-merges", "--merges", "--author", "--committer", "--since", "--after",
        "--until", "--before", "--grep", "--regexp-ignore-case", "--max-count", "--skip", "--ignore-all-space",
        "--ignore-space-change", "--cached", "--staged", "--word-diff", "--color", "--no-color", "--color-words", "--unified",
        "--function-context", "--minimal", "--diff-filter", "--raw", "--full-index", "--no-ext-diff", "--no-textconv",
        "--exit-code", "--check", "--tags", "--long", "--always", "--contains", "--merged", "--no-merged", "--points-at",
        "--sort", "--count", "--heads", "--remotes", "--list", "--extended-regexp", "--fixed-strings", "--line-number",
        "--show-toplevel", "--git-dir", "--git-common-dir", "--is-inside-work-tree", "--abbrev-ref", "--verify",
        "--symbolic-full-name", "--show-prefix", "--show-cdup", "--is-bare-repository", "--path-format", "--others",
        "--modified", "--deleted", "--exclude-standard", "--error-unmatch", "--full-name", "--ancestry-path", "--left-right",
        "--cherry-pick", "--boundary", "--topo-order", "--date-order", "--source", "--name-rev", "--detach", "--dry-run",
        "--ignore-case", "--word-regexp", "--files-with-matches", "--no-index", "--show-current", "--stdin",
    };

    /// <summary>Short options a listed subcommand may carry, alone or clustered (<c>-sb</c>), or with digits (<c>-n5</c>, <c>-U3</c>, <c>-5</c>).</summary>
    private const string SafeShortLetters = "sbuvqpzarinlehHEFIULS";

    /// <summary>Options whose value may follow as the next word.</summary>
    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "-n", "-U", "-L", "-S", "-G", "-e", "--max-count", "--format", "--pretty", "--author", "--committer", "--since", "--after",
        "--until", "--before", "--grep", "--sort", "--date", "--diff-filter", "--skip", "--contains", "--merged", "--no-merged",
        "--points-at", "--abbrev", "--path-format", "--unified",
    };

    /// <summary>Per subcommand, the short letters that mean something else there and so are not safe (review B2).</summary>
    private static readonly Dictionary<string, string> UnsafeLetters = new(StringComparer.Ordinal)
    {
        ["checkout"] = "bBpi",
        ["switch"] = "cC",
        ["add"] = "pei",
        ["restore"] = "pi",
        ["hash-object"] = "w",
    };

    /// <summary>Per subcommand, the long options on the safe list that are not safe there: hunk-by-hunk and editor forms (review round 2).</summary>
    private static readonly Dictionary<string, string[]> UnsafeLongOptions = new(StringComparer.Ordinal)
    {
        ["checkout"] = ["--patch", "--interactive", "--edit"],
        ["add"] = ["--patch", "--interactive", "--edit"],
        ["restore"] = ["--patch", "--interactive", "--edit"],
    };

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

    /// <summary>
    /// Global options that point git at another repository, folder or program (review round 3): their value is skipped so
    /// a publishing subcommand is still seen, but the command is unsure. Any other option is unsure too.
    /// </summary>
    private static readonly string[] RedirectingValueOptions = ["-C", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--exec-path", "--config-env", "-c"];

    public static GitGuardVerdict Check(string command)
    {
        ArgumentNullException.ThrowIfNull(command);

        int mentions = CountMentions(command);
        Parsed parsed = Shell.Parse(command);

        bool unsure = parsed.Malformed && mentions > 0;
        unsure |= mentions > 0 && (SetsGitVariable(command) || ChangesShellState(parsed) || DefinesFunction().IsMatch(command) || NamesGitSteeringPath(command));
        unsure |= HasUnreadableCommandWord(parsed, depth: 0);
        unsure |= HasTestOrGroup(parsed, depth: 0) && (mentions > 0 || !IsReadWhole(parsed, depth: 0));

        bool publish = false;
        int accounted = 0;
        foreach (IReadOnlyList<Word> simple in parsed.Commands)
        {
            if (simple.Count == 0 || !simple[0].IsLiteral)
            {
                continue;
            }

            string name = LastPart(simple[0].Value);
            if (Forges.Contains(name))
            {
                publish = true;
                accounted++;
            }
            else if (name == "git")
            {
                accounted++;

                // Review round 2: a path (./git, /usr/bin/git) may name another program than the git on PATH.
                unsure |= simple[0].Value != "git";
                switch (ClassifyGit(simple))
                {
                    case GitGuardVerdict.Publish:
                        publish = true;
                        break;
                    case GitGuardVerdict.Unsure:
                        unsure = true;
                        break;
                }
            }
        }

        if (publish)
        {
            return GitGuardVerdict.Publish;
        }

        if (unsure || mentions > accounted)
        {
            return GitGuardVerdict.Unsure;
        }

        return mentions == 0 ? GitGuardVerdict.None : GitGuardVerdict.Plain;
    }

    /// <summary>Rules 4 and 5, then step 3, for a simple command whose command word is git.</summary>
    private static GitGuardVerdict ClassifyGit(IReadOnlyList<Word> words)
    {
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
        if (values.Contains("\0"))
        {
            // An argument that expands could be any option; only paths after -- may.
            return false;
        }

        switch (subcommand)
        {
            case "branch":
                return values.All(value => value is "-a" or "--all" or "-r" or "--remotes" or "--list" or "-l" or "-v" or "-vv");
            case "reflog":
                return values.Length == 0 || (values.Length == 1 && values[0] == "show");
            case "remote":
                return values.Length == 0 || (values.Length == 1 && values[0] is "-v");
            default:
                break;
        }

        string unsafeLetters = UnsafeLetters.GetValueOrDefault(subcommand, string.Empty);
        for (int at = 0; at < values.Length; at++)
        {
            string value = values[at];
            if (!value.StartsWith('-') || value == "-")
            {
                continue;
            }

            if (value.StartsWith("--", StringComparison.Ordinal))
            {
                string name = value.Split('=', 2)[0];
                if (!SafeLongOptions.Contains(name) || UnsafeLongOptions.GetValueOrDefault(subcommand, []).Contains(name, StringComparer.Ordinal))
                {
                    return false;
                }

                at += !value.Contains('=', StringComparison.Ordinal) && ValueOptions.Contains(name) ? 1 : 0;
                continue;
            }

            string cluster = value[1..];
            if (cluster.All(char.IsAsciiDigit))
            {
                continue;
            }

            string letters = cluster.TrimEnd("0123456789".ToCharArray());
            if (letters.Length == 0 || !letters.All(letter => SafeShortLetters.Contains(letter, StringComparison.Ordinal) && !unsafeLetters.Contains(letter, StringComparison.Ordinal)))
            {
                return false;
            }

            at += letters.Length == cluster.Length && ValueOptions.Contains("-" + letters[^1]) && letters.Length == 1 ? 1 : 0;
        }

        return true;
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
        "command", "shopt", "eval", "exec", "function", "cd", "pushd", "popd",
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
            if (simple.Count == 0)
            {
                continue;
            }

            Word? commandWord = simple.FirstOrDefault(word => !word.IsAssignment);
            if (commandWord is null || simple[0].IsAssignment || StateBuiltins.Contains(commandWord.Value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A shell function definition, <c>name()</c> with or without the <c>function</c> keyword (review round 2).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(^|[\s;&|(){}])[A-Za-z_.][A-Za-z0-9_.:-]*[ \t]*\([ \t]*\)")]
    private static partial System.Text.RegularExpressions.Regex DefinesFunction();

    /// <summary>
    /// Review B1: with a mention, a <c>GIT_*</c> or <c>GH_*</c> name assigned, exported or declared anywhere (any case).
    /// Read from the text with quotes and backslashes removed, as the mentions are.
    /// </summary>
    private static bool SetsGitVariable(string command)
    {
        string text = Unquoted(command);
        return AssignsGitVariable().IsMatch(text) || DeclaresGitVariable().IsMatch(text);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)(^|[^A-Za-z0-9_])(GIT|GH)_[A-Za-z0-9_]*\+?=")]
    private static partial System.Text.RegularExpressions.Regex AssignsGitVariable();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?i)(^|[^A-Za-z0-9_])(export|declare|typeset|readonly|local)([ \t]+[^;&|\n]*)?[ \t](GIT|GH)_")]
    private static partial System.Text.RegularExpressions.Regex DeclaresGitVariable();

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

    /// <summary>Step 1: the mentions in the text with quotes, backslashes and line continuations removed.</summary>
    private static int CountMentions(string command)
    {
        string text = Unquoted(command);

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

    /// <summary>The path parts that steer git when written: a git folder, attributes (filters) and submodules (review round 4).</summary>
    private static readonly HashSet<string> SteeringParts = new(StringComparer.OrdinalIgnoreCase) { ".git", ".gitattributes", ".gitmodules" };

    /// <summary>
    /// Review round 4 (Major): a word with a path part <c>.git</c>, <c>.gitattributes</c> or <c>.gitmodules</c> (any case), read
    /// as the mentions are. In a folder with no repository pinned, an agent-made <c>.git</c> would put its config behind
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
                if (text[start..index].Split('/').Any(SteeringParts.Contains))
                {
                    return true;
                }

                start = -1;
            }
        }

        return false;
    }

    private static string Unquoted(string command) => command.Replace("\\\n", string.Empty, StringComparison.Ordinal)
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

    /// <param name="Commands">The simple commands at top level, in <c>( … )</c> subshells and in <c>{ …; }</c> groups, in order.</param>
    /// <param name="Substitutions">The text inside every <c>$( )</c>, backticks and process substitution, and every expanding here-document body.</param>
    /// <param name="Malformed">An unclosed quote or substitution.</param>
    /// <param name="HasTestOrGroup">A <c>[</c> is a command word, or a group is opened or closed (issue #35).</param>
    /// <param name="Uncertain">A form bash may read differently, or a group not opened and closed in pairs; asked only with <paramref name="HasTestOrGroup"/>.</param>
    private sealed record Parsed(IReadOnlyList<IReadOnlyList<Word>> Commands, IReadOnlyList<string> Substitutions, bool Malformed, bool HasTestOrGroup, bool Uncertain);

    /// <summary>
    /// A small bash-like lexer (section 6.2, step 2): quotes, backslashes, the operators <c>; &amp;&amp; || | &amp;</c>,
    /// newline, <c>( )</c>, redirections, comments and here-documents. Substitutions are kept whole inside their word and
    /// returned for the unreadable check; it does not need to agree with bash in full, only never to call a word plain
    /// when bash could read it as something else.
    /// </summary>
    private sealed class Shell
    {
        private readonly string _text;
        private readonly List<IReadOnlyList<Word>> _commands = [];
        private readonly List<string> _substitutions = [];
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

        // Issue #35: how many groups and parentheses are open, and whether this command is what follows a closed group.
        private int _groups;
        private int _parentheses;
        private bool _afterGroup;
        private bool _hasTestOrGroup;
        private bool _uncertain;

        private enum Redirect { None, Target, HereDocument, StrippedHereDocument }

        private Shell(string text) => _text = text;

        public static Parsed Parse(string text)
        {
            Shell shell = new(text);
            shell.Run();
            return new Parsed(shell._commands, shell._substitutions, shell._malformed, shell._hasTestOrGroup, shell._uncertain || shell._groups > 0 || shell._parentheses > 0);
        }

        private void Run()
        {
            while (_index < _text.Length)
            {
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

                        break;
                    case '(':
                        // After a word it is a function, an array or a pattern, and doubled it is arithmetic.
                        _uncertain |= next == '(' || _inWord || _afterGroup || !_words.TrueForAll(word => word.IsLiteral && CommandFollows.Contains(word.Value));
                        _parentheses++;
                        EndCommand();
                        _index++;
                        break;
                    case ')':
                        _uncertain |= --_parentheses < 0;
                        EndCommand();
                        _index++;
                        break;
                    case ';':
                        EndCommand();
                        _index++;
                        break;
                    case '&' when next == '>':
                        EndWord();
                        _index += 2;
                        _index += _index < _text.Length && _text[_index] == '>' ? 1 : 0;
                        _redirect = Redirect.Target;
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
                            _uncertain |= IsHiddenSubstitution(_index + 1);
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
                    break;
                case Redirect.HereDocument or Redirect.StrippedHereDocument:
                    _pendingBodies.Add((value, _redirect == Redirect.StrippedHereDocument, !_quoted));
                    break;
                default:
                    AddWord(value);
                    break;
            }

            _redirect = Redirect.None;
            _value.Clear();
            _inWord = false;
            _expands = false;
            _globs = false;
            _quoted = false;
        }

        private void AddWord(string value)
        {
            if (_globs && !_quoted && !_expands && value == "{" && _words.TrueForAll(word => word.IsLiteral && CommandFollows.Contains(word.Value)))
            {
                // A group: the commands inside it are read as any others.
                _hasTestOrGroup = true;
                _uncertain |= _afterGroup;
                _groups++;
                if (_words.Count > 0)
                {
                    _commands.Add([.. _words]);
                    _words.Clear();
                }

                return;
            }

            if (_globs && !_quoted && !_expands && value == "}" && _words.Count == 0 && _groups > 0)
            {
                _groups--;
                _afterGroup = true;
                return;
            }

            // Only redirections and another closing brace may follow a closed group.
            _uncertain |= _afterGroup;
            bool test = value == "[" && _globs && !_expands && _words.TrueForAll(word => word.IsAssignment || (word.IsLiteral && CommandFollows.Contains(word.Value)));
            _hasTestOrGroup |= test && _words.TrueForAll(word => word.IsAssignment);
            bool assignment = _words.TrueForAll(word => word.IsAssignment) && IsAssignment(value);
            _words.Add(new Word(value, _expands, _globs && !test, assignment));
        }

        private void EndCommand()
        {
            EndWord();
            _afterGroup = false;
            if (_words.Count > 0)
            {
                _commands.Add([.. _words]);
                _words.Clear();
            }
        }

        /// <summary>From <paramref name="at"/>, text taken as written that bash evaluates when a command reads it as a variable's subscript.</summary>
        private bool IsHiddenSubstitution(int at) =>
            at < _text.Length && (_text[at] == '`' || string.CompareOrdinal(_text, at, "$(", 0, 2) == 0);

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

        private void StartRedirect()
        {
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
            string rest = _text[_index..];
            if (rest.StartsWith("<<<", StringComparison.Ordinal))
            {
                length = 3;
            }
            else if (rest.StartsWith("<<-", StringComparison.Ordinal))
            {
                length = 3;
                kind = Redirect.StrippedHereDocument;
            }
            else if (rest.StartsWith("<<", StringComparison.Ordinal))
            {
                length = 2;
                kind = Redirect.HereDocument;
            }
            else if (rest.Length > 1 && rest[1] is '>' or '&' or '|' or '<')
            {
                length = 2;
            }

            _index += length;
            _redirect = kind;

            // Where a here-document ends is not read as bash does in every case, and what it holds may be a shell's input.
            _uncertain |= kind != Redirect.Target;
        }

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
            if (expands)
            {
                Parsed body = Parse("\"" + _text[start..end].Replace("\"", "\\\"", StringComparison.Ordinal) + "\"");
                _substitutions.AddRange(body.Substitutions);
                _malformed |= body.Malformed;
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

            for (int at = _index + 1; at < close; at++)
            {
                _uncertain |= IsHiddenSubstitution(at);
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
                            _uncertain |= IsHiddenSubstitution(_index + 1);
                            _value.Append(escaped is '$' or '`' or '"' or '\\' ? escaped.ToString() : "\\" + escaped);
                        }

                        _index += 2;
                        break;
                    case '$':
                        Dollar();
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

        private void Dollar()
        {
            _inWord = true;
            _expands = true;
            char next = _index + 1 < _text.Length ? _text[_index + 1] : '\0';
            switch (next)
            {
                case '(':
                    // Doubled, it is arithmetic, which evaluates what its variables hold.
                    _uncertain |= _index + 2 < _text.Length && _text[_index + 2] == '(';
                    _index++;
                    Substitute(')');
                    break;
                case '{':
                    int close = _text.IndexOf('}', _index + 2);
                    _malformed |= close < 0;
                    _uncertain |= close < 0 || !PlainExpansion().IsMatch(_text[_index..(close + 1)]);
                    _value.Append(close < 0 ? _text[_index..] : _text[_index..(close + 1)]);
                    _index = close < 0 ? _text.Length : close + 1;
                    break;
                case '\'' or '"':
                    // $'…' and $"…": quoted text that bash transforms; never a literal, and its end may be another.
                    _uncertain = true;
                    _index++;
                    if (next == '\'')
                    {
                        SingleQuoted();
                    }
                    else
                    {
                        DoubleQuoted();
                    }

                    _expands = true;
                    break;
                default:
                    _uncertain |= next == '[';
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
                    _substitutions.Add(_text[start.._index]);
                    _uncertain |= HasUncertainEnd().IsMatch(_text[start.._index]);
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

            // Its escapes are taken off before it is read as a command, which this lexer does not do.
            _uncertain |= _text.AsSpan((_index + 1)..index).Contains('\\');
            _index = index + 1;
        }
    }
}
