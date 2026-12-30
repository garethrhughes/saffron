using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// The options each git subcommand may carry, and what each takes (feature 0055, AC-6a; ADR 0030, amendment 2), a positive list per subcommand,
/// matched exactly: a shortened long option isn't on it. Every word before <c>--</c> is read. A value in a word of its own never starts with a
/// dash, so that a word that git would read as an option after all is never taken for one's value. Kept out of every table, as they run a program, write a file or use the
/// filters a repository names: <c>--ext-diff</c>, <c>--textconv</c>, <c>--filters</c>, <c>--output</c>, <c>-O</c> and <c>--open-files-in-pager</c>,
/// <c>--show-signature</c>, <c>--exec</c>, and the hunk-by-hunk and editor forms.
/// <para>
/// <c>GitOptionTablesTests</c> asks the installed git of every option here that it exists and takes what is said.
/// </para>
/// </summary>
internal static partial class GitOptions
{
    /// <summary>It lists branches only with no word of its own: given one, it makes that branch, whatever <c>--sort</c> or <c>--format</c> say.</summary>
    private const string Branch = "branch";

    /// <summary>What a diff may be asked to show, for every subcommand that makes one.</summary>
    private static readonly string[] DiffNone =
    [
        "--patch", "--no-patch", "--raw", "--shortstat", "--numstat", "--summary", "--name-only", "--name-status", "--full-index", "--check", "--quiet",
        "--exit-code", "--minimal", "--histogram", "--function-context", "--no-renames", "--compact-summary", "--ignore-all-space", "--ignore-space-change", "--ignore-space-at-eol",
        "--ignore-blank-lines", "--no-color", "--no-ext-diff", "--no-textconv",
    ];

    private static readonly string[] DiffOptional = ["--stat", "--unified", "--abbrev", "--color", "--color-words", "--word-diff", "--find-renames"];

    private static readonly string[] DiffRequired = ["--diff-filter"];

    /// <summary>Which commits, for every subcommand that walks them.</summary>
    private static readonly string[] WalkNone =
    [
        "--all", "--reverse", "--first-parent", "--no-merges", "--merges", "--regexp-ignore-case", "--extended-regexp", "--fixed-strings", "--ancestry-path",
        "--left-right", "--cherry-pick", "--boundary", "--topo-order", "--date-order",
    ];

    private static readonly string[] WalkOptional = ["--branches", "--tags", "--remotes"];

    private static readonly string[] WalkRequired = ["--max-count", "--skip", "--author", "--committer", "--since", "--after", "--until", "--before", "--grep"];

    /// <summary>How a commit is written.</summary>
    private static readonly string[] CommitNone = ["--oneline", "--graph", "--abbrev-commit", "--relative-date"];

    private static readonly string[] CommitOptional = ["--pretty"];

    private static readonly string[] CommitAttached = ["--format"];

    private static readonly ProgramOptions Log = Table(
        "abpsuwzrqiEFWR", required: "nSGLlI", optional: "UM",
        none: [.. DiffNone, .. WalkNone, .. CommitNone, "--no-decorate", "--source", "--follow", "--stdin"],
        withValue: [.. DiffRequired, .. WalkRequired, "--date"],
        withOptional: [.. DiffOptional, .. WalkOptional, .. CommitOptional, "--decorate"],
        attached: CommitAttached,
        numeric: true);

    private static readonly ProgramOptions DiffPlumbing = Table(
        "abpsuzr", required: "SlI", optional: "U", none: [.. DiffNone, "--stdin"], withValue: DiffRequired, withOptional: [.. DiffOptional, .. CommitOptional],
        attached: CommitAttached);

    private static readonly ProgramOptions Blame = Table(
        "bspnelw", required: "L", none: ["--first-parent", "--porcelain", "--minimal"], withValue: ["--date", "--since"], withOptional: ["--abbrev"]);

    private static readonly Dictionary<string, ProgramOptions> Tables = new(StringComparer.Ordinal)
    {
        ["add"] = Table("nuv", none: ["--all", "--dry-run"]),
        ["annotate"] = Blame,
        ["apply"] = Table("qvzR", required: "p", none: ["--reverse", "--stat", "--numstat", "--summary", "--check", "--cached", "--ignore-space-change"]),
        ["blame"] = Blame,
        [Branch] = Table(
            "arlv", none: ["--all", "--remotes", "--list"], withValue: ["--contains", "--no-contains", "--merged", "--no-merged", "--sort", "--format"]),
        ["cat-file"] = Table("epst"),
        ["check-attr"] = Table("az", none: ["--all", "--cached", "--stdin"], withValue: ["--source"]),
        ["check-ignore"] = Table("nqvz", none: ["--quiet", "--stdin", "--no-index"]),
        ["check-mailmap"] = Table(string.Empty, none: ["--stdin"]),
        ["check-ref-format"] = Table(string.Empty, none: ["--branch"]),
        ["checkout"] = Table("q", none: ["--quiet", "--detach"]),
        ["cherry"] = Table("v", withOptional: ["--abbrev"]),
        ["clean"] = Table("nq", required: "e", none: ["--quiet", "--dry-run"]),
        ["count-objects"] = Table("vH"),
        ["describe"] = Table(string.Empty, none: ["--all", "--tags", "--long", "--always", "--contains", "--first-parent"], withOptional: ["--abbrev"]),
        ["diff"] = Table(
            "abpsuwzrqWR", required: "SGlI", optional: "UM",
            none: [.. DiffNone, "--cached", "--staged", "--no-index"], withValue: DiffRequired, withOptional: DiffOptional, numeric: true),
        ["diff-files"] = DiffPlumbing,
        ["diff-index"] = Table(
            "abpsuzr", required: "SlI", optional: "U", none: [.. DiffNone, "--cached"], withValue: DiffRequired, withOptional: DiffOptional),
        ["diff-tree"] = DiffPlumbing,
        ["for-each-ref"] = Table(
            "sp", none: ["--ignore-case", "--no-color", "--stdin"],
            withValue: ["--count", "--format", "--sort", "--points-at", "--contains", "--merged", "--no-merged"], withOptional: ["--color"]),
        ["fsck"] = Table("v", none: ["--tags"]),
        ["grep"] = Table(
            "EFHILPWachilnopqrvz", required: "eABC",
            none:
            [
                "--cached", "--untracked", "--no-index", "--exclude-standard", "--quiet", "--line-number", "--ignore-case", "--word-regexp", "--extended-regexp",
                "--fixed-strings", "--files-with-matches", "--name-only", "--full-name", "--count", "--function-context", "--no-color", "--no-textconv",
            ],
            withValue: ["--max-count"], withOptional: ["--color"], numeric: true),
        ["log"] = Log,
        ["ls-files"] = Table(
            "cdsimotuvz",
            none: ["--cached", "--stage", "--deleted", "--modified", "--others", "--ignored", "--exclude-standard", "--error-unmatch", "--full-name"],
            withValue: ["--format"], withOptional: ["--abbrev"]),
        ["ls-tree"] = Table("lrz", none: ["--long", "--name-only", "--name-status", "--full-name"], withValue: ["--format"], withOptional: ["--abbrev"]),
        ["merge-base"] = Table("a", none: ["--all", "--is-ancestor"]),
        ["mv"] = Table("nv", none: ["--dry-run"]),
        ["name-rev"] = Table(string.Empty, none: ["--all", "--always", "--name-only", "--tags"]),
        ["range-diff"] = Table("abpsuz", required: "SlI", optional: "U", none: DiffNone, withValue: DiffRequired, withOptional: DiffOptional),
        ["restore"] = Table("qS", required: "s", none: ["--quiet", "--staged"], withValue: ["--source"]),
        ["rev-list"] = Table(
            "iEFz", required: "n", none: [.. WalkNone, .. CommitNone, "--quiet", "--count", "--stdin"], withValue: [.. WalkRequired, "--date"],
            withOptional: [.. WalkOptional, .. CommitOptional, "--abbrev"], attached: CommitAttached, numeric: true),
        ["rev-parse"] = Table(
            "q",
            none:
            [
                "--all", "--quiet", "--verify", "--symbolic-full-name", "--show-toplevel", "--show-prefix", "--show-cdup", "--git-dir", "--git-common-dir",
                "--is-inside-work-tree", "--is-bare-repository",
            ],
            withOptional: ["--short", "--abbrev-ref", "--tags", "--remotes"], attached: ["--path-format"]),
        ["rm"] = Table("nqr", none: ["--quiet", "--cached", "--dry-run"]),
        ["shortlog"] = Table(
            "ens", none: ["--all", "--no-merges", "--merges", "--first-parent"], withValue: ["--since", "--after", "--until", "--before", "--author", "--grep", "--max-count"],
            withOptional: ["--tags", "--remotes"], attached: CommitAttached),
        ["show"] = Log,
        ["show-branch"] = Table("ar", none: ["--all", "--remotes", "--list", "--topo-order", "--date-order", "--no-color"], withOptional: ["--color"]),
        ["show-ref"] = Table("qs", none: ["--quiet", "--tags", "--heads", "--verify"], withOptional: ["--abbrev"]),
        ["status"] = Table("bsvz", optional: "u", none: ["--short", "--branch", "--long", "--show-stash"], withOptional: ["--porcelain", "--untracked-files", "--ignored"]),
        ["switch"] = Table("q", none: ["--quiet", "--detach"]),
        ["var"] = Table("l"),
        ["version"] = Table(string.Empty),
        ["whatchanged"] = Log,
    };

    /// <summary>The subcommands with a table.</summary>
    public static IReadOnlyCollection<string> Subcommands => Tables.Keys;

    /// <summary>What <paramref name="subcommand"/>'s table says each option takes, each with its dashes, for the test that asks git the same.</summary>
    public static IEnumerable<(string Option, Arity Takes)> Of(string subcommand)
    {
        ProgramOptions table = Tables[subcommand];
        return [.. table.Short.Select(option => ("-" + option.Key, option.Value)), .. table.Long.Select(option => (option.Key, option.Value)), .. table.Numeric ? [("-3", Arity.None)] : (ReadOnlySpan<(string, Arity)>)[]];
    }

    /// <summary>Whether <paramref name="words"/>, the subcommand's own up to any <c>--</c>, each as git receives it, are operands and options of its table.</summary>
    public static bool Accepts(string subcommand, IReadOnlyList<string> words)
    {
        if (!Tables.TryGetValue(subcommand, out ProgramOptions? table) || words.Any(word => AsksForASignature(subcommand, word)))
        {
            return false;
        }

        // A value written as a word of its own is the very word given; one in its option's word is a new one.
        List<ShellWord> arguments = [.. words.Select(word => new ShellWord(word, HasGlob: false, Quoted: false))];
        bool misread = false;
        return table.Operands(arguments, given: Given) is { } operands && !misread && (subcommand != Branch || operands.Count == 0);

        void Given(string option, ShellWord? value)
        {
            misread |= value is { Text: ['-', ..] } && arguments.Exists(word => ReferenceEquals(word, value));
            misread |= subcommand == "grep" && option is "-A" or "-B" or "-C" && value?.Text.All(char.IsAsciiDigit) != true;
        }
    }

    /// <summary>
    /// A format that asks whether a commit is signed (<c>%G?</c>, <c>%+GS</c>) runs the program that checks it, wherever in the word it stands; so does
    /// <c>for-each-ref</c>'s and <c>branch</c>'s <c>signature</c>, as a field or to sort by.
    /// </summary>
    private static bool AsksForASignature(string subcommand, string word) =>
        SignatureInFormat().IsMatch(word) || (subcommand is "for-each-ref" or Branch && word.Contains("signature", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("%[-+ ]?G", RegexOptions.CultureInvariant)]
    private static partial Regex SignatureInFormat();

    private static ProgramOptions Table(
        string shorts, string required = "", string optional = "", string[]? none = null, string[]? withValue = null, string[]? withOptional = null, string[]? attached = null,
        bool numeric = false)
    {
        Dictionary<char, Arity> letters = [];
        Add(letters, shorts, Arity.None);
        Add(letters, required, Arity.Required);
        Add(letters, optional, Arity.Optional);
        Dictionary<string, Arity> names = new(StringComparer.Ordinal);
        Add(names, none ?? [], Arity.None);
        Add(names, withValue ?? [], Arity.Required);
        Add(names, withOptional ?? [], Arity.Optional);
        Add(names, attached ?? [], Arity.Attached);
        return new ProgramOptions(GlobSafe: false, letters, names, Numeric: numeric);
    }

    private static void Add<T>(Dictionary<T, Arity> table, IEnumerable<T> options, Arity takes)
        where T : notnull
    {
        foreach (T option in options)
        {
            table.Add(option, takes);
        }
    }
}
