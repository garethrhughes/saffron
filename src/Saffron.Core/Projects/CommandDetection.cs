using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Saffron.Core.Projects;

/// <summary>
/// A project's commands detected from its root's marker files (feature 0034, Detection; ADR 0074, points 1 to 3). Pure: no
/// file is read, no process run. Every line is Saffron's own fixed text: a repository's files choose only which line
/// applies, and the one piece of repository text a line may hold is a solution file's name that matches
/// <see cref="SafeSolutionName"/>. CI files under <c>.github/workflows/</c> only choose the package manager when there is no
/// lockfile, and the solution when several are safe-named. When several toolchains match, the first row of the brief's
/// table (.NET, Node, Cargo, Go, Python, Make) that has a name wins it; <c>check</c> joins the won stages, so it may run
/// stages of two toolchains, each line whole and from one row.
/// </summary>
public static partial class CommandDetection
{
    public const string Install = "install";
    public const string Build = "build";
    public const string Lint = "lint";
    public const string Test = "test";
    public const string Check = "check";

    private const string Join = " && ";
    private const string Make = "make";
    private const string DotnetBuild = "dotnet build";
    private const string NpmPlaceholderTest = "echo \"Error: no test specified\" && exit 1";
    private const string TestingPlatform = "Microsoft.Testing.Platform";
    private const int MaxSolutionNameLength = 255;
    private const int ProjectExtensionLength = 7;
    private const int MaxSolutionsForCiChoice = 16;
    private const int RegexTimeoutMilliseconds = 1000;

    private static readonly string[] Stages = [Install, Build, Lint, Test];
    private static readonly string[] MakefileNames = ["GNUmakefile", "makefile", "Makefile"];
    private static readonly string[] LintScripts = ["lint", "typecheck"];
    private static readonly string[] PytestConfigs = ["pyproject.toml", "setup.cfg", "tox.ini"];

    /// <summary>The commands the marker files give, in the order install, build, lint, test, check.</summary>
    public static CommandDetectionResult Detect(MarkerFiles markers)
    {
        ArgumentNullException.ThrowIfNull(markers);
        IReadOnlyDictionary<string, DetectedCommand>[] rows =
        [
            DotnetRow(markers), NodeRow(markers), CargoRow(markers), GoRow(markers), PythonRow(markers), MakeRow(markers),
        ];

        List<DetectedCommand> commands = [];
        foreach (string stage in Stages)
        {
            if (rows.Select(row => row.GetValueOrDefault(stage)).FirstOrDefault(command => command is not null) is { } won)
            {
                commands.Add(won);
            }
        }

        if (rows.Select(row => row.GetValueOrDefault(Check)).FirstOrDefault(command => command is not null) is { } ownCheck)
        {
            commands.Add(ownCheck);
        }
        else if (commands.Any(command => command.Name == Test))
        {
            List<DetectedCommand> stages = [.. commands.Where(command => command.Name != Install || ServesAnotherStage(command, commands))];
            commands.Add(new DetectedCommand(
                Check,
                JoinStages(stages.Select(command => command.Line)),
                string.Join('+', stages.Select(command => command.Toolchain).Distinct(StringComparer.Ordinal))));
        }

        return commands.Count == 0 ? CommandDetectionResult.None : new CommandDetectionResult(commands);
    }

    /// <summary>
    /// ADR 0074 point 3: stages joined into one line, in the order given, each run only when the one before it succeeded. The
    /// detected check and <c>command-finder</c>'s are joined by this one function.
    /// </summary>
    public static string JoinStages(IEnumerable<string> lines) => string.Join(Join, lines);

    /// <summary>
    /// The install joins the check only when a stage of its own toolchain won too: a .NET or Rust repository with a
    /// tooling-only package.json keeps <c>install</c> as a command of its own, but its check does not run it.
    /// </summary>
    private static bool ServesAnotherStage(DetectedCommand install, List<DetectedCommand> commands) =>
        commands.Any(command => command.Name != Install && command.Toolchain == install.Toolchain);

    /// <summary>
    /// A SHA-256, in lower-case hex, over each marker file's path, size and content (or that it was not read), in ordinal
    /// order of path, and whether <c>tests/</c> holds Python tests. Each field is length-prefixed, so no two sets collide by
    /// moving a boundary. The kinds that overflowed their cap follow, when there are any.
    /// </summary>
    public static string Fingerprint(MarkerFiles markers)
    {
        ArgumentNullException.ThrowIfNull(markers);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> number = stackalloc byte[sizeof(long)];
        foreach (MarkerFile file in markers.Files)
        {
            byte[] path = Encoding.UTF8.GetBytes(file.Path);
            AppendNumber(hash, number, path.Length);
            hash.AppendData(path);
            AppendNumber(hash, number, file.Size);
            AppendNumber(hash, number, file.Content?.LongLength ?? -1);
            if (file.Content is { } content)
            {
                hash.AppendData(content);
            }
        }

        AppendNumber(hash, number, markers.HasPythonTests ? 1 : 0);

        // Only when a kind overflowed, so the fingerprints stored before the caps (infosec L-3) still match.
        if (markers.Overflowed.Count > 0)
        {
            AppendNumber(hash, number, markers.Overflowed.Count);
            foreach (MarkerKind kind in markers.Overflowed)
            {
                AppendNumber(hash, number, (long)kind);
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// The fingerprint of a project with other parts than its top folder (feature 0051, AC-5): the top folder's, then each other part's
    /// folder and own fingerprint, in their order. With none it is the top folder's, so a project of one part keeps the one it has.
    /// </summary>
    public static string Fingerprint(string top, IReadOnlyList<(string Folder, string Fingerprint)> others)
    {
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(others);
        if (others.Count == 0)
        {
            return top;
        }

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> number = stackalloc byte[sizeof(long)];
        foreach (string text in others.SelectMany(part => (string[])[part.Folder, part.Fingerprint]).Prepend(top))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            AppendNumber(hash, number, bytes.Length);
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void AppendNumber(IncrementalHash hash, Span<byte> buffer, long value)
    {
        BinaryPrimitives.WriteInt64BigEndian(buffer, value);
        hash.AppendData(buffer);
    }

    // .NET

    private static Dictionary<string, DetectedCommand> DotnetRow(MarkerFiles markers)
    {
        const string Toolchain = "dotnet";
        if (markers.Overflowed.Contains(MarkerKind.Solutions) || markers.Overflowed.Contains(MarkerKind.Projects))
        {
            return [];
        }

        List<MarkerFile> solutions = SolutionsOf(markers);
        List<MarkerFile> projects = [.. markers.AtRoot.Where(file => IsProjectFile(file.Path))];
        if (ChooseTarget(markers, solutions, projects) is not { } target)
        {
            return [];
        }

        bool testsReferenced = (target.Solution is { } solution ? SolutionNamesTestProject(solution) : false) || projects.Any(IsTestProject);
        string argument = target.Solution is { } chosen && target.NamedInLine ? " " + chosen.Path : string.Empty;
        Dictionary<string, DetectedCommand> row = new(StringComparer.Ordinal)
        {
            [Build] = new(Build, DotnetBuild + argument, Toolchain),
        };
        if (testsReferenced)
        {
            string test = argument.Length == 0 ? "dotnet test" : UsesTestingPlatform(markers) ? "dotnet test --solution" + argument : "dotnet test" + argument;
            row[Test] = new(Test, test, Toolchain);
        }

        return row;
    }

    private readonly record struct DotnetTarget(MarkerFile? Solution, bool NamedInLine);

    /// <summary>
    /// What <c>dotnet build</c> is pointed at (ADR 0074, point 2): the one safe-named solution, or the one a CI file names
    /// among several; with no safe-named solution, the folder's only solution or project file, named by no argument
    /// (dotnet finds it). Anything else is not detected.
    /// </summary>
    private static DotnetTarget? ChooseTarget(MarkerFiles markers, List<MarkerFile> solutions, List<MarkerFile> projects)
    {
        List<MarkerFile> safe = [.. solutions.Where(file => IsSafeSolutionName(file.Path))];
        if (safe.Count == 1)
        {
            return new DotnetTarget(safe[0], NamedInLine: true);
        }

        if (safe.Count is > 1 and <= MaxSolutionsForCiChoice)
        {
            List<MarkerFile> named = [.. safe.Where(file => markers.Workflows.Any(ci => NamesLiterally(MarkerFiles.TextOf(ci), file.Path)))];
            return named.Count == 1 ? new DotnetTarget(named[0], NamedInLine: true) : null;
        }

        if (safe.Count > MaxSolutionsForCiChoice)
        {
            return null;
        }

        return (solutions.Count, projects.Count) switch
        {
            (1, 0) => new DotnetTarget(solutions[0], NamedInLine: false),
            (0, 1) => new DotnetTarget(null, NamedInLine: false),
            _ => null,
        };
    }

    /// <summary>The solution <c>dotnet build</c> and <c>dotnet test</c> are given, or find by themselves; null when there is none (feature 0051, AC-4).</summary>
    internal static MarkerFile? ChosenSolution(MarkerFiles markers)
    {
        if (markers.Overflowed.Contains(MarkerKind.Solutions) || markers.Overflowed.Contains(MarkerKind.Projects))
        {
            return null;
        }

        return ChooseTarget(markers, SolutionsOf(markers), [.. markers.AtRoot.Where(file => IsProjectFile(file.Path))])?.Solution;
    }

    /// <summary>
    /// The solution that <paramref name="line"/>, a check detected before, builds: the one it names, when that is still there; for a line that names none, the one dotnet would find now.
    /// </summary>
    /// <param name="isNamed">The line names it, so nothing that was added changes which one it is.</param>
    internal static MarkerFile? SolutionOf(MarkerFiles markers, string line, out bool isNamed)
    {
        string[] stages = line.Split(Join);
        MarkerFile? named = SolutionsOf(markers).Find(solution => IsSafeSolutionName(solution.Path) && stages.Contains(DotnetBuild + " " + solution.Path, StringComparer.Ordinal));
        isNamed = named is not null;
        return named ?? (stages.Contains(DotnetBuild, StringComparer.Ordinal) ? ChosenSolution(markers) : null);
    }

    /// <summary>
    /// The kinds of project its marker files say, by the brief's table (feature 0051, AC-1): a Makefile with neither target, or a Python
    /// project's file that doesn't name pytest, is none. Joined by <see cref="PartKinds.Separator"/>; empty for none.
    /// </summary>
    internal static string KindOf(MarkerFiles markers)
    {
        List<string> kinds = [];
        bool dotnet = markers.Overflowed.Contains(MarkerKind.Solutions) || markers.Overflowed.Contains(MarkerKind.Projects) || SolutionsOf(markers).Count > 0 || markers.AtRoot.Any(file => IsProjectFile(file.Path));
        Add(PartKinds.Dotnet, dotnet);
        Add(PartKinds.Node, markers.Has("package.json"));
        Add(PartKinds.Rust, markers.Has("Cargo.toml"));
        Add(PartKinds.Go, markers.Has("go.mod"));
        Add(PartKinds.Python, PythonRow(markers).Count > 0);
        Add(PartKinds.Make, MakeRow(markers).Count > 0);
        return string.Join(PartKinds.Separator, kinds);

        void Add(string kind, bool there)
        {
            if (there)
            {
                kinds.Add(kind);
            }
        }
    }

    /// <summary>
    /// What the check runs its tests with (feature 0051, AC-4): its test stage's tool, or <c>make</c> for a check of the repository's own; null with
    /// no check. A tool that is in the check for another stage tests nothing.
    /// </summary>
    internal static string? TestToolOf(CommandDetectionResult detected) =>
        detected.Commands.FirstOrDefault(command => command.Name == Check) is not { } check ? null
        : check.Toolchain == Make ? Make
        : detected.Commands.FirstOrDefault(command => command.Name == Test)?.Toolchain;

    /// <summary>Whether that tool is pytest, which looks for tests below its own folder too.</summary>
    internal static bool TestsWithPytest(CommandDetectionResult detected) => TestToolOf(detected) is "uv" or "python";

    /// <summary>
    /// The kinds whose tests a check of Saffron's leaves out, since only one kind's test line is in it (feature 0051, AC-20). None for a <c>make check</c>, which runs what its author wrote, nor
    /// for a Makefile's own <c>test</c>, which is likely the same tests again; when either was there before the other kinds, that isn't known.
    /// </summary>
    /// <param name="check">What is run in the folder.</param>
    /// <param name="isAnother">It isn't what would be detected now.</param>
    internal static UntestedKinds? UntestedOf(string folder, MarkerFiles markers, CommandDetectionResult check, bool isAnother)
    {
        if (TestToolOf(check) is not string tool || (tool == Make && !isAnother))
        {
            return null;
        }

        (string Kind, Dictionary<string, DetectedCommand> Row)[] rows =
            [(PartKinds.Dotnet, DotnetRow(markers)), (PartKinds.Node, NodeRow(markers)), (PartKinds.Rust, CargoRow(markers)), (PartKinds.Go, GoRow(markers)), (PartKinds.Python, PythonRow(markers))];
        string kinds = string.Join(PartKinds.Separator, rows.Where(row => row.Row.ContainsKey(Test) && row.Kind != KindOfTool(tool)).Select(row => row.Kind));
        return kinds.Length == 0 ? null : new UntestedKinds(folder, kinds, IsKnown: tool != Make);
    }

    /// <summary>The kinds of project a detected line is for, by the tool each of its stages starts with (feature 0051, AC-16).</summary>
    internal static HashSet<string> KindsOf(string line) =>
        [.. line.Split(Join).Select(stage => KindOfTool(ToolOf(stage)))];

    /// <summary>The tool a stage starts with, which is its toolchain's name.</summary>
    private static string ToolOf(string stage) => stage.Split(' ', 2)[0];

    private static string KindOfTool(string tool) => tool switch
    {
        "dotnet" => PartKinds.Dotnet,
        "npm" or "pnpm" or "yarn" => PartKinds.Node,
        "cargo" => PartKinds.Rust,
        "go" => PartKinds.Go,
        "uv" or "python" => PartKinds.Python,
        Make => PartKinds.Make,

        // No template starts so: nothing vouches for it.
        _ => "unknown",
    };

    /// <summary>
    /// A check detected before, read back from its line, which is Saffron's own text: the tools it runs and the one it tests with. Of its stages only the test is given by itself.
    /// </summary>
    internal static CommandDetectionResult OfCheck(string line)
    {
        string[] stages = line.Split(Join);
        DetectedCommand check = new(Check, line, string.Join('+', stages.Select(ToolOf).Distinct(StringComparer.Ordinal)));
        return new CommandDetectionResult(stages.LastOrDefault(IsTest) is string test ? [new DetectedCommand(Test, test, ToolOf(test)), check] : [check]);

        static bool IsTest(string stage) => stage.Split(' ') is [_, Test, ..] || stage.EndsWith(" pytest", StringComparison.Ordinal);
    }

    /// <summary>The names of the marker files that give no command but to install, each kind looked at by itself; a folder's <c>tests/</c> is none of theirs.</summary>
    internal static HashSet<string> GivingNoCommand(MarkerFiles markers)
    {
        MarkerFiles files = new(markers.Files, hasPythonTests: false, markers.Overflowed);
        return [.. files.AtRoot.Select(file => file.Path).Where(name => RowOf(name).Keys.All(command => command == Install))];

        Dictionary<string, DetectedCommand> RowOf(string name) => name switch
        {
            "package.json" => NodeRow(files),
            "Cargo.toml" => CargoRow(files),
            "go.mod" => GoRow(files),
            "pytest.ini" => PythonRow(files),
            _ when PytestConfigs.Contains(name) => PythonRow(files),
            _ when MakefileNames.Contains(name) => MakeRow(files),
            _ => DotnetRow(files),
        };
    }

    private static List<MarkerFile> SolutionsOf(MarkerFiles markers) =>
        [.. markers.AtRoot.Where(file => file.Path.EndsWith(".sln", StringComparison.Ordinal) || file.Path.EndsWith(".slnx", StringComparison.Ordinal))];

    internal static bool IsSafeSolutionName(string name) => name.Length <= MaxSolutionNameLength && Matches(SafeSolutionName(), name);

    /// <summary>A match that ran out of time is no match: detection chooses nothing rather than wait.</summary>
    private static bool Matches(Regex pattern, string text)
    {
        try
        {
            return pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool IsProjectFile(string path) =>
        path.EndsWith(".csproj", StringComparison.Ordinal) || path.EndsWith(".fsproj", StringComparison.Ordinal);

    /// <summary>The solution's text names a project file whose name says it is tests; the text only decides, never copied.</summary>
    internal static bool SolutionNamesTestProject(MarkerFile solution) =>
        MarkerFiles.TextOf(solution) is { } text && NamesTestProject(text);

    /// <summary>A root project file named as tests, or referencing the test SDK or the testing platform.</summary>
    private static bool IsTestProject(MarkerFile project) =>
        NamesTestProject(project.Path)
        || MarkerFiles.TextOf(project) is { } text
            && (text.Contains("Microsoft.NET.Test.Sdk", StringComparison.Ordinal) || text.Contains(TestingPlatform, StringComparison.Ordinal)
                || text.Contains("MSTest.Sdk", StringComparison.Ordinal));

    /// <summary>
    /// Whether <paramref name="text"/> names a <c>.csproj</c> or <c>.fsproj</c> (not followed by a letter or digit) whose
    /// file name, back to the last <c>\ / " &lt; &gt;</c> or line break, has <c>Tests</c> in it or ends in <c>Test</c>. One
    /// forward pass, so a hostile solution file costs time linear in its size.
    /// </summary>
    internal static bool NamesTestProject(string text)
    {
        int segmentStart = 0;
        int lastTests = -1;
        for (int at = 0; at < text.Length; at++)
        {
            char character = text[at];
            if (character is '\\' or '/' or '"' or '<' or '>' or '\r' or '\n')
            {
                segmentStart = at + 1;
                continue;
            }

            ReadOnlySpan<char> rest = text.AsSpan(at);
            if (rest.StartsWith("Tests", StringComparison.Ordinal))
            {
                lastTests = at;
            }

            if ((rest.StartsWith(".csproj", StringComparison.Ordinal) || rest.StartsWith(".fsproj", StringComparison.Ordinal))
                && (rest.Length == ProjectExtensionLength || !char.IsAsciiLetterOrDigit(rest[ProjectExtensionLength]))
                && ((lastTests >= segmentStart && lastTests + "Tests".Length <= at)
                    || (at - "Test".Length >= segmentStart && text.AsSpan(at - "Test".Length, "Test".Length).SequenceEqual("Test"))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <c>global.json</c>'s <c>test.runner</c> is the testing platform, as Saffron's own repository has it; then
    /// <c>dotnet test</c> takes <c>--solution</c>, otherwise the VSTest form takes the path bare.
    /// </summary>
    private static bool UsesTestingPlatform(MarkerFiles markers)
    {
        if (markers.Text("global.json") is not { } text)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("test", out JsonElement test) && test.ValueKind == JsonValueKind.Object
                && test.TryGetProperty("runner", out JsonElement runner) && runner.ValueKind == JsonValueKind.String
                && runner.GetString() == TestingPlatform;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // The second is what a text with half of a surrogate pair throws as it is read.
            return false;
        }
    }

    /// <summary>Whether <paramref name="text"/> holds <paramref name="name"/> with no name character either side of it.</summary>
    private static bool NamesLiterally(string? text, string name)
    {
        if (text is null)
        {
            return false;
        }

        for (int at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            int after = at + name.Length;
            if ((at == 0 || !IsNameCharacter(text[at - 1])) && (after == text.Length || !IsNameCharacter(text[after])))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNameCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-';

    // Node

    private static Dictionary<string, DetectedCommand> NodeRow(MarkerFiles markers)
    {
        if (!markers.Has("package.json"))
        {
            return [];
        }

        (string manager, string? install) = PackageManager(markers);
        HashSet<string> scripts = Scripts(markers.Text("package.json"));
        Dictionary<string, DetectedCommand> row = new(StringComparer.Ordinal);
        if (install is not null)
        {
            row[Install] = new(Install, install, manager);
        }

        if (scripts.Contains("build"))
        {
            row[Build] = new(Build, manager + " run build", manager);
        }

        string[] lints = [.. LintScripts.Where(scripts.Contains).Select(script => manager + " run " + script)];
        if (lints.Length > 0)
        {
            row[Lint] = new(Lint, string.Join(Join, lints), manager);
        }

        if (scripts.Contains("test"))
        {
            row[Test] = new(Test, manager + " test", manager);
        }

        return row;
    }

    /// <summary>
    /// The lockfile picks the manager. With none, a CI file may choose pnpm or yarn when it uses only one of them; otherwise
    /// npm. With no lockfile, the install neither needs nor writes one, so the check leaves no new file in the work tree
    /// (infosec over feature 0034, L-4): <c>npm install --no-package-lock</c> and <c>pnpm install --no-lockfile</c> ("don't
    /// read or generate a pnpm-lock.yaml file"). Yarn has no such template: Yarn 1's <c>--no-lockfile</c> is not an option of
    /// Yarn 2 and later, which detection cannot tell apart, and their <c>--immutable</c> fails when there is no lockfile to
    /// keep. So yarn with no lockfile has no <c>install</c> line, and its check runs the other stages on the work tree as it is.
    /// </summary>
    private static (string Manager, string? Install) PackageManager(MarkerFiles markers)
    {
        if (markers.Has("package-lock.json"))
        {
            return ("npm", "npm ci");
        }

        if (markers.Has("pnpm-lock.yaml"))
        {
            return ("pnpm", "pnpm install --frozen-lockfile");
        }

        if (markers.Has("yarn.lock"))
        {
            return ("yarn", "yarn install --immutable");
        }

        List<string?> ci = [.. markers.Workflows.Select(MarkerFiles.TextOf)];
        bool pnpm = ci.Any(text => text is not null && Matches(PnpmInCi(), text));
        bool yarn = ci.Any(text => text is not null && Matches(YarnInCi(), text));
        return (pnpm, yarn) switch
        {
            (true, false) => ("pnpm", "pnpm install --no-lockfile"),
            (false, true) => ("yarn", null),
            _ => ("npm", "npm install --no-package-lock"),
        };
    }

    /// <summary>The names in package.json's <c>scripts</c> whose value is text, leaving out npm's placeholder test.</summary>
    private static HashSet<string> Scripts(string? packageJson)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        if (packageJson is null)
        {
            return names;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(packageJson);
            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root
                || !root.TryGetProperty("scripts", out JsonElement scripts) || scripts.ValueKind != JsonValueKind.Object)
            {
                return names;
            }

            foreach (JsonProperty script in scripts.EnumerateObject())
            {
                if (script.Value.ValueKind == JsonValueKind.String
                    && !(script.Name == "test" && script.Value.GetString()?.Trim() == NpmPlaceholderTest))
                {
                    names.Add(script.Name);
                }
            }
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // The second is what a text with half of a surrogate pair throws as it is read.
            names.Clear();
        }

        return names;
    }

    // Cargo, Go, Python

    private static Dictionary<string, DetectedCommand> CargoRow(MarkerFiles markers) =>
        markers.Has("Cargo.toml")
            ? new(StringComparer.Ordinal) { [Build] = new(Build, "cargo build", "cargo"), [Test] = new(Test, "cargo test", "cargo") }
            : [];

    private static Dictionary<string, DetectedCommand> GoRow(MarkerFiles markers) =>
        markers.Has("go.mod")
            ? new(StringComparer.Ordinal)
            {
                [Build] = new(Build, "go build ./...", "go"),
                [Lint] = new(Lint, "go vet ./...", "go"),
                [Test] = new(Test, "go test ./...", "go"),
            }
            : [];

    private static Dictionary<string, DetectedCommand> PythonRow(MarkerFiles markers)
    {
        bool pytest = markers.Has("pytest.ini") || markers.HasPythonTests
            || PytestConfigs.Any(file => markers.Text(file)?.Contains("pytest", StringComparison.Ordinal) == true);
        if (!pytest)
        {
            return [];
        }

        DetectedCommand test = markers.Has("uv.lock") ? new(Test, "uv run pytest", "uv") : new(Test, "python -m pytest", "python");
        return new(StringComparer.Ordinal) { [Test] = test };
    }

    // Make

    /// <summary>
    /// The makefile make itself would read first. Its rule lines are found by <see cref="RuleTargets"/>; a recipe is never
    /// read. A <c>check</c> target's <c>make check</c> takes the place of the joined check.
    /// </summary>
    private static Dictionary<string, DetectedCommand> MakeRow(MarkerFiles markers)
    {
        if (MakefileNames.FirstOrDefault(markers.Has) is not { } makefile || markers.Text(makefile) is not { } text)
        {
            return [];
        }

        HashSet<string> targets = new(StringComparer.Ordinal);
        foreach (string line in text.Split('\n'))
        {
            targets.UnionWith(RuleTargets(line.TrimEnd('\r')).Where(target => target is Test or Check));
        }

        Dictionary<string, DetectedCommand> row = new(StringComparer.Ordinal);
        if (targets.Contains(Test))
        {
            row[Test] = new(Test, "make test", Make);
        }

        if (targets.Contains(Check))
        {
            row[Check] = new(Check, "make check", Make);
        }

        return row;
    }

    /// <summary>
    /// The targets of a rule line: at its start (a recipe starts with a tab) one or more words of
    /// <c>[A-Za-z0-9_./%-]</c> split by spaces or tabs, then <c>:</c> or <c>::</c> not followed by <c>=</c>, so
    /// <c>check := x</c> and <c>test ::= x</c> are variables. No targets for any other line. Linear in the line's length.
    /// </summary>
    internal static IReadOnlyList<string> RuleTargets(string line)
    {
        int colon = line.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || !IsTargetCharacter(line[0]))
        {
            return [];
        }

        int after = colon + 1;
        bool assignment = after < line.Length && (line[after] == '=' || (line[after] == ':' && after + 1 < line.Length && line[after + 1] == '='));
        ReadOnlySpan<char> head = line.AsSpan(0, colon);
        if (assignment || head.ContainsAnyExcept(TargetHeadCharacters))
        {
            return [];
        }

        return line[..colon].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
    }

    private static readonly SearchValues<char> TargetHeadCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_./%- \t");

    private static bool IsTargetCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '/' or '%' or '-';

    /// <summary>
    /// The only repository text a line may carry: a solution file's name (ADR 0074, point 2). Stricter than the ADR's
    /// <c>^[A-Za-z0-9._-]+\.slnx?$</c> in one way: the name may not start with <c>-</c> or <c>.</c>, so it can never be read as
    /// an option (<c>dotnet build -rf.sln</c> would be <c>-r f.sln</c>).
    /// </summary>
    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9._-]*\.slnx?\z", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex SafeSolutionName();

    [GeneratedRegex(@"pnpm/action-setup|\bpnpm\s+(?:install|i)\b|cache:\s*['""]?pnpm\b", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex PnpmInCi();

    [GeneratedRegex(@"\byarn\s+install\b|cache:\s*['""]?yarn\b", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex YarnInCi();
}
