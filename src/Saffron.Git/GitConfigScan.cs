using System.Text;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>What the configuration scan found (feature 0004, sections 3.2 and 3.4). Values are never logged.</summary>
/// <param name="LocalFilterDrivers">Filter drivers defined in the local or worktree scope, or a file included from them.</param>
/// <param name="CoreWorktreeSet">The repository's own configuration sets <c>core.worktree</c>.</param>
/// <param name="HooksPath">The effective <c>core.hooksPath</c>, as written; null when unset.</param>
/// <param name="HasIncludes">
/// The local or worktree scope has an <c>include.*</c> or <c>includeIf.*</c> key. A conditional include is evaluated only
/// where git runs (review, reviewer 1), so no scan from one place can see what it brings in another: refused outright.
/// </param>
public sealed record ConfigFacts(IReadOnlyList<string> LocalFilterDrivers, bool CoreWorktreeSet, string? HooksPath, bool HasIncludes = false)
{
    public const string Sha1 = "sha1";
    public const string Sha256 = "sha256";

    /// <summary>
    /// Filter drivers defined in any scope, the user's global and the system's included (feature 0005, section 3.2): a
    /// snapshot empties every one, as the second lock behind the store's <c>info/attributes</c>.
    /// </summary>
    public IReadOnlyList<string> AllFilterDrivers { get; init; } = [];

    /// <summary>The repository's <c>extensions.objectformat</c>: <c>sha1</c> (also when unset) or <c>sha256</c>; anything else as written.</summary>
    public string ObjectFormat { get; init; } = Sha1;

    /// <summary>
    /// The user's <c>core.excludesFile</c> from their global configuration or the system's (the later one wins, as git
    /// reads them), as written; null when neither sets it. Never from the repository's own scopes (feature 0005, F-4).
    /// </summary>
    public string? UserExcludesFile { get; init; }

    /// <summary>
    /// A hook is defined in configuration (git-hook(1): <c>hook.&lt;name&gt;.command</c> and <c>.event</c>), in any scope but Saffron's own
    /// command line (infosec over feature 0035, M-1). <c>core.hooksPath=/dev/null</c> does not turn such a hook off and <c>--no-verify</c>
    /// skips only some, so it is taken to run: the hooks question is asked, and a commit or push with hooks skipped is refused.
    /// </summary>
    public bool HasConfigHooks { get; init; }

    /// <summary>The <c>hook.&lt;name&gt;.command</c> values of <see cref="HasConfigHooks"/>, as written. Never logged.</summary>
    public IReadOnlyList<string> HookCommands { get; init; } = [];

    /// <summary>The same settings whole, for naming the one at fault to the user: <see cref="HookCommands"/> decides. Never logged.</summary>
    public IReadOnlyList<ConfigEntry> HookPrograms { get; init; } = [];

    /// <summary>
    /// Every filter's <c>clean</c>, <c>smudge</c> and <c>process</c> that names a program, in any scope but Saffron's own command line, with
    /// the file it came from when the scan asked for origins. Never logged.
    /// </summary>
    public IReadOnlyList<ConfigEntry> FilterPrograms { get; init; } = [];

    /// <summary>Every <c>core.sshCommand</c> and <c>core.askPass</c>, as <see cref="FilterPrograms"/>: a filter that calls a server may run them. Never logged.</summary>
    public IReadOnlyList<ConfigEntry> ServerPrograms { get; init; } = [];

    /// <summary>
    /// The keys, <c>lfs.url</c>, <c>lfs.pushurl</c>, <c>lfs.gitprotocol</c> and a remote's <c>lfsurl</c> and <c>lfspushurl</c>, that some file git reads for itself gives
    /// a value (not Saffron's command line): git-lfs takes them before the project's own <c>.lfsconfig</c>.
    /// </summary>
    public IReadOnlySet<string> LfsAddressKeys { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The repository's own scopes define one of those hooks: never so in a snapshot store, which is Saffron's (issue #48).</summary>
    public bool RepositoryHasConfigHooks { get; init; }

    /// <summary>The repository keeps its references outside its git folder (<see cref="ReferenceStorage"/>; ADR 0081, point 11): Saffron runs no other git there.</summary>
    public bool ReferencesElsewhere { get; init; }
}

/// <summary>One entry of a configuration scan: its scope, the file (or <c>command line:</c>) it came from when asked for, its key and value.</summary>
/// <param name="Origin">As git prints it with <c>--show-origin</c> (<c>file:/path</c>, <c>command line:</c>, ...); null when not asked for.</param>
/// <param name="Value">Null for a key with no value.</param>
public sealed record ConfigEntry(string Scope, string? Origin, string Key, string? Value);

/// <summary>
/// Reads the output of <c>config --list --includes --show-scope -z</c>: entries of a scope, a NUL, the key, then a
/// newline and the value (or no newline for a key with no value), then a NUL. Reading configuration runs no program.
/// </summary>
public static class GitConfigScan
{
    /// <summary>More local filter drivers than this and the repository is not supported for New worktree (section 3.2).</summary>
    public const int MostFilterDrivers = 64;

    private const string FilterPrefix = "filter.";
    private const string CoreWorktree = "core.worktree";
    private const string HooksPathKey = "core.hookspath";
    private const string ObjectFormatKey = "extensions.objectformat";
    private const string RefStorageKey = "extensions.refstorage";
    private const string IncludePrefix = "include.";
    private const string IncludeIfPrefix = "includeif.";

    private const string ExcludesFileKey = "core.excludesfile";

    private static readonly HashSet<string> RepositoryScopes = new(StringComparer.Ordinal) { "local", "worktree" };

    /// <summary>The entry is the repository's own, not the user's or the system's.</summary>
    internal static bool IsRepositorys(ConfigEntry entry) => RepositoryScopes.Contains(entry.Scope);
    private static readonly HashSet<string> UserScopes = new(StringComparer.Ordinal) { "system", "global" };

    /// <summary>How the keys end that say where git-lfs sends files; git prints section and variable in lower case.</summary>
    private static readonly string[] LfsAddressEnds = ["lfs.url", "lfs.pushurl", "lfs.gitprotocol", ".lfsurl", ".lfspushurl"];

    /// <summary>The variables of a filter driver that name a program.</summary>
    internal static readonly string[] FilterVariables = ["clean", "smudge", "process"];

    /// <summary>What a program calling a server for git runs, besides a credential helper, which Saffron's own pairs empty.</summary>
    internal static readonly HashSet<string> ServerProgramKeys = new(StringComparer.OrdinalIgnoreCase) { "core.sshcommand", "core.askpass" };

    private const string HookPrefix = "hook.";
    private const string HookCommandVariable = "command";
    private const string CommandScope = "command";

    public static ConfigFacts Parse(ReadOnlySpan<byte> output) => Parse(Entries(output, withOrigins: false));

    /// <summary>
    /// The entries of a scan's output: per entry its scope, with <paramref name="withOrigins"/> its origin (the output of
    /// <c>--show-origin</c> too), then the key, a newline and the value (or no newline for a key with no value).
    /// </summary>
    public static IReadOnlyList<ConfigEntry> Entries(ReadOnlySpan<byte> output, bool withOrigins)
    {
        string[] parts = Encoding.UTF8.GetString(output).Split('\0');
        int step = withOrigins ? 3 : 2;
        List<ConfigEntry> entries = [];
        for (int index = 0; index + step - 1 < parts.Length; index += step)
        {
            string entry = parts[index + step - 1];
            int newline = entry.IndexOf('\n', StringComparison.Ordinal);
            entries.Add(new ConfigEntry(parts[index], withOrigins ? parts[index + 1] : null, newline < 0 ? entry : entry[..newline], newline < 0 ? null : entry[(newline + 1)..]));
        }

        return entries;
    }

    /// <summary>A listing with neither scopes nor origins (<see cref="GitCommands.ConfigFile"/>): each key, and its value when it has one.</summary>
    public static IEnumerable<KeyValuePair<string, string?>> PlainEntries(byte[] output) =>
        Encoding.UTF8.GetString(output).Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry =>
        {
            int newline = entry.IndexOf('\n', StringComparison.Ordinal);
            return new KeyValuePair<string, string?>(newline < 0 ? entry : entry[..newline], newline < 0 ? null : entry[(newline + 1)..]);
        });

    public static ConfigFacts Parse(IReadOnlyList<ConfigEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        List<string> drivers = [];
        List<string> everyDriver = [];
        string objectFormat = ConfigFacts.Sha1;
        bool coreWorktree = false;
        bool includes = false;
        bool referencesElsewhere = false;
        string? hooksPath = null;
        string? excludesFile = null;
        bool configHooks = false;
        bool repositoryHooks = false;
        List<string> hookCommands = [];
        List<ConfigEntry> hookPrograms = [];
        List<ConfigEntry> filterPrograms = [];
        List<ConfigEntry> serverPrograms = [];
        HashSet<string> lfsAddresses = new(StringComparer.Ordinal);
        foreach (ConfigEntry entry in entries)
        {
            (string scope, _, string key, string? value) = entry;
            bool repository = RepositoryScopes.Contains(scope);
            if (scope != CommandScope && !string.IsNullOrEmpty(value) && LfsAddressEnds.Any(end => key.EndsWith(end, StringComparison.Ordinal)))
            {
                lfsAddresses.Add(key);
            }

            if (scope != CommandScope && !string.IsNullOrEmpty(value) && ServerProgramKeys.Contains(key))
            {
                serverPrograms.Add(entry);
            }

            if (scope != CommandScope && key.StartsWith(HookPrefix, StringComparison.OrdinalIgnoreCase))
            {
                configHooks = true;
                repositoryHooks |= repository;
                if (key[(key.LastIndexOf('.') + 1)..].Equals(HookCommandVariable, StringComparison.OrdinalIgnoreCase) && value is not null)
                {
                    hookCommands.Add(value);
                    hookPrograms.Add(entry);
                }
            }

            if (repository && (key.StartsWith(IncludePrefix, StringComparison.OrdinalIgnoreCase) || key.StartsWith(IncludeIfPrefix, StringComparison.OrdinalIgnoreCase)))
            {
                includes = true;
            }

            // Section and variable names are case-insensitive (git prints them lower case); a subsection keeps its case.
            if (key.StartsWith(FilterPrefix, StringComparison.OrdinalIgnoreCase))
            {
                int last = key.LastIndexOf('.');
                if (last > FilterPrefix.Length)
                {
                    if (scope != CommandScope && !string.IsNullOrEmpty(value) && FilterVariables.Contains(key[(last + 1)..], StringComparer.OrdinalIgnoreCase))
                    {
                        filterPrograms.Add(entry);
                    }

                    string driver = key[FilterPrefix.Length..last];
                    if (repository && !drivers.Contains(driver, StringComparer.Ordinal))
                    {
                        drivers.Add(driver);
                    }

                    if (!everyDriver.Contains(driver, StringComparer.Ordinal))
                    {
                        everyDriver.Add(driver);
                    }
                }
            }
            else if (repository && string.Equals(key, ObjectFormatKey, StringComparison.OrdinalIgnoreCase))
            {
                objectFormat = value ?? string.Empty;
            }
            else if (repository && string.Equals(key, RefStorageKey, StringComparison.OrdinalIgnoreCase))
            {
                referencesElsewhere |= !ReferenceStorage.IsInGitFolder(value);
            }
            else if (repository && string.Equals(key, CoreWorktree, StringComparison.OrdinalIgnoreCase))
            {
                coreWorktree = true;
            }
            else if (string.Equals(key, HooksPathKey, StringComparison.OrdinalIgnoreCase) && scope != CommandScope)
            {
                hooksPath = value;
            }
            else if (UserScopes.Contains(scope) && string.Equals(key, ExcludesFileKey, StringComparison.OrdinalIgnoreCase))
            {
                excludesFile = value;
            }
        }

        return new ConfigFacts(drivers, coreWorktree, hooksPath, includes)
        {
            AllFilterDrivers = everyDriver,
            ObjectFormat = objectFormat,
            UserExcludesFile = excludesFile,
            HasConfigHooks = configHooks,
            HookCommands = hookCommands,
            HookPrograms = hookPrograms,
            FilterPrograms = filterPrograms,
            ServerPrograms = serverPrograms,
            LfsAddressKeys = lfsAddresses,
            RepositoryHasConfigHooks = repositoryHooks,
            ReferencesElsewhere = referencesElsewhere,
        };
    }

    /// <summary>
    /// The hooks folder relative to the work tree, '/'-separated, when <paramref name="hooksPath"/> names a folder inside it; <c>.</c>
    /// when it names the work tree's own root (every file of it is then a hook); else null (section 5.4). A relative value is taken
    /// from the top level, as git runs hooks there, and <c>~/</c> from the user's home. Inside as written, or inside once every
    /// link on the way is followed (review of slice 5a stream A): a path through a link into the tree is inside too.
    /// </summary>
    public static string? HooksInsideTree(string? hooksPath, string topLevel)
    {
        if (HooksFolderUnknown(hooksPath, topLevel) || EffectiveHooksFolder(hooksPath, topLevel) is not string full)
        {
            return null;
        }

        string top = Path.TrimEndingDirectorySeparator(topLevel);
        if (RelativeInside(full, top) is string written)
        {
            return written;
        }

        return FolderPaths.Resolved(full) is string real && FolderPaths.Resolved(top) is string realTop ? RelativeInside(real, realTop) : null;
    }

    /// <summary>The full path of the folder <paramref name="hooksPath"/> names; null when it is unset.</summary>
    public static string? EffectiveHooksFolder(string? hooksPath, string topLevel)
    {
        if (string.IsNullOrEmpty(hooksPath))
        {
            return null;
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(GitPath.Full(hooksPath, topLevel)));
    }

    /// <summary>Git finds the hooks folder in a way <see cref="EffectiveHooksFolder"/> does not follow, so what is in it cannot be told.</summary>
    public static bool HooksFolderUnknown(string? hooksPath, string topLevel) =>
        !string.IsNullOrEmpty(hooksPath) && (GitPath.IsReadOtherwise(hooksPath) || !GitPath.IsPlain(GitPath.Full(hooksPath, topLevel)));

    private static string? RelativeInside(string full, string top)
    {
        if (string.Equals(full, top, StringComparison.Ordinal))
        {
            return WholeTree;
        }

        if (!full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        string relative = Path.TrimEndingDirectorySeparator(full[(top.Length + 1)..]);
        return relative.Length == 0 ? WholeTree : relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>What <see cref="HooksInsideTree"/> says of a hooks path that is the work tree's root.</summary>
    public const string WholeTree = ".";
}
