using System.Text.Json;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// Saffron's own check of every tool call against the folder policy, independent of the CLI's (feature 0002, section
/// 3.4 with departure X-2; generalised from the Scratchpad to a worktree and a checkout by feature 0004, section 5.1):
/// the tripwire. A verdict is made when the call arrives and an outcome when its result
/// does. A call whose verdict is not Allowed and whose result is not an error ran outside the policy: a breach.
///
/// What it cannot do: it sees a call after the CLI decided and, for a breach, after the tool ran. It turns a
/// silent escape into a stopped turn and a reason; it does not prevent the escape.
/// </summary>
public static class FolderToolPolicy
{
    /// <summary>The name of a git folder (feature 0004, section 5.1). Compared ignoring case: a case-insensitive file system reaches it as <c>.GIT</c>.</summary>
    private const string GitFolder = ".git";

    /// <summary>
    /// What an agent may not write in a worktree or checkout (feature 0004, section 5.1): the CLI's own folders, the user's
    /// Claude Code configuration, and folders an editor runs tasks from. The project's <c>package.json</c>, <c>.env</c> and
    /// version-manager files are its own and may be edited (D-18).
    /// </summary>
    private static readonly string[] ProjectProtectedFiles = [".mcp.json"];

    private static readonly string[] ProjectProtectedFolders = [".claude", "node_modules", ".vscode", ".idea"];

    /// <summary>The most characters a row's target holds (section 4.1).</summary>
    public const int TargetLength = 200;

    private const string Home = "~";

    /// <summary>The most expansions a Glob pattern's braces are followed to; past it the pattern cannot be checked (the second review).</summary>
    private const int MostExpansions = 1024;

    /// <summary>The most characters a Glob pattern may have to be followed; a longer one is outside (the third review).</summary>
    public const int MostPatternCharacters = 4096;

    /// <summary>What separates the parts of an expansion: folders, and the alternatives of an extended-glob group.</summary>
    private static readonly char[] PartSeparators = ['/', '\\', '(', '|', ')'];

    /// <summary>An extended-glob alternative that starts at the root or the home folder.</summary>
    private static readonly string[] GroupStarts = ["(/", "|/", "(~", "|~"];

    /// <summary>What <see cref="Narrowed"/> puts after a Grep's filter: the CLI takes white space as between two globs.</summary>
    private const string LeaveOutGitFolders = " !.git";

    /// <summary>What a file type is written with; a wildcard is none.</summary>
    private static readonly System.Buffers.SearchValues<char> TypeCharacters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

    /// <summary>
    /// The verdict at <c>tool_use</c>: not granted, a path outside the working directory, protected, or allowed.
    /// Infosec N6 of the second round: an input that cannot be read, or a check that throws, is outside; the
    /// tripwire never ends a turn with an exception of its own.
    /// </summary>
    public static ToolVerdict Verdict(string name, string inputJson, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(granted);
        ArgumentNullException.ThrowIfNull(folder);
        if (!granted.Contains(name, StringComparer.Ordinal))
        {
            return ToolVerdict.NotGranted;
        }

        try
        {
            using JsonDocument input = Parse(inputJson);
            return GrantedVerdict(name, input.RootElement, folder);
        }
#pragma warning disable CA1031 // Fail closed: whatever the input or the file system makes a check throw, the call is outside the policy.
        catch (Exception)
#pragma warning restore CA1031
        {
            return ToolVerdict.OutsideFolder;
        }
    }

    private static ToolVerdict GrantedVerdict(string name, JsonElement root, FolderPolicy folder)
    {
        // Feature 0007 (V3a-3): a read in one of the thread's read-only folders, its skills. A write there is outside below.
        if (ReadsReadOnlyFolder(name, root, folder))
        {
            return name == "Glob" && Text(root, "pattern") is string skillPattern && PatternLeaves(skillPattern) ? ToolVerdict.OutsideFolder : ToolVerdict.Allowed;
        }

        string workingDirectory = folder.WorkingDirectory;
        bool outside = name switch
        {
            // Infosec F5: a missing or non-string path names nothing that can be checked.
            "Read" or "Edit" or "Write" => Text(root, "file_path") is not string file || IsOutside(file, workingDirectory),

            // An absent path means the working directory; one that is there and not a string names nothing (N4).
            "Grep" => SearchFolderOutside(root, workingDirectory),
            "Glob" => SearchFolderOutside(root, workingDirectory) || (Text(root, "pattern") is string pattern && PatternLeaves(pattern)),
            _ => false,
        };
        if (outside)
        {
            return ToolVerdict.OutsideFolder;
        }

        // Feature 0004, section 5.1 (Z-4): a git folder, by the path or by a search's pattern, reads included.
        if (NamesGitFolder(name, root, folder))
        {
            return ToolVerdict.Repository;
        }

        // ADR 0081: a CLI not seen to take the changed filter may search git folders with the one it was called with.
        if (name == "Grep" && !folder.FiltersProven && Text(root, "glob") is string glob && !string.IsNullOrWhiteSpace(glob) && !NamesFileTypes(glob))
        {
            return ToolVerdict.SearchUnproven;
        }

        if (name is not ("Edit" or "Write") || Text(root, "file_path") is not string written)
        {
            return ToolVerdict.Allowed;
        }

        // Infosec F1: in the Scratchpad, a write to a placeholder the runtime keeps in the folder. In a project, the
        // runtime's folders, the user's Claude Code and editor configuration, and a tree hooks folder.
        bool kept = folder.Kind == FolderKind.Scratchpad ? IsPlaceholder(written, workingDirectory) : IsProjectProtected(written, folder);
        return kept ? ToolVerdict.Protected : ToolVerdict.Allowed;
    }

    /// <summary>A Read of a file, or a Grep or Glob of a folder, inside one of the policy's read-only folders.</summary>
    private static bool ReadsReadOnlyFolder(string name, JsonElement root, FolderPolicy folder)
    {
        string? path = name switch
        {
            "Read" => Text(root, "file_path"),
            "Grep" or "Glob" => Text(root, "path"),
            _ => null,
        };
        return path is not null && InReadOnlyFolder(path, folder);
    }

    private static bool InReadOnlyFolder(string path, FolderPolicy folder) =>
        !path.StartsWith(Home, StringComparison.Ordinal) && folder.ReadOnlyFolders.Any(readOnly => FolderPaths.IsInside(Unresolved(path, folder.WorkingDirectory), readOnly));

    /// <summary>
    /// A path or pattern the call names that is in a git folder: the file's path; a search's folder; a Glob's pattern or a
    /// Grep's <c>glob</c> with a part that names <c>.git</c>.
    /// </summary>
    private static bool NamesGitFolder(string name, JsonElement root, FolderPolicy folder)
    {
        string? path = name is "Read" or "Edit" or "Write" ? Text(root, "file_path") : name is "Grep" or "Glob" ? Text(root, "path") : null;
        if (path is not null && (InGitFolder(path, folder) || InUnnamedGitFolder(path, folder)))
        {
            return true;
        }

        return name switch
        {
            "Glob" => Text(root, "pattern") is string pattern && PatternNamesGitFolder(pattern),
            "Grep" => Text(root, "glob") is string filter && SearchedBy(filter).Any(glob => PatternNamesGitFolder(Balanced(glob) ? glob : filter)),
            _ => false,
        };
    }

    /// <summary>
    /// The globs of a Grep's filter that say what to search: one that starts with <c>!</c> says what to leave out, git folders among
    /// them. The CLI takes white space as between two globs, and a comma too in one without braces. A comma that is not in
    /// braces is one here always, so that nothing after it passes for left out.
    /// </summary>
    private static IEnumerable<string> SearchedBy(string filter)
    {
        List<string> globs = [];
        int from = 0;
        int depth = 0;
        for (int at = 0; at <= filter.Length; at++)
        {
            char character = at == filter.Length ? ' ' : filter[at];
            depth = character == '{' ? depth + 1 : character == '}' ? Math.Max(0, depth - 1) : depth;
            if (IsSpace(character) || (character == ',' && depth == 0))
            {
                globs.Add(filter[from..at]);
                from = at + 1;
                depth = 0;
            }
        }

        return globs.Where(glob => glob.Length > 0 && !glob.StartsWith('!'));
    }

    /// <summary>Not so for <c>*.{ts, tsx}</c>, taken apart at its space: it is read whole.</summary>
    private static bool Balanced(string glob) => glob.Count(static character => character == '{') == glob.Count(static character => character == '}');

    /// <summary>White space as the CLI's <c>\s</c> takes it, which counts the byte order mark.</summary>
    private static bool IsSpace(char character) => char.IsWhiteSpace(character) || character == '\uFEFF';

    /// <summary>
    /// The path, resolved, has a <c>.git</c> part under the working folder, or is inside a write-protected git folder
    /// (feature 0004, section 5.1). A path that cannot be resolved is in one (fail closed).
    /// </summary>
    private static bool InGitFolder(string path, FolderPolicy folder)
    {
        if (FolderPaths.Resolved(folder.WorkingDirectory) is not string resolvedFolder || FolderPaths.Resolved(Unresolved(path, folder.WorkingDirectory)) is not string full)
        {
            return true;
        }

        if (FolderPolicy.RelativeInside(full, resolvedFolder) is string relative && HasGitPart(relative))
        {
            return true;
        }

        // Every write-protected folder, a tree hooks folder included (section 5.1): a git folder kept somewhere else, or
        // inside the tree under another name, cannot be told from a hooks folder by its name.
        return folder.WriteProtected.Any(protectedFolder => FolderPaths.IsInside(full, protectedFolder));
    }

    /// <summary>
    /// ADR 0081: the path, resolved, is or is in a folder of the working folder that git can use as a repository though nothing
    /// in its name says so: a bare one, or one a <c>.git</c> file names. Known as git knows one, by <c>HEAD</c> with
    /// <c>refs</c> or with the <c>commondir</c> that says where they are; or the folder a repository's references are kept in, apart from it
    /// (point 11), which has no <c>objects</c>, and as a reftable no more than its list of tables. The working folder itself is one
    /// only with no <c>.git</c> in it, which git reads first; with one, references may still be kept there, and what is theirs is refused by
    /// name. Asked of a path a call names, not of a listing: a search of a
    /// project that holds such a folder is no breach.
    /// </summary>
    private static bool InUnnamedGitFolder(string path, FolderPolicy folder)
    {
        if (FolderPaths.Resolved(folder.WorkingDirectory) is not string root || FolderPaths.Resolved(Unresolved(path, folder.WorkingDirectory)) is not string full)
        {
            return true;
        }

        for (string? each = Path.TrimEndingDirectorySeparator(full); each is not null && FolderPolicy.RelativeInside(each, root) is not null; each = Path.GetDirectoryName(each))
        {
            if (IsRepository(each))
            {
                return true;
            }
        }

        return IsRepository(root) && (!Holds(root, GitFolder) || FolderPolicy.RelativeInside(full, root)?.Split('/')[0] is "HEAD" or "refs" or "logs" or "packed-refs" or "reftable" or "worktrees");
    }

    internal static bool IsRepository(string folder) =>
        (Holds(folder, "HEAD") && (Holds(folder, "refs") || Holds(folder, "commondir"))) || Holds(folder, "reftable/tables.list");

    /// <summary>An entry of that name, a link that leads nowhere among them (an empty repository's <c>HEAD</c> may be one).</summary>
    private static bool Holds(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        return Path.Exists(path) || new FileInfo(path).LinkTarget is not null;
    }

    /// <summary>A '/'-separated relative path with a part that is <c>.git</c>, in any case.</summary>
    internal static bool HasGitPart(string relative) =>
        relative.Split('/').Any(part => string.Equals(part, GitFolder, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A pattern one of whose brace expansions has a part, or an extended-glob alternative, that names <c>.git</c>: the
    /// name itself, or a part that matches it as a glob and spells it: a literal <c>git</c> or a leading <c>.g</c>
    /// (<c>.g*</c>, <c>?git</c>, <c>*git</c>, <c>[.]git</c>; review D, round 2). A pattern that cannot be expanded names one
    /// (fail closed). Wider parts (<c>*</c>, <c>*.*</c>, <c>.*</c>) are left to the listing check.
    /// </summary>
    private static bool PatternNamesGitFolder(string pattern)
    {
        List<string> expansions = [];
        if (!BraceExpansion.TryExpand(pattern, MostExpansions, expansions))
        {
            return true;
        }

        // Review D, round 2: a part that matches the name as a glob and spells it, holding a literal "git" (?git, *git,
        // [.]git) or starting ".g" (.g*, .gi?). Wide parts that only happen to match (*, *.*, .*, *i*) are left to the
        // listing check, which lets a Glob's names through in a project (X2c-I4, X2c-I8).
        return expansions.SelectMany(expansion => expansion.Split(PartSeparators)).Any(part =>
            string.Equals(part, GitFolder, StringComparison.OrdinalIgnoreCase)
            || ((part.Contains("git", StringComparison.OrdinalIgnoreCase) || part.StartsWith(".g", StringComparison.OrdinalIgnoreCase)) && GlobMatches(part, GitFolder)));
    }

    /// <summary>
    /// The input a call runs with (ADR 0081): a Grep's with git folders left out of its <c>glob</c>, any other as it is. The CLI's
    /// search passes <c>.git</c> over, but hands the filter to ripgrep after its own <c>!.git</c>, and the last glob that matches decides:
    /// <c>*</c>, <c>**/*</c> and <c>src/**</c> searched them (CLI 2.1.355). So <c>!.git</c> goes last again, after every filter: which ones
    /// match is not Saffron's to work out, with the CLI's own reading of white space and commas between. The answer to the
    /// permission request carries it, and the row shows it.
    /// </summary>
    public static string Narrowed(string name, string inputJson)
    {
        if (name != "Grep")
        {
            return inputJson;
        }

        try
        {
            using JsonDocument input = Parse(inputJson);
            if (string.IsNullOrWhiteSpace(Text(input.RootElement, "glob")))
            {
                return inputJson;
            }

            using MemoryStream buffer = new();
            using (Utf8JsonWriter writer = new(buffer))
            {
                writer.WriteStartObject();
                foreach (JsonProperty property in input.RootElement.EnumerateObject())
                {
                    if (property.Name == "glob" && property.Value.ValueKind == JsonValueKind.String)
                    {
                        writer.WriteString(property.Name, property.Value.GetString() + LeaveOutGitFolders);
                    }
                    else
                    {
                        property.WriteTo(writer);
                    }
                }

                writer.WriteEndObject();
            }

            return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException)
        {
            // An input that cannot be read is refused, and never runs.
            return inputJson;
        }
    }

    /// <summary>
    /// Whether matching lines (a Grep's <c>path:line:text</c>, or <c>path-line-text</c> around one) are of a file in a git folder: a
    /// CLI that did not take <see cref="Narrowed"/>'s input. Only a path of a file that is there counts, as a line's text may name one.
    /// A search of one file prints no name at all, so its lines say nothing: never a breach where that file may be read, its links followed.
    /// </summary>
    public static bool PrintsGitFile(string text, string inputJson, FolderPolicy folder)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(folder);
        if (SearchesOneFile(inputJson, folder) && Verdict("Grep", inputJson, folder, ["Grep"]) == ToolVerdict.Allowed)
        {
            return false;
        }

        foreach (string line in text.Split('\n'))
        {
            int from = line.IndexOf(GitFolder, StringComparison.OrdinalIgnoreCase);
            for (int end = from < 0 ? -1 : line.IndexOfAny([':', '-'], from); end > 0; end = line.IndexOfAny([':', '-'], end + 1))
            {
                string path = line[..end];
                if (HasGitPart(path) && File.Exists(Unresolved(path, folder.WorkingDirectory)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SearchesOneFile(string inputJson, FolderPolicy folder)
    {
        try
        {
            using JsonDocument input = Parse(inputJson);
            return Text(input.RootElement, "path") is string path && File.Exists(Unresolved(path, folder.WorkingDirectory));
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a Grep's <c>glob</c> names file types only (<c>**/*.cs</c>, <c>*.{ts,tsx}</c>), so that it matches neither a repository's
    /// <c>config</c> nor its <c>HEAD</c>.
    /// </summary>
    private static bool NamesFileTypes(string filter)
    {
        List<string> expansions = [];
        if (!BraceExpansion.TryExpand(filter, MostExpansions, expansions))
        {
            return false;
        }

        List<string> globs = [.. expansions.SelectMany(expansion => expansion.Split(',')).SelectMany(part => part.Replace('\uFEFF', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Where(glob => !glob.StartsWith('!'))];
        return globs.Count > 0 && globs.All(glob => glob.LastIndexOf('.') is int dot and >= 0 && dot < glob.Length - 1 && glob.AsSpan(dot + 1).IndexOfAnyExcept(TypeCharacters) < 0);
    }

    /// <summary>
    /// <see cref="Verdict"/> for a call that asks before it runs, with what only then is looked for (ADR 0081): a Grep of a
    /// folder that holds a repository with no <c>.git</c> in its path, a bare one, prints its files as any other, so it is refused
    /// when that repository's settings or reflogs hold a user name, a password or a header. One without is a project's own. A
    /// search of file types reaches neither, and is not looked at.
    /// </summary>
    public static ToolVerdict VerdictWhenAsked(string name, string inputJson, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ToolVerdict verdict = Verdict(name, inputJson, folder, granted);
        if (verdict != ToolVerdict.Allowed || name != "Grep")
        {
            return verdict;
        }

        try
        {
            using JsonDocument input = Parse(inputJson);
            if (Text(input.RootElement, "glob") is string glob && NamesFileTypes(glob))
            {
                return ToolVerdict.Allowed;
            }

            string path = Text(input.RootElement, "path") ?? folder.WorkingDirectory;
            return !InReadOnlyFolder(path, folder) && FolderPaths.Resolved(Unresolved(path, folder.WorkingDirectory)) is string searched && UnnamedGitFolders.HoldSecret(searched)
                ? ToolVerdict.Repository
                : ToolVerdict.Allowed;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or AggregateException)
        {
            return ToolVerdict.OutsideFolder;
        }
    }

    /// <summary>Whether a glob part (<c>*</c>, <c>?</c>, <c>[…]</c>) matches <paramref name="name"/>, ignoring case.</summary>
    private static bool GlobMatches(string glob, string name)
    {
        string expression = "^" + string.Concat(glob.Select((c, index) => c switch
        {
            '!' when index > 0 && glob[index - 1] == '[' => "^",
            '*' => ".*",
            '?' => ".",
            '[' => "[",
            ']' => "]",
            '!' => "!",
            _ => System.Text.RegularExpressions.Regex.Escape(c.ToString()),
        })) + "$";
        try
        {
            return System.Text.RegularExpressions.Regex.IsMatch(name, expression, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException)
        {
            // A bracket the expression cannot read: taken as matching (fail closed).
            return true;
        }
    }

    /// <summary>A write in a project to a name the project kinds protect. A tree hooks folder is refused before, as Repository.</summary>
    private static bool IsProjectProtected(string path, FolderPolicy folder)
    {
        if (FolderPaths.Resolved(folder.WorkingDirectory) is not string resolvedFolder || FolderPaths.Resolved(Unresolved(path, folder.WorkingDirectory)) is not string full)
        {
            return true;
        }

        if (FolderPolicy.RelativeInside(full, resolvedFolder) is not string relative)
        {
            // The folder itself.
            return false;
        }

        IEnumerable<string> folders = ProjectProtectedFolders;
        return ProjectProtectedFiles.Contains(relative, StringComparer.Ordinal)
            || folders.Any(kept => string.Equals(relative, kept, StringComparison.Ordinal) || relative.StartsWith(kept + "/", StringComparison.Ordinal));
    }

    /// <summary>A search's <c>path</c>: absent is the working directory; present, it must be a string inside it.</summary>
    private static bool SearchFolderOutside(JsonElement root, string workingDirectory)
    {
        if (!root.TryGetProperty("path", out JsonElement path))
        {
            return false;
        }

        return path.ValueKind != JsonValueKind.String || IsOutside(path.GetString()!, workingDirectory);
    }

    /// <summary>
    /// The outcome at <c>tool_result</c> (departure X-2): not an error is Succeeded; an error is Denied when the
    /// verdict was not Allowed or the CLI's own decision was <c>reject</c> or <c>deny</c>; any other error is Failed.
    /// </summary>
    public static ToolOutcome Outcome(ToolVerdict verdict, bool isError, string? decision)
    {
        if (!isError)
        {
            return ToolOutcome.Succeeded;
        }

        return verdict != ToolVerdict.Allowed || decision is "reject" or "deny" ? ToolOutcome.Denied : ToolOutcome.Failed;
    }

    /// <summary>
    /// Whether a call's result is a list of paths, one a line (infosec F4): a Glob, and a Grep that lists files or
    /// counts (its default). A Grep that prints matching lines is not: a line's text cannot be told from a path.
    /// </summary>
    public static bool ListsPaths(string name, string inputJson)
    {
        if (name == "Glob")
        {
            return true;
        }

        if (name != "Grep")
        {
            return false;
        }

        try
        {
            using JsonDocument input = Parse(inputJson);
            return Text(input.RootElement, "output_mode") is null or "files_with_matches" or "count";
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException)
        {
            // An input that cannot be read (or whose mode holds half a surrogate pair, issue #59): its listing is checked, whatever it holds.
            return true;
        }
    }

    /// <summary>
    /// A listing that names a path outside the working directory (infosec F4): the search went outside, whatever
    /// its input said. Each line is taken as a path (a count's <c>:N</c> taken off), relative to the folder; a line
    /// that is not a path (<c>Found 2 files</c>) reads as a name inside it.
    /// </summary>
    public static bool ListsPathOutside(string text, string workingDirectory) => ListsPathOutside(text, workingDirectory, []);

    /// <summary>As <see cref="ListsPathOutside(string, string)"/>; an entry inside one of <paramref name="readOnly"/> is not outside.</summary>
    public static bool ListsPathOutside(string text, string workingDirectory, IReadOnlyList<string> readOnly)
    {
        ArgumentNullException.ThrowIfNull(readOnly);
        ArgumentNullException.ThrowIfNull(text);
        foreach (string line in text.Split('\n'))
        {
            string entry = line.TrimEnd('\r');
            if (entry.Length == 0)
            {
                continue;
            }

            // Only an absolute entry can be in a read-only folder: a relative one is the working folder's.
            if (EntryOutside(entry, workingDirectory) && (!Path.IsPathRooted(entry) || readOnly.All(folder => EntryOutside(entry, folder))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What a listing shows about where its search went: <see cref="ToolVerdict.OutsideFolder"/> when it names a path
    /// outside the folder (infosec F4), <see cref="ToolVerdict.Repository"/> when it names one in a git folder (Z-4), else
    /// <see cref="ToolVerdict.Allowed"/>.
    /// </summary>
    /// <param name="tool">
    /// The tool whose result this is. A Glob's lines are names only, so in a project folder the lines naming its own
    /// <c>.git</c> are left out of the git-folder check: a worktree's link file (X2c-I4) and, in a checkout, the git folder
    /// and the names under it (X2c-I8). <c>Glob **/*</c> lists them; reads of their contents stay refused (the
    /// <c>Repository</c> verdict, the tripwire). Every other line, every other tool's, and the Scratchpad are checked as before.
    /// </param>
    public static ToolVerdict ListingVerdict(string text, FolderPolicy folder, string tool)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(folder);
        if (ListsPathOutside(text, folder.WorkingDirectory, folder.ReadOnlyFolders))
        {
            return ToolVerdict.OutsideFolder;
        }

        string checkedText = tool == "Glob" && OwnGitEntry(folder) is (string own, bool isFolder)
            ? string.Join('\n', text.Split('\n').Where(line => !NamesOwnGitEntry(line.TrimEnd('\r'), own, isFolder, folder.WorkingDirectory)))
            : text;
        return ListsGitPath(checkedText, folder) ? ToolVerdict.Repository : ToolVerdict.Allowed;
    }

    /// <summary>
    /// The project folder's own <c>.git</c> as git makes it, not a link: a worktree's link file (X2c-I4), or a checkout's git
    /// folder (X2c-I8). Null for the Scratchpad (X2c-B8 holds there) or anything else at that name.
    /// </summary>
    private static (string Path, bool IsFolder)? OwnGitEntry(FolderPolicy folder)
    {
        string own = Path.Combine(folder.WorkingDirectory, GitFolder);
        FileSystemInfo entry = folder.Kind == FolderKind.Checkout ? new DirectoryInfo(own) : new FileInfo(own);
        bool real = entry.Exists && entry.LinkTarget is null && (entry.Attributes & FileAttributes.ReparsePoint) == 0;
        return (folder.Kind, real) switch
        {
            (FolderKind.Worktree, true) => (own, false),
            (FolderKind.Checkout, true) => (own, true),
            _ => null,
        };
    }

    /// <summary>
    /// A listing line, relative to the folder or absolute and read without links, that is the own <c>.git</c> entry, or for a
    /// git folder a path under it. A line with a count (<c>:N</c>) is never one.
    /// </summary>
    private static bool NamesOwnGitEntry(string line, string own, bool isFolder, string workingDirectory)
    {
        if (line.Length == 0 || line.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            string full = Path.GetFullPath(Unresolved(line, workingDirectory));
            return string.Equals(full, own, StringComparison.Ordinal)
                || (isFolder && full.StartsWith(own + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// A listing that names a path in a git folder (feature 0004, section 5.1, Z-4; V2c-15: Glob <c>**/config</c> listed
    /// <c>.git/config</c>). Each line is taken as a path relative to the folder, a count's <c>:N</c> taken off.
    /// </summary>
    public static bool ListsGitPath(string text, FolderPolicy folder)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(folder);
        foreach (string line in text.Split('\n'))
        {
            string entry = line.TrimEnd('\r');
            if (entry.Length == 0)
            {
                continue;
            }

            string path = CountSuffix(entry) is int colon ? entry[..colon] : entry;
            try
            {
                if (HasGitPart(entry.Replace('\\', '/')) || InGitFolder(path, folder))
                {
                    return true;
                }
            }
            catch (Exception failure) when (failure is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One listing line: outside unless it, or it with a count's <c>:N</c> taken off, is inside. A line no check can read is outside (infosec N6).</summary>
    private static bool EntryOutside(string entry, string workingDirectory)
    {
        try
        {
            return IsOutside(entry, workingDirectory) && (CountSuffix(entry) is not int colon || IsOutside(entry[..colon], workingDirectory));
        }
        catch (Exception failure) when (failure is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Where a Grep count's <c>:N</c> starts, or null.</summary>
    private static int? CountSuffix(string entry)
    {
        int colon = entry.LastIndexOf(':');
        return colon > 0 && colon < entry.Length - 1 && entry.AsSpan(colon + 1).IndexOfAnyExceptInRange('0', '9') < 0 ? colon : null;
    }

    /// <summary>A call the policy refused whose result is not an error: it ran outside the policy.</summary>
    public static bool IsBreach(ToolVerdict verdict, bool isError) => verdict != ToolVerdict.Allowed && !isError;

    /// <summary>What a tool does, by name. Core maps it to the row's colour; the UI never matches a name (D-15).</summary>
    public static ToolEffect Effect(string name) => name switch
    {
        "Read" or "Grep" or "Glob" => ToolEffect.Reads,

        // Feature 0038: Core alone says which paths a check takes, so that a path outside the folder is not even looked up here.
        SpawnContract.CoreCheckTool => ToolEffect.Reads,
        "Edit" or "Write" => ToolEffect.Writes,
        "Bash" => ToolEffect.Runs,
        "WebFetch" or "WebSearch" => ToolEffect.Network,
        _ => ToolEffect.Other,
    };

    /// <summary>
    /// What the row shows: the path the call names, relative to the working directory when it is inside it;
    /// else the pattern, with a Grep's filter; else the first line of the input's first string; at most <see cref="TargetLength"/> characters.
    /// </summary>
    public static string Target(string inputJson, string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(inputJson);
        try
        {
            return Shortened(TargetOf(inputJson, workingDirectory));
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Shortened(FirstLine(inputJson));
        }
    }

    /// <summary>A Grep's filter as <see cref="Target"/> has it: " in " and the globs; empty without one.</summary>
    private static string FilterShown(JsonElement root) => Text(root, "glob") is string glob && !string.IsNullOrWhiteSpace(glob)
        ? " in " + (glob.EndsWith(LeaveOutGitFolders, StringComparison.Ordinal) && NamesFileTypes(glob) ? glob[..^LeaveOutGitFolders.Length] : glob)
        : string.Empty;

    /// <summary>
    /// Where <paramref name="target"/> has a Grep's filter, and how much of its end <see cref="Narrowed"/> put there (feature 0047, DQ-276). That comes from the two inputs,
    /// never from how the filter reads: an agent can write the same. At the target's end for a pattern without a filter, and with one too long to be shown whole: a pattern is
    /// cut at its end, a path at its start (DQ-432). Null for any other call.
    /// </summary>
    /// <param name="given">The call's input as the agent gave it.</param>
    /// <param name="narrowed">What <see cref="Narrowed"/> made of it.</param>
    public static SearchFilter? FilterIn(string name, string given, string narrowed, string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (name is not ("Grep" or "Glob"))
        {
            return null;
        }

        try
        {
            using JsonDocument input = Parse(narrowed);
            JsonElement root = input.RootElement;
            if (Text(root, "file_path") is not null || Text(root, "pattern") is null)
            {
                return null;
            }

            string filter = name == "Grep" ? FilterShown(root) : string.Empty;
            return filter.Length == 0 || !target.EndsWith(filter, StringComparison.Ordinal) ? new SearchFilter(target.Length, 0)
                : new SearchFilter(target.Length - filter.Length, given != narrowed && filter.EndsWith(LeaveOutGitFolders, StringComparison.Ordinal) ? LeaveOutGitFolders.Length : 0);
        }
        catch (Exception failure) when (failure is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string Shortened(string target) => target.Length > TargetLength ? target[..TargetLength] : target;

    private static string TargetOf(string inputJson, string workingDirectory)
    {
        using JsonDocument input = Parse(inputJson);
        JsonElement root = input.RootElement;
        string target;
        if (Text(root, "file_path") is string file)
        {
            target = Shown(file, workingDirectory);
        }
        else if (Text(root, "pattern") is string pattern)
        {
            // A Grep's filter too: it says what was searched (ADR 0081). A long pattern is what is cut, not the filter.
            // After file types only, what Saffron added changes nothing, and is left out.
            string filter = FilterShown(root);
            int room = TargetLength - filter.Length;
            target = (filter.Length > 0 && pattern.Length > room ? pattern[..Math.Max(0, room - 1)] + "…" : pattern) + filter;
        }
        else if (Text(root, "path") is string folder)
        {
            target = Shown(folder, workingDirectory);
        }
        else
        {
            target = FirstLine(FirstString(root) ?? inputJson);
        }

        return target;
    }

    private static bool IsOutside(string path, string workingDirectory) =>
        path.StartsWith(Home, StringComparison.Ordinal) || !FolderPaths.IsInside(Unresolved(path, workingDirectory), workingDirectory);

    /// <summary>
    /// The path against the working directory with nothing collapsed: a <c>..</c> is resolved only after the links
    /// before it (infosec F3), which <see cref="Path.GetFullPath(string, string)"/> would do first.
    /// </summary>
    private static string Unresolved(string path, string workingDirectory) => Path.Combine(workingDirectory, path);

    /// <summary>A write to a placeholder.</summary>
    private static bool IsPlaceholder(string path, string workingDirectory)
    {
        // Defensive: unreachable from the input alone. A path or folder that cannot be resolved was already
        // OutsideFolder (IsOutside runs first and resolves both). Only a link changed between the two resolutions
        // gets here; it is taken as a placeholder (fail closed). No test constructs that race.
        if (FolderPaths.Resolved(workingDirectory) is not string folder || FolderPaths.Resolved(Unresolved(path, workingDirectory)) is not string full)
        {
            return true;
        }

        return FolderPlaceholders.IsProtected(Path.GetRelativePath(Path.TrimEndingDirectorySeparator(folder), full).Replace(Path.DirectorySeparatorChar, '/'));
    }

    /// <summary>
    /// A Glob pattern one of whose expansions is absolute, starts at the home folder, or has a <c>..</c> part
    /// (infosec F4; the second review). Braces are expanded to find them, at most <see cref="MostExpansions"/>; a
    /// pattern past that, longer than <see cref="MostPatternCharacters"/>, with unbalanced braces, with a brace range
    /// other than numbers, or (on Unix) with a backslash cannot be followed and counts as leaving. Anything else is
    /// left to the listing check (<see cref="ListsPathOutside"/>): a pattern that matched outside the folder lists a
    /// path outside it.
    /// </summary>
    /// <remarks>
    /// The third review: on Unix a backslash escapes the next character, so <c>.\.</c> is <c>..</c>, <c>\/etc</c> is
    /// rooted, and <c>\}</c> does not close a brace. Following escapes would mean a second glob parser kept in step
    /// with the CLI's; any backslash is outside instead (fail closed). A pattern that escapes a character in a file
    /// name is a false breach until slice 2b's hub, which sees the call before it runs.
    /// </remarks>
    private static bool PatternLeaves(string pattern)
    {
        if (pattern.Length > MostPatternCharacters || (!OperatingSystem.IsWindows() && pattern.Contains('\\', StringComparison.Ordinal)))
        {
            return true;
        }

        List<string> expansions = [];
        if (!BraceExpansion.TryExpand(pattern, MostExpansions, expansions))
        {
            return true;
        }

        return expansions.Any(AlternativeLeaves);
    }

    /// <summary>
    /// An expansion that is absolute, starts at the home folder, or has a <c>..</c> part. The alternatives of an
    /// extended-glob group are parts too: <c>@(..|x)</c> names the parent, and <c>@(x|/etc)</c> a rooted path.
    /// </summary>
    private static bool AlternativeLeaves(string expansion) =>
        Path.IsPathRooted(expansion) || expansion.StartsWith(Home, StringComparison.Ordinal)
        || expansion.Split(PartSeparators).Contains("..", StringComparer.Ordinal)
        || GroupStarts.Any(start => expansion.Contains(start, StringComparison.Ordinal));

    private static string Shown(string path, string workingDirectory)
    {
        if (path.StartsWith(Home, StringComparison.Ordinal))
        {
            return path;
        }

        return FolderPaths.IsInside(Unresolved(path, workingDirectory), workingDirectory) ? Path.GetRelativePath(workingDirectory, Path.GetFullPath(path, workingDirectory)) : path;
    }

    private static string? FirstString(JsonElement root)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }

    private static JsonDocument Parse(string inputJson)
    {
        JsonDocument document = JsonDocument.Parse(inputJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new ArgumentException("A tool's input is a JSON object.", nameof(inputJson));
        }

        return document;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
