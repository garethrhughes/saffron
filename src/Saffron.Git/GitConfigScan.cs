using System.Text;
using Saffron.Core.Diagnostics;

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
}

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
    private const string IncludePrefix = "include.";
    private const string IncludeIfPrefix = "includeif.";

    private const string ExcludesFileKey = "core.excludesfile";

    private static readonly HashSet<string> RepositoryScopes = new(StringComparer.Ordinal) { "local", "worktree" };
    private static readonly HashSet<string> UserScopes = new(StringComparer.Ordinal) { "system", "global" };

    public static ConfigFacts Parse(ReadOnlySpan<byte> output)
    {
        string text = Encoding.UTF8.GetString(output);
        string[] parts = text.Split('\0');
        List<string> drivers = [];
        List<string> everyDriver = [];
        string objectFormat = ConfigFacts.Sha1;
        bool coreWorktree = false;
        bool includes = false;
        string? hooksPath = null;
        string? excludesFile = null;
        for (int index = 0; index + 1 < parts.Length; index += 2)
        {
            string scope = parts[index];
            string entry = parts[index + 1];
            int newline = entry.IndexOf('\n', StringComparison.Ordinal);
            string key = newline < 0 ? entry : entry[..newline];
            string? value = newline < 0 ? null : entry[(newline + 1)..];
            bool repository = RepositoryScopes.Contains(scope);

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
            else if (repository && string.Equals(key, CoreWorktree, StringComparison.OrdinalIgnoreCase))
            {
                coreWorktree = true;
            }
            else if (string.Equals(key, HooksPathKey, StringComparison.OrdinalIgnoreCase) && scope != "command")
            {
                hooksPath = value;
            }
            else if (UserScopes.Contains(scope) && string.Equals(key, ExcludesFileKey, StringComparison.OrdinalIgnoreCase))
            {
                excludesFile = value;
            }
        }

        return new ConfigFacts(drivers, coreWorktree, hooksPath, includes) { AllFilterDrivers = everyDriver, ObjectFormat = objectFormat, UserExcludesFile = excludesFile };
    }

    /// <summary>
    /// The hooks folder relative to the work tree, '/'-separated, when <paramref name="hooksPath"/> names a folder inside it; <c>.</c>
    /// when it names the work tree's own root (every file of it is then a hook); else null (section 5.4). A relative value is taken
    /// from the top level, as git runs hooks there, and <c>~/</c> from the user's home. Inside as written, or inside once every
    /// link on the way is followed (review of slice 5a stream A): a path through a link into the tree is inside too.
    /// </summary>
    public static string? HooksInsideTree(string? hooksPath, string topLevel)
    {
        if (EffectiveHooksFolder(hooksPath, topLevel) is not string full)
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

        string expanded = hooksPath == "~" || hooksPath.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), hooksPath[1..].TrimStart('/'))
            : hooksPath;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded, topLevel));
    }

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
