using System.Text.RegularExpressions;
using Saffron.Core.Commands;

namespace Saffron.Core.Workflows;

/// <summary>
/// The failing tests a check's output names (feature 0028, AC-2; ADR 0069, point 2): one recogniser per runner format, run
/// over the output's end, cleaned as finished output is drawn. A runner that prints a test in more than one place is read so
/// that each test is named once: names are distinct, in the order the output first gives them. Heuristic: when nothing is
/// recognised, <see cref="Known"/> is false and the caller falls back to the exit code. The names are the project's
/// (confidential): never logged.
/// </summary>
/// <param name="Names">The failing tests' names, distinct, in order; at most <see cref="MostNames"/>, each at most <see cref="MostNameCharacters"/>.</param>
/// <param name="Known">True for an exit code of 0 (no failures), or when at least one failing test was recognised.</param>
public sealed partial record TestFailures(IReadOnlyList<string> Names, bool Known)
{
    /// <summary>The most names kept.</summary>
    public const int MostNames = 200;

    /// <summary>The longest a name is kept.</summary>
    public const int MostNameCharacters = 300;

    /// <summary>How much of the output's end is read: the check's own output is already a tail, so this only bounds the work.</summary>
    public const int MostScannedCharacters = 256 * 1024;

    private static readonly TestFailures None = new([], Known: true);

    private static readonly TestFailures Unknown = new([], Known: false);

    /// <summary>
    /// What <paramref name="output"/> says failed. An exit code of 0 has none, and knows it; a command that ran past its time
    /// (no exit code) knows nothing.
    /// </summary>
    public static TestFailures Of(int? exitCode, string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (exitCode == 0)
        {
            return None;
        }

        if (exitCode is null)
        {
            return Unknown;
        }

        IReadOnlyList<string> lines = OutputText.Lines(OutputText.Clean(EndOf(output), complete: true));
        List<(int Line, string Name)> found = [];
        foreach (Func<IReadOnlyList<string>, IEnumerable<(int, string)>> recogniser in Recognisers)
        {
            found.AddRange(recogniser(lines));
        }

        List<string> names = [.. found
            .OrderBy(entry => entry.Line)
            .Select(entry => Capped(entry.Name.Trim()))
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(MostNames)];
        return names.Count == 0 ? Unknown : new TestFailures(names, Known: true);
    }

    private static readonly Func<IReadOnlyList<string>, IEnumerable<(int, string)>>[] Recognisers =
    [
        lines => Each(lines, XunitFail()),
        lines => Each(lines, VsTestFailed()),
        lines => Each(lines, TestingPlatformFailed()),
        lines => Each(lines, PytestSummary()),
        lines => Each(lines, PytestVerbose()),
        JestAndVitest,
        lines => Each(lines, GoFail()),
        lines => Each(lines, CargoFailed()),
        NodeTap,
    ];

    /// <summary>The output's last <see cref="MostScannedCharacters"/>, from a line's start.</summary>
    private static string EndOf(string output)
    {
        if (output.Length <= MostScannedCharacters)
        {
            return output;
        }

        int start = output.Length - MostScannedCharacters;
        int lineStart = output.IndexOf('\n', start);
        return lineStart < 0 ? string.Empty : output[(lineStart + 1)..];
    }

    private static string Capped(string name)
    {
        if (name.Length <= MostNameCharacters)
        {
            return name;
        }

        int take = char.IsHighSurrogate(name[MostNameCharacters - 1]) ? MostNameCharacters - 1 : MostNameCharacters;
        return name[..take];
    }

    private static IEnumerable<(int, string)> Each(IReadOnlyList<string> lines, Regex pattern)
    {
        for (int index = 0; index < lines.Count; index++)
        {
            Match match = pattern.Match(lines[index]);
            if (match.Success)
            {
                yield return (index, match.Groups["name"].Value);
            }
        }
    }

    /// <summary>
    /// Jest and Vitest print a failed test's title under its file (✕ or ×) and again with its suite: "● suite › title" (Jest)
    /// or "FAIL file &gt; suite &gt; title" (Vitest). The fuller name is taken when the output has it, the titles otherwise.
    /// </summary>
    private static IEnumerable<(int, string)> JestAndVitest(IReadOnlyList<string> lines)
    {
        List<(int, string)> vitest = [.. Each(lines, VitestFail())];
        if (vitest.Count > 0)
        {
            return vitest;
        }

        List<(int, string)> jest = [.. Each(lines, JestHeading()).Where(entry => entry.Item2 is not ("Console" or "Test suite failed to run"))];
        return jest.Count > 0 ? jest : Each(lines, CrossedTitle());
    }

    /// <summary>TAP's "not ok N - name", but not a test marked TODO or SKIP, which is not a failure.</summary>
    private static IEnumerable<(int, string)> NodeTap(IReadOnlyList<string> lines) =>
        Each(lines, TapNotOk()).Where(entry => !TapDirective().IsMatch(entry.Item2));

    // xUnit's own runner: "[xUnit.net 00:00:00.41]     Namespace.Class.Method [FAIL]", or the line without the prefix.
    [GeneratedRegex(@"^(?:\[xUnit\.net [^\]]*\])?\s*(?<name>\S.*?)\s+\[FAIL\]\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex XunitFail();

    // dotnet test on VSTest: "  Failed Namespace.Class.Method [12 ms]", "[1 s]", "[< 1 ms]".
    [GeneratedRegex(@"^\s*Failed (?<name>\S.*?) \[(?:< ?)?\d[^\]]*\]\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VsTestFailed();

    // dotnet test on Microsoft.Testing.Platform: "failed Namespace.Class.Method (12ms)", "(1s 204ms)".
    [GeneratedRegex(@"^\s*failed (?<name>\S.*?) \((?:\d+[a-z]+ ?)+\)\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TestingPlatformFailed();

    // pytest's short summary: "FAILED tests/test_x.py::test_y - AssertionError: ...".
    [GeneratedRegex(@"^FAILED (?<name>\S+)(?: - .*)?\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PytestSummary();

    // pytest -v: "tests/test_x.py::test_y FAILED     [ 66%]".
    [GeneratedRegex(@"^(?<name>\S+::\S+) FAILED(?:\s+\[\s*\d+%\])?\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PytestVerbose();

    // Vitest: " FAIL  src/sum.test.ts > sum > adds".
    [GeneratedRegex(@"^\s*FAIL\s+(?<name>\S+ > .+?)\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VitestFail();

    // Jest: "  ● sum › adds 1 + 2".
    [GeneratedRegex(@"^\s*● (?<name>.+?)\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex JestHeading();

    // Jest "✕ title (5 ms)", Vitest "× title 3ms".
    [GeneratedRegex(@"^\s*[✕×] (?<name>.+?)(?:\s+\(\d+(?:\.\d+)? ?m?s\)|\s+\d+(?:\.\d+)?m?s)?\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CrossedTitle();

    // Go: "--- FAIL: TestParse (0.00s)", and a subtest indented.
    [GeneratedRegex(@"^\s*--- FAIL: (?<name>\S+) \([\d.]+s\)\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GoFail();

    // cargo test: "test tests::refuses ... FAILED".
    [GeneratedRegex(@"^test (?<name>\S+) \.\.\. FAILED\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CargoFailed();

    // node --test's TAP: "not ok 1 - refuses", a subtest indented.
    [GeneratedRegex(@"^\s*not ok \d+ - (?<name>.+?)\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TapNotOk();

    [GeneratedRegex(@"\s#\s*(?:TODO|SKIP)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TapDirective();
}
