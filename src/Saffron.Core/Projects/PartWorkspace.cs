using System.Text.Json;

namespace Saffron.Core.Projects;

/// <summary>What a part's own files say of a folder below it (feature 0051, AC-4).</summary>
internal enum Naming
{
    /// <summary>Not named: the folder is a part of its own.</summary>
    None,

    /// <summary>Named, and Saffron can't tell that the check above runs its tests.</summary>
    NotKnown,

    /// <summary>Named, and the check above builds and tests it.</summary>
    Known,
}

/// <summary>The texts of a part that say which folders below it are its own; each null when it isn't there or was not read.</summary>
internal sealed record WorkspaceFiles(string? PnpmWorkspace, string? CargoManifest, string? GoWork);

/// <summary>
/// Which folders below a part are left to it (feature 0051, AC-4; ADR 0089, point 4): only one its workspace, chosen solution or
/// <c>go.work</c> names, and only when its check runs that toolchain; it is known to be tested only when the check runs its tests with it. A text that can't be read as expected names nothing, so the
/// folder is a part of its own. Every list is read by one forward pass; a pattern is matched without backtracking.
/// </summary>
internal sealed class PartWorkspace
{
    /// <summary>A workspace with more patterns names nothing.</summary>
    internal const int MostPatterns = 256;

    private static readonly string[] NodeTools = ["npm", "pnpm", "yarn"];

    private readonly string _folder;
    private readonly HashSet<string> _toolchains;
    private readonly string? _testTool;
    private readonly Dictionary<string, bool> _solutionProjects = new(StringComparer.Ordinal);
    private readonly List<string> _nodePatterns = [];
    private readonly List<string> _cargoMembers = [];
    private readonly List<string> _cargoExcluded = [];
    private readonly HashSet<string> _goModules = new(StringComparer.Ordinal);
    private readonly bool _cargoTestsMembers;
    private readonly bool _isSolutionKnown = true;

    /// <param name="folder">The part's folder.</param>
    /// <param name="detected">What was detected in it, or what a thread kept of that.</param>
    /// <param name="isAnother">It is a thread's, and isn't what would be detected now.</param>
    public PartWorkspace(string folder, MarkerFiles markers, CommandDetectionResult detected, WorkspaceFiles files, bool isAnother = false)
    {
        _folder = folder;
        DetectedCommand? check = detected.Commands.FirstOrDefault(command => command.Name == CommandDetection.Check);
        _toolchains = [.. check?.Toolchain.Split('+') ?? []];
        _testTool = CommandDetection.TestToolOf(detected);
        if (check is null)
        {
            return;
        }

        if ((isAnother ? CommandDetection.SolutionOf(markers, check.Line, out _isSolutionKnown) : CommandDetection.ChosenSolution(markers)) is { } solution)
        {
            ReadSolution(solution);
        }

        List<string>? node = files.PnpmWorkspace is { } pnpm ? PnpmPatterns(pnpm) : NodePatterns(markers.Text("package.json"));
        _nodePatterns.AddRange(Usable(node));
        if (files.CargoManifest is { } cargo)
        {
            CargoWorkspace workspace = CargoWorkspace.Read(cargo);
            _cargoMembers.AddRange(Usable(workspace.Members));
            _cargoExcluded.AddRange(Usable(workspace.Excluded));
            _cargoTestsMembers = !workspace.IsPackage && !workspace.HasDefaultMembers;
        }

        if (files.GoWork is { } go)
        {
            _goModules.UnionWith(GoModules(go));
        }
    }

    /// <summary>
    /// What this part's files say of <paramref name="candidate"/>, a folder below it: the least any of its kinds is named, since a
    /// folder with a project nobody names is a part. A Makefile or a Python project is never named by the folder above.
    /// </summary>
    /// <param name="pythonAbove">A part above runs pytest, which looks below its own folder, so the folder's <c>tests/</c> may be run by it: its settings can keep it out, so that isn't known. Without one nothing runs them, so they make the folder a part.</param>
    /// <param name="noCommand">The folder's markers that give no command, once its files were read. One makes no part of a folder another marker of which is named, but the folder isn't known to be covered.</param>
    public Naming Names(PartCandidate candidate, bool pythonAbove = false, IReadOnlySet<string>? noCommand = null)
    {
        if (candidate.HasPythonTests && !pythonAbove)
        {
            return Naming.None;
        }

        string below = _folder.Length == 0 ? candidate.Folder : candidate.Folder[(_folder.Length + 1)..];
        Naming least = candidate.HasPythonTests ? Naming.NotKnown : Naming.Known;
        bool any = false;
        foreach (string marker in candidate.Markers)
        {
            Naming named = marker switch
            {
                "package.json" => Node(below),
                "Cargo.toml" => Cargo(below),
                "go.mod" => Go(below),
                _ when marker.EndsWith(".csproj", StringComparison.Ordinal) || marker.EndsWith(".fsproj", StringComparison.Ordinal) => Dotnet(below + "/" + marker),

                // A solution, a Makefile, a Python project's file.
                _ => Naming.None,
            };
            if (named == Naming.None && noCommand?.Contains(marker) == true)
            {
                least = least == Naming.None ? least : Naming.NotKnown;
                continue;
            }

            any = true;
            least = named < least ? named : least;
        }

        return any ? least : Naming.None;
    }

    private bool Runs(params ReadOnlySpan<string> tools)
    {
        foreach (string tool in tools)
        {
            if (_toolchains.Contains(tool))
            {
                return true;
            }
        }

        return RunsMake;
    }

    /// <summary>A check or tests of the repository's own Makefile: it may run anything, and Saffron can't tell what.</summary>
    private bool RunsMake => _testTool == "make";

    private Naming Dotnet(string project) =>
        !Runs("dotnet") || !_solutionProjects.TryGetValue(project, out bool tested) ? Naming.None
        : tested && _testTool == "dotnet" && _isSolutionKnown ? Naming.Known
        : Naming.NotKnown;

    private Naming Node(string below) => Runs(NodeTools) && Matches(_nodePatterns, below) ? Naming.NotKnown : Naming.None;

    private Naming Cargo(string below) =>
        !Runs("cargo") || !Matches(_cargoMembers, below) || Matches(_cargoExcluded, below) ? Naming.None
        : _cargoTestsMembers && _testTool == "cargo" ? Naming.Known
        : Naming.NotKnown;

    private Naming Go(string below) => Runs("go") && _goModules.Contains(below) ? Naming.NotKnown : Naming.None;

    private static List<string> Usable(List<string>? patterns) => patterns is null || patterns.Count > MostPatterns ? [] : patterns;

    // .NET

    /// <summary>
    /// The solution's projects by their path below the part, and whether its check builds and tests each: a solution can list a project
    /// that it doesn't build, and a check that runs no <c>dotnet test</c> tests none.
    /// </summary>
    private void ReadSolution(MarkerFile solution)
    {
        if (MarkerFiles.TextOf(solution) is not { } text)
        {
            return;
        }

        bool tests = CommandDetection.SolutionNamesTestProject(solution);
        bool isXml = solution.Path.EndsWith(".slnx", StringComparison.Ordinal);
        if (isXml)
        {
            text = WithoutComments(text);
        }

        // In a .slnx a project that a configuration leaves out says so; which one is not worked out: then none is known.
        bool all = isXml && !text.Contains("Project=\"false\"", StringComparison.OrdinalIgnoreCase);
        HashSet<string> built = isXml ? [] : BuiltProjects(text);
        foreach (string line in text.Split('\n'))
        {
            string[] quoted = line.Split('"');
            for (int at = 1; at < quoted.Length; at += 2)
            {
                if ((quoted[at].EndsWith(".csproj", StringComparison.Ordinal) || quoted[at].EndsWith(".fsproj", StringComparison.Ordinal)) && Plain(quoted[at].Replace('\\', '/')) is { } project)
                {
                    bool isBuilt = all || (!isXml && at + 2 < quoted.Length && built.Contains(quoted[at + 2]));
                    _solutionProjects[project] = tests && isBuilt;
                }
            }
        }
    }

    /// <summary>The projects' ids a <c>.sln</c> has a <c>.Build.0</c> line for in the Debug configuration, which is the one the check builds: its line names none.</summary>
    private static HashSet<string> BuiltProjects(string text)
    {
        HashSet<string> built = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            int end = trimmed.IndexOf("}.", StringComparison.Ordinal);
            if (end > 0 && trimmed[0] == '{' && trimmed.AsSpan(end + 2).StartsWith("Debug|", StringComparison.OrdinalIgnoreCase) && trimmed.Contains(".Build.0", StringComparison.Ordinal))
            {
                built.Add(trimmed[..(end + 1)]);
            }
        }

        return built;
    }

    private static string WithoutComments(string text)
    {
        System.Text.StringBuilder kept = new(text.Length);
        int at = 0;
        while (at < text.Length)
        {
            int start = text.IndexOf("<!--", at, StringComparison.Ordinal);
            if (start < 0)
            {
                kept.Append(text, at, text.Length - at);
                break;
            }

            kept.Append(text, at, start - at);
            int end = text.IndexOf("-->", start + 4, StringComparison.Ordinal);
            at = end < 0 ? text.Length : end + 3;
        }

        return kept.ToString();
    }

    // Node

    /// <summary>package.json's <c>workspaces</c>, a list or an object with <c>packages</c>; null when it has none that can be read.</summary>
    private static List<string>? NodePatterns(string? packageJson)
    {
        if (packageJson is null)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(packageJson);
            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("workspaces", out JsonElement workspaces))
            {
                return null;
            }

            if (workspaces.ValueKind == JsonValueKind.Object && workspaces.TryGetProperty("packages", out JsonElement packages))
            {
                workspaces = packages;
            }

            return workspaces.ValueKind != JsonValueKind.Array ? null
                : [.. workspaces.EnumerateArray().Where(pattern => pattern.ValueKind == JsonValueKind.String).Select(pattern => pattern.GetString()!)];
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // The second is what a text with half of a surrogate pair throws as it is read.
            return null;
        }
    }

    /// <summary>The <c>packages:</c> of a <c>pnpm-workspace.yaml</c>, as a block list or on one line. Anything else in it is not read.</summary>
    internal static List<string> PnpmPatterns(string text)
    {
        List<string> patterns = [];
        bool inside = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd();
            string trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (inside && trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                patterns.Add(Unquoted(trimmed[2..]));
                continue;
            }

            inside = line.StartsWith("packages:", StringComparison.Ordinal);
            string rest = inside ? line["packages:".Length..].Trim() : string.Empty;
            if (rest.StartsWith('[') && rest.EndsWith(']'))
            {
                patterns.AddRange(rest[1..^1].Split(',').Select(Unquoted).Where(pattern => pattern.Length > 0));
            }
        }

        return patterns;
    }

    private static string Unquoted(string value)
    {
        string text = value.Trim();
        if (text.Length > 0 && text[0] is '"' or '\'')
        {
            int end = text.IndexOf(text[0], 1);
            return end < 0 ? string.Empty : text[1..end];
        }

        int comment = text.IndexOf(" #", StringComparison.Ordinal);
        return comment < 0 ? text : text[..comment].TrimEnd();
    }

    // Go

    /// <summary>The folders of a <c>go.work</c>'s <c>use</c> lines, below the part; the part's own folder is left out.</summary>
    internal static IEnumerable<string> GoModules(string text)
    {
        bool inside = false;
        foreach (string raw in text.Split('\n'))
        {
            int comment = raw.IndexOf("//", StringComparison.Ordinal);
            string line = (comment < 0 ? raw : raw[..comment]).Trim();
            string? named = null;
            if (inside)
            {
                inside = line != ")";
                named = inside ? line : null;
            }
            else if (line is "use (" or "use(")
            {
                inside = true;
            }
            else if (line.StartsWith("use ", StringComparison.Ordinal))
            {
                named = line["use ".Length..];
            }

            if (named is not null && Plain(named.Trim().Trim('"', '`')) is { Length: > 0 } module)
            {
                yield return module;
            }
        }
    }

    // Patterns

    /// <summary>The path without <c>./</c> and a last '/'; null when it leads up or is not relative.</summary>
    private static string? Plain(string path)
    {
        string text = path;
        while (text.StartsWith("./", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        text = text.TrimEnd('/');
        return text is "." ? string.Empty : text.StartsWith('/') || text.Split('/').Contains("..") ? null : text;
    }

    /// <summary>Whether the last pattern that matches is not one that starts with '!'.</summary>
    internal static bool Matches(IReadOnlyList<string> patterns, string folder)
    {
        bool matched = false;
        string[] names = folder.Split('/');
        foreach (string pattern in patterns)
        {
            bool excludes = pattern.StartsWith('!');
            if (Plain(excludes ? pattern[1..] : pattern) is { Length: > 0 } plain && MatchesNames(plain.Split('/'), names))
            {
                matched = !excludes;
            }
        }

        return matched;
    }

    /// <summary>
    /// <c>**</c> is any number of folders, <c>*</c> and <c>?</c> are within a name; every other character is itself, so a pattern in a
    /// form Saffron doesn't read names nothing. Both walks go back only to the last star.
    /// </summary>
    private static bool MatchesNames(string[] pattern, string[] names)
    {
        int at = 0;
        int name = 0;
        int star = -1;
        int from = 0;
        while (name < names.Length)
        {
            if (at < pattern.Length && pattern[at] == "**")
            {
                star = at++;
                from = name;
            }
            else if (at < pattern.Length && MatchesName(pattern[at], names[name]))
            {
                at++;
                name++;
            }
            else if (star >= 0)
            {
                at = star + 1;
                name = ++from;
            }
            else
            {
                return false;
            }
        }

        while (at < pattern.Length && pattern[at] == "**")
        {
            at++;
        }

        return at == pattern.Length;
    }

    private static bool MatchesName(string pattern, string name)
    {
        int at = 0;
        int character = 0;
        int star = -1;
        int from = 0;
        while (character < name.Length)
        {
            if (at < pattern.Length && pattern[at] == '*')
            {
                star = at++;
                from = character;
            }
            else if (at < pattern.Length && (pattern[at] == '?' || pattern[at] == name[character]))
            {
                at++;
                character++;
            }
            else if (star >= 0)
            {
                at = star + 1;
                character = ++from;
            }
            else
            {
                return false;
            }
        }

        while (at < pattern.Length && pattern[at] == '*')
        {
            at++;
        }

        return at == pattern.Length;
    }

    /// <summary>The <c>[workspace]</c> of a <c>Cargo.toml</c>, by one pass over its lines.</summary>
    internal sealed record CargoWorkspace(List<string> Members, List<string> Excluded, bool IsPackage, bool HasDefaultMembers)
    {
        public static CargoWorkspace Read(string text)
        {
            List<string> members = [];
            List<string> excluded = [];
            bool isPackage = false;
            bool hasDefault = false;
            string section = string.Empty;
            List<string>? open = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (open is not null)
                {
                    open = AddStrings(open, line) ? null : open;
                    continue;
                }

                if (line.StartsWith('['))
                {
                    int end = line.IndexOf(']', StringComparison.Ordinal);
                    section = end < 0 ? string.Empty : line[1..end].Trim();
                    isPackage |= section == "package";
                    continue;
                }

                int equals = line.IndexOf('=', StringComparison.Ordinal);
                if (section != "workspace" || equals < 0)
                {
                    continue;
                }

                string key = line[..equals].Trim();
                hasDefault |= key == "default-members";
                string value = line[(equals + 1)..].Trim();
                List<string>? list = key == "members" ? members : key == "exclude" ? excluded : null;
                if (list is not null && value.StartsWith('[') && !AddStrings(list, value[1..]))
                {
                    open = list;
                }
            }

            return new CargoWorkspace(members, excluded, isPackage, hasDefault);
        }

        /// <summary>The quoted strings of a list's line, up to its end or a comment; true when the list ends on it.</summary>
        private static bool AddStrings(List<string> list, string line)
        {
            for (int at = 0; at < line.Length; at++)
            {
                switch (line[at])
                {
                    case ']':
                        return true;
                    case '#':
                        return false;
                    case '"' or '\'':
                        int end = line.IndexOf(line[at], at + 1);
                        if (end < 0)
                        {
                            return true;
                        }

                        list.Add(line[(at + 1)..end]);
                        at = end;
                        break;
                    default:
                        break;
                }
            }

            return false;
        }
    }
}
