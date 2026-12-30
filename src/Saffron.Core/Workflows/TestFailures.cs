using System.Globalization;
using System.Text.RegularExpressions;
using Saffron.Core.Commands;

namespace Saffron.Core.Workflows;

/// <summary>What a check's output reports less of than its baseline's (issue #60).</summary>
public enum RanLess
{
    /// <summary>Nothing.</summary>
    No,

    /// <summary>Test assemblies, packages, binaries, files or runs.</summary>
    Suites,

    /// <summary>Tests, from a runner that may lose some and not say so.</summary>
    Tests,
}

/// <summary>How much an output reports results for (issue #60), as numbers, so that two runs are compared without either's output (feature 0051, AC-17).</summary>
/// <param name="Suites">Test assemblies, packages, binaries, files or runs.</param>
/// <param name="NodeTests">Tests of Node's own runner.</param>
/// <param name="PlatformTests">Tests of the testing platform.</param>
public readonly record struct TestCounts(int Suites, int NodeTests, int PlatformTests)
{
    /// <summary>What <paramref name="output"/> reports; null when reading it ran out of time.</summary>
    public static TestCounts? Of(string output) => TestFailures.CountsOf(output);

    /// <summary>Whether, and in what, this reports less than <paramref name="baseline"/> did.</summary>
    public RanLess LessThan(TestCounts baseline) =>
        Suites < baseline.Suites ? RanLess.Suites
        : NodeTests < baseline.NodeTests || PlatformTests < baseline.PlatformTests ? RanLess.Tests
        : RanLess.No;
}

/// <summary>
/// The failing tests a check's output names (feature 0028, AC-2; ADR 0069, point 2), and whether that is known to be all of
/// them. Saffron never guesses a pass, so the names are <see cref="Known"/> only when the output accounts for every failure:
/// each runner seen printed its own count and it equals the names read for it (Go, which prints none, ties each failed test
/// to its package's FAIL line), nothing aborted (a crash, a collection or fixture error, a suite that failed to load, a
/// panic, a build that failed), the output was not cut, and the names are within <see cref="MostNames"/>. Anything else is
/// unknown, and the caller judges by the exit code. The names are the project's (confidential): never logged.
/// </summary>
/// <param name="Names">The failing tests' names, distinct, in the order the output first gives them; at most <see cref="MostNameCharacters"/> each.</param>
/// <param name="Known">True for an exit code of 0, or when the output accounts for every failure as above.</param>
public sealed partial record TestFailures(IReadOnlyList<string> Names, bool Known)
{
    /// <summary>The most names kept; a run with more is unknown.</summary>
    public const int MostNames = 200;

    /// <summary>The longest a name is kept.</summary>
    public const int MostNameCharacters = 300;

    private const int PatternMilliseconds = 1000;

    /// <summary>The width pytest draws its banners to when it has no terminal to ask.</summary>
    private const int PytestWidth = 80;

    private static readonly TestFailures None = new([], Known: true);

    private static readonly TestFailures Unknown = new([], Known: false);

    /// <summary>
    /// What <paramref name="output"/> says failed. An exit code of 0 has none, and knows it; a command that ran past its time
    /// (no exit code), or whose kept output was <paramref name="cut"/> from a longer one, knows nothing.
    /// </summary>
    public static TestFailures Of(int? exitCode, string output, bool cut = false)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (exitCode == 0)
        {
            return None;
        }

        if (exitCode is null || cut)
        {
            return Unknown;
        }

        return UnknownOnTimeout(() => Read(output).Failures());
    }

    /// <summary>
    /// Whether, and in what, <paramref name="own"/> reports results for less than <paramref name="baseline"/>: fewer suites, or fewer tests from
    /// a runner that may lose some and not say so (issue #60). Node says nothing when a test file is killed after one of its
    /// tests failed, nor does the testing platform when a test ends the app with its own code for a failed test.
    /// </summary>
    public static RanLess LessThan(string own, string baseline)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(baseline);
        return TestCounts.Of(own) is TestCounts now && TestCounts.Of(baseline) is TestCounts before ? now.LessThan(before) : RanLess.Suites;
    }

    /// <summary>
    /// Whether the output itself says the run did not go to its end (a kill, a crash, a run stopped at its first failure), rather
    /// than only that its failures cannot all be named.
    /// </summary>
    public static bool SaysCutShort(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            return Read(output).CutShort;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// How many test assemblies, packages, binaries, files or runs the output reports results for: a run that reports fewer
    /// than its baseline stopped early, and is not judged against it (<see cref="LessThan"/>).
    /// </summary>
    internal static int SuitesOf(string output) => Read(output).Suites;

    internal static TestCounts? CountsOf(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            Reading read = Read(output);
            return new TestCounts(read.Suites, read.NodeTests, read.PlatformTests);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Infosec LOW-1: a pattern that runs out of time reads as unknown, never as a crash or a guess.</summary>
    internal static TestFailures UnknownOnTimeout(Func<TestFailures> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            return read();
        }
        catch (RegexMatchTimeoutException)
        {
            return Unknown;
        }
    }

    private static Reading Read(string output)
    {
        Reading reading = new();

        // Infosec round 2, item 6: a Go fail line on a raw line with a lone carriage return or a cursor sequence before it
        // was drawn over, or draws over another; the cleaned output cannot be trusted for it, so the run is unknown.
        if (HiddenGoFail().IsMatch(output))
        {
            reading.Abort();
        }

        if (output.Split('\n').Any(HidesGoEnd))
        {
            reading.HiddenGoEnd();
        }

        foreach (string raw in OutputText.Lines(OutputText.Clean(output, complete: true)))
        {
            reading.Take(CutMarker().Replace(raw, string.Empty));
        }

        reading.End();
        return reading;
    }

    /// <summary>What a Go test logs, which Go indents and ends itself: its FAIL is the test's own word, never the end of the package.</summary>
    private static bool IsGoLog(string line) => line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t');

    /// <summary>A line a Go test logged that a carriage return drew over, so that its FAIL looks like Go's own once cleaned.</summary>
    private static bool HidesGoEnd(string raw) =>
        IsGoLog(raw) && raw.TrimEnd('\r').Contains('\r', StringComparison.Ordinal)
        && OutputText.Clean(raw, complete: true).TrimEnd().EndsWith("FAIL", StringComparison.Ordinal);

    private static string Capped(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Length <= MostNameCharacters)
        {
            return trimmed;
        }

        int take = char.IsHighSurrogate(trimmed[MostNameCharacters - 1]) ? MostNameCharacters - 1 : MostNameCharacters;
        return trimmed[..take];
    }

    /// <summary>Two counts together, at most <see cref="int.MaxValue"/> (infosec G-3).</summary>
    private static int Plus(int count, int more) => (int)Math.Min((long)count + more, int.MaxValue);

    /// <summary>The names one runner gave, and the failures it counted itself; a count of null when it printed none.</summary>
    private sealed class Runner
    {
        public List<(int Line, string Name)> Names { get; } = [];

        public int? Count { get; private set; }

        public void Add(int line, string name) => Names.Add((line, Capped(name)));

        public void Counted(int failed) => Count = Plus(Count ?? 0, failed);

        public int Distinct => Names.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count();

        /// <summary>The runner's names account for its failures: its count equals them, or it printed nothing of either.</summary>
        public bool Accounted => Count is int count ? count == Distinct : Names.Count == 0;
    }

    /// <summary>One pass over the cleaned lines, each runner's names and counts, and anything that means the run aborted.</summary>
    private sealed class Reading
    {
        private readonly Runner _dotnet = new();
        private readonly Runner _pytest = new();
        private readonly Runner _jest = new();
        private readonly Runner _vitest = new();
        private readonly Runner _cargo = new();
        private readonly Runner _nodeSpec = new();
        private readonly Runner _nodeTap = new();
        private readonly List<(int Line, string Name)> _go = [];
        private readonly List<(int Line, string Test)> _goPending = [];
        private int _line;
        private bool _aborted;
        private bool _cutShort;
        private bool _goUnaccounted;
        private bool _inPytestSummary;
        private bool _inTestPlatformSummary;
        private bool _inXunitSummary;
        private bool _cargoRerun;
        private bool _cargoTargetsFailed;
        private bool _strayGoFail;
        private bool _goSeen;
        private bool _goEnded;
        private bool _goEndHidden;
        private bool _cargoRunning;
        private bool _xunitRunning;
        private bool _platformSeen;
        private string? _jestFile;
        private string _previous = string.Empty;
        private int _pytestWidth = PytestWidth;

        /// <summary>The output says the run did not go to its end, rather than only that its failures cannot all be named.</summary>
        public bool CutShort => _cutShort;

        public int Suites { get; private set; }

        /// <summary>How many tests node's own summary counts.</summary>
        public int NodeTests { get; private set; }

        /// <summary>How many tests the testing platform's own summary counts.</summary>
        public int PlatformTests { get; private set; }

        public void Abort() => _aborted = true;

        public void HiddenGoEnd() => _goEndHidden = true;

        public void Take(string line)
        {
            int at = _line++;

            // Reviewer round 3, item 2: only output from the runners read here is accounted for; another runner's summary
            // means failures Saffron cannot name.
            _aborted |= UnreadRunner().IsMatch(line);
            _cutShort |= AbortMarker().IsMatch(line) || EndedBySignal().IsMatch(line);

            TakeDotnet(at, line);
            TakePytest(at, line);
            TakeJestAndVitest(at, line);
            TakeGo(at, line);
            TakeCargo(at, line);
            TakeNode(at, line);
            _previous = line;
        }

        public void End()
        {
            // A Go test whose package line never came: the run stopped before it.
            _cutShort |= _goPending.Count > 0;

            // Reviewer round 3, item 1: cargo's default fail-fast stops at the first test binary that failed, and says so
            // with no "N targets failed" at the end, which only --no-fail-fast prints.
            _cutShort |= _cargoRerun && !_cargoTargetsFailed;

            // Infosec round 3, C-1: Go fail text the line pattern did not read, in a Go run, may be a real fail line written
            // onto the end of a test's unterminated output. Outside a Go run it is another runner's text.
            _aborted |= _strayGoFail && _goSeen;
            _cutShort |= _goEndHidden && _goSeen;

            // Issue #60: a test binary or app that began and never printed its result was cut short.
            _cutShort |= _cargoRunning || _xunitRunning;
        }

        public TestFailures Failures()
        {
            // Node prints one reporter's summary; the other reporter's lines are a test's own output, never a failure.
            Runner node = _nodeSpec.Count is not null ? _nodeSpec : _nodeTap.Count is not null ? _nodeTap : _nodeSpec.Names.Count > 0 ? _nodeSpec : _nodeTap;
            Runner[] runners = [_dotnet, _pytest, _jest, _vitest, _cargo, node];
            if (_aborted || _cutShort || _goUnaccounted || !runners.All(runner => runner.Accounted))
            {
                return Unknown;
            }

            List<string> names = [.. runners.SelectMany(runner => runner.Names).Concat(_go)
                .OrderBy(entry => entry.Line)
                .Select(entry => entry.Name)
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)];
            return names.Count is 0 or > MostNames ? Unknown : new TestFailures(names, Known: true);
        }

        /// <summary>A count the output gives; one that does not fit is no count of a run that can be trusted to have ended (infosec G-3).</summary>
        private int Number(Group group)
        {
            if (!group.Success)
            {
                return 0;
            }

            if (int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                return number;
            }

            _cutShort = true;
            return int.MaxValue;
        }

        private void TakeDotnet(int at, string line)
        {
            // Infosec round 3, C-1: a "[FAIL]" line or a summary line that is not where xUnit writes it may be a real one
            // drawn after a test's unterminated output, or a test's own print; either way it is not accounted for.
            if ((line.EndsWith(" [FAIL]", StringComparison.Ordinal) && !XunitFail().IsMatch(line))
                || (!_inXunitSummary && XunitSummaryShaped().IsMatch(line)))
            {
                _aborted = true;
            }

            // Reviewer round 4, item 3: each test app's run begins again with xUnit's banner; only its own heading opens its
            // summaries.
            if (line.StartsWith("xUnit.net v3 In-Process Runner", StringComparison.Ordinal))
            {
                _inXunitSummary = false;
                _cutShort |= _xunitRunning;
                _xunitRunning = true;
            }

            // Issue #60: the testing platform says how each app and the whole run ended; only "a test failed" is accounted for.
            _cutShort |= PlatformRunEnded().IsMatch(line) || (_platformSeen && PlatformAppEnded().IsMatch(line));

            if (Match(XunitFail(), line) is Match fail)
            {
                _dotnet.Add(at, fail.Groups["name"].Value);
            }
            else if (Match(VsTestFailed(), line) is Match vsTest)
            {
                _dotnet.Add(at, vsTest.Groups["name"].Value);
            }
            else if (Match(TestingPlatformFailed(), line) is Match platform)
            {
                _dotnet.Add(at, platform.Groups["name"].Value);
            }
            else if (line == XunitSummaryHeading)
            {
                _inXunitSummary = true;
                _xunitRunning = false;
            }
            else if (_inXunitSummary && Match(XunitSummary(), line) is Match summary)
            {
                // xUnit's own runner, one line per assembly: an error is a failure outside any test (a fixture, a class).
                _aborted |= Number(summary.Groups["errors"]) > 0;
                _dotnet.Counted(Number(summary.Groups["failed"]));
                Suites = Plus(Suites, 1);
            }
            else if (Match(VsTestSummary(), line) is Match vsSummary)
            {
                _dotnet.Counted(Number(vsSummary.Groups["failed"]));
                Suites = Plus(Suites, 1);
            }
            else if (line.StartsWith("Running tests from ", StringComparison.Ordinal))
            {
                _platformSeen = true;
                Suites = Plus(Suites, 1);
            }
            else if (line.StartsWith("Test run summary:", StringComparison.Ordinal))
            {
                _inTestPlatformSummary = true;
            }
            else if (_inTestPlatformSummary && Match(TestingPlatformCount(), line) is Match count)
            {
                _dotnet.Counted(Number(count.Groups["failed"]));
            }
            else if (_inTestPlatformSummary && Match(TestingPlatformTotal(), line) is Match total)
            {
                PlatformTests = Plus(PlatformTests, Number(total.Groups["total"]));
            }
            else if (_inTestPlatformSummary && line.Trim().Length == 0)
            {
                _inTestPlatformSummary = false;
            }
        }

        private void TakePytest(int at, string line)
        {
            if (PytestBanner().IsMatch(line))
            {
                _inPytestSummary = line.Contains("short test summary info", StringComparison.Ordinal);
            }

            if (_inPytestSummary && Match(PytestSummary(), line) is Match summary)
            {
                _pytest.Add(at, summary.Groups["name"].Value);
            }
            else if (Match(PytestVerbose(), line) is Match verbose)
            {
                _pytest.Add(at, verbose.Groups["name"].Value);
            }

            if (PytestOwnBanner().IsMatch(line))
            {
                _pytestWidth = line.Length;
            }

            _aborted |= (_inPytestSummary && line.StartsWith("ERROR ", StringComparison.Ordinal)) || PytestVerboseError().IsMatch(line);

            // pytest's banner is as wide as its others, or wider when its text leaves no room; a test's "!!! careful !!!" is not.
            _cutShort |= PytestStopped().IsMatch(line) || (line.Length >= _pytestWidth && PytestExclaimed().IsMatch(line));

            if (Match(PytestResult(), line) is Match result)
            {
                string parts = result.Groups["parts"].Value;
                _aborted |= PytestErrors().IsMatch(parts);
                _pytest.Counted(Match(PytestFailed(), parts) is Match failed ? Number(failed.Groups["n"]) : 0);
                Suites = Plus(Suites, 1);
                _inPytestSummary = false;
            }
        }

        private void TakeJestAndVitest(int at, string line)
        {
            if (Match(JestFile(), line) is Match file)
            {
                _jestFile = file.Groups["state"].Value == "FAIL" ? file.Groups["file"].Value : null;
            }
            else if (Match(JestHeading(), line) is Match heading)
            {
                string title = heading.Groups["name"].Value;
                if (title == "Test suite failed to run")
                {
                    _aborted = true;
                }
                else if (title != "Console")
                {
                    _jest.Add(at, _jestFile is null ? title : _jestFile + " › " + title);
                }
            }
            else if (Match(JestTests(), line) is Match tests)
            {
                _jest.Counted(Number(tests.Groups["failed"]));
            }
            else if (Match(JestSuites(), line) is Match suites)
            {
                // Issue #60: a file in no count did not run (--bail). A skipped file is counted, though Jest says "2 of 3" for it too.
                _cutShort |= !AddsUp(suites);
                Suites = Plus(Suites, Number(suites.Groups["total"]));
            }
            else if (VitestSuiteFailed().IsMatch(line))
            {
                _aborted = true;
            }
            else if (Match(VitestFail(), line) is Match vitest)
            {
                _vitest.Add(at, vitest.Groups["name"].Value);
            }
            else if (Match(VitestTests(), line) is Match vitestTests)
            {
                _cutShort |= !AddsUp(vitestTests);
                _vitest.Counted(Number(vitestTests.Groups["failed"]));
            }
            else if (Match(VitestFiles(), line) is Match files)
            {
                _cutShort |= !AddsUp(files);
                Suites = Plus(Suites, Number(files.Groups["total"]));
            }
        }

        /// <summary>Whether a summary's counts, failed, passed, skipped and the rest, make up its total.</summary>
        private bool AddsUp(Match summary)
        {
            long sum = 0;
            foreach (Capture count in summary.Groups["count"].Captures)
            {
                if (!int.TryParse(count.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                {
                    return false;
                }

                sum += number;
            }

            return sum == Number(summary.Groups["total"]);
        }

        private void TakeGo(int at, string line)
        {
            if (Match(GoFail(), line) is Match fail)
            {
                _goEnded = false;
                _goPending.Add((at, fail.Groups["name"].Value));
            }
            else if (line.Contains("--- FAIL: ", StringComparison.Ordinal))
            {
                _strayGoFail = true;
            }
            else if (GoBuildFailed().IsMatch(line))
            {
                _aborted = true;
            }
            else if (GoPanic().IsMatch(line) || GoSignal().IsMatch(line))
            {
                _cutShort = true;
            }
            else if (GoBinaryFailed().IsMatch(line))
            {
                _goEnded = true;
            }
            else if (Match(GoPackageFailed(), line) is Match package)
            {
                _goSeen = true;
                // Each failed package names at least one failed test; its tests are the ones printed since the last package.
                // Issue #60: a test binary that ran to its end prints FAIL after them; one a test killed or exited does not.
                // A passing test that printed with no line end has that FAIL written after its text ("doneFAIL"): the line right
                // before the package's is taken for it, unless a test logged it: a known failure's "want PASS, got FAIL" is not the
                // end. A test that prints such a line itself, not indented, and calls os.Exit then goes unseen.
                _goUnaccounted |= _goPending.Count == 0;
                _cutShort |= !_goEnded && (IsGoLog(_previous) || !_previous.TrimEnd().EndsWith("FAIL", StringComparison.Ordinal));
                _goEnded = false;
                _go.AddRange(_goPending.Select(entry => (entry.Line, Capped(package.Groups["package"].Value + " " + entry.Test))));
                _goPending.Clear();
                Suites = Plus(Suites, 1);
            }
            else if (GoPackagePassed().IsMatch(line))
            {
                _goSeen = true;
                _goUnaccounted |= _goPending.Count > 0;
                _goPending.Clear();
                Suites = Plus(Suites, 1);
            }
        }

        private void TakeCargo(int at, string line)
        {
            if (Match(CargoFailed(), line) is Match fail)
            {
                _cargo.Add(at, fail.Groups["name"].Value);
            }
            else if (CargoRunning().IsMatch(line))
            {
                _cutShort |= _cargoRunning;
                _cargoRunning = true;
            }
            else if (CargoCrashed().IsMatch(line))
            {
                _cutShort = true;
            }
            else if (Match(CargoResult(), line) is Match result)
            {
                _cargoRunning = false;
                _cargo.Counted(Number(result.Groups["failed"]));
                Suites = Plus(Suites, 1);
            }
            else if (line.StartsWith("error: test failed, to rerun pass ", StringComparison.Ordinal))
            {
                _cargoRerun = true;
            }
            else if (CargoTargetsFailed().IsMatch(line))
            {
                _cargoTargetsFailed = true;
            }
        }

        private void TakeNode(int at, string line)
        {
            // Issue #60: node names a test file itself when its process ended badly before a test in it failed.
            _cutShort |= NodeFileFailed().IsMatch(line);

            if (Match(NodeSpecFailed(), line) is Match spec)
            {
                _nodeSpec.Add(at, spec.Groups["name"].Value);
            }
            else if (Match(TapNotOk(), line) is Match tap && !TapDirective().IsMatch(tap.Groups["name"].Value))
            {
                _nodeTap.Add(at, tap.Groups["name"].Value);
            }
            else if (Match(NodeCount(), line) is Match count)
            {
                Runner runner = count.Groups["mark"].Value == "ℹ" ? _nodeSpec : _nodeTap;
                int value = Number(count.Groups["n"]);
                switch (count.Groups["what"].Value)
                {
                    case "fail":
                        runner.Counted(value);
                        Suites = Plus(Suites, 1);
                        break;
                    case "tests":
                        NodeTests = Plus(NodeTests, value);
                        break;
                    case "cancelled":
                        // A test cancelled (a timeout, a parent that failed first) has no result to compare.
                        _cutShort |= value > 0;
                        break;
                    default:
                        break;
                }
            }
        }

        private static Match? Match(Regex pattern, string line)
        {
            Match match = pattern.Match(line);
            return match.Success ? match : null;
        }
    }

    /// <summary>The line xUnit's own runner prints before its summaries; only lines after it are read as summaries (reviewer round 3, item 4).</summary>
    private const string XunitSummaryHeading = "=== TEST EXECUTION SUMMARY ===";

    // A Go fail line after a lone carriage return or an escape sequence on its raw line: it draws over, or is drawn over by,
    // what the cleaned output shows. Plain text before it is a test's own print, which the line patterns do not read.
    [GeneratedRegex(@"(?:\r(?!\n)|\u001b)[^\n]*--- FAIL: ", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex HiddenGoFail();

    // Anything shaped like one of xUnit's per-assembly summaries, at any indent.
    [GeneratedRegex(@"Total: [0-9]+, Errors: [0-9]+, Failed: [0-9]+", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex XunitSummaryShaped();

    // Runners Saffron does not read, by their failing summaries: unittest, mocha, rspec, Maven and Gradle.
    [GeneratedRegex(@"^FAILED \(|^\s*[0-9]+ failing\s*$|^[0-9]+ examples?, [1-9][0-9]* failures?|BUILD FAILURE|^BUILD FAILED|Tests run: [0-9]+, Failures: (?:[1-9]|[0-9]+, Errors: [1-9])|^[0-9]+ tests completed, [0-9]+ failed", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex UnreadRunner();

    // How pytest says it stopped: its banner with one of its own texts, "!!!! stopping after 1 failures !!!!" (-x, --maxfail),
    // "!!!! KeyboardInterrupt !!!!", "!!!! _pytest.outcomes.Exit: … !!!!", "!!!! Interrupted: 1 error during collection !!!!";
    // its own crash, which faulthandler writes onto the end of the progress line; and an xdist worker that died,
    // "F[gw0] node down: Not properly terminated".
    [GeneratedRegex(@"^!+ (?:stopping after [0-9]+ failures?|KeyboardInterrupt|_pytest\.outcomes\.Exit|\S*Interrupted: ).*!$|Fatal Python error: |^INTERNALERROR>|\[gw[0-9]+\] node down: ", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestStopped();

    // The same banner with any other text, a plugin's: read only at the width of pytest's own.
    [GeneratedRegex(@"^!+ .+ !+$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestExclaimed();

    // A banner no run with a failure is without: its length is the terminal's width as pytest takes it.
    [GeneratedRegex(@"^=+ (?:FAILURES|short test summary info) =+$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestOwnBanner();

    // cargo --no-fail-fast's end: "error: 2 targets failed:".
    [GeneratedRegex(@"^error: [0-9]+ targets? failed:", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CargoTargetsFailed();

    // OutputText's cut line ends "…1,046 more characters": never part of a name.
    [GeneratedRegex(@"…[0-9,]+ more characters$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CutMarker();

    [GeneratedRegex(@"Catastrophic failure|\[FATAL ERROR\]|[Tt]est host process crashed|Test Run Aborted|test run was aborted", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex AbortMarker();

    // Issue #60: make, bash or sh saying that a program it ran was ended by a signal, or by a code of 124 or more, which it then
    // turned into its own 1 or 2: "make: *** [Makefile:2: check] Killed", "make: *** [Makefile:2: check] Error 137",
    // "check.sh: line 2: 4021 Killed   python3 lint.py", "Killed". A shell's "Terminated" is not read: it says so of a
    // background program the check stopped itself and waited for.
    [GeneratedRegex(@"^(?:\S.*: line [0-9]+:\s+[0-9]+ )?(?:Killed|Aborted|Hangup|Segmentation fault|Bus error|Illegal instruction|Floating point exception|Trace/breakpoint trap|Bad system call)(?:\s+\(core dumped\))?(?:\s{2,}.*|\s*)$|^g?make(?:\[[0-9]+\])?: \*\*\* \[[^\]]*\] (?:(?:Killed|Terminated|Aborted|Hangup|Segmentation fault|Bus error|Illegal instruction|Floating point exception|Trace/breakpoint trap|Bad system call)(?:\s+\(core dumped\))?|Error (?:12[4-9]|1[3-9][0-9]|2[0-9][0-9]))\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex EndedBySignal();

    // xUnit's own runner: "    Namespace.Class.Method [FAIL]", or under VSTest "[xUnit.net 00:00:00.41]     Namespace.Class.Method [FAIL]".
    [GeneratedRegex(@"^(?:\[xUnit\.net [^\]]*\]\s+|    )(?<name>[\w.`+<>]+(?:\(.*\))?) \[FAIL\]$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex XunitFail();

    // "   Saffron.Core.Tests  Total: 5, Errors: 0, Failed: 3, Skipped: 0, Not Run: 0, Time: 0.361s".
    [GeneratedRegex(@"^   \S+\s+Total: [0-9]+, Errors: (?<errors>[0-9]+), Failed: (?<failed>[0-9]+),", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex XunitSummary();

    // dotnet test on VSTest: "  Failed Namespace.Class.Method [12 ms]", "[1 s]", "[< 1 ms]".
    [GeneratedRegex(@"^\s*Failed (?<name>\S.*?) \[(?:< ?)?[0-9][^\]]*\]\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VsTestFailed();

    // "Failed!  - Failed:     2, Passed:   148, Skipped:     0, Total:   150, Duration: 1 s - X.dll (net11.0)".
    [GeneratedRegex(@"^\s*(?:Failed|Passed)!\s+-\s+Failed:\s+(?<failed>[0-9]+),", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VsTestSummary();

    // dotnet test on Microsoft.Testing.Platform: "failed Namespace.Class.Method (12ms)", "(1s 204ms)".
    [GeneratedRegex(@"^\s*failed (?<name>\S.*?) \((?:[0-9]+[a-z]+ ?)+\)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex TestingPlatformFailed();

    // Under "Test run summary:": "  failed: 3".
    [GeneratedRegex(@"^\s+failed: (?<failed>[0-9]+)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex TestingPlatformCount();

    // Under "Test run summary:": "  total: 5".
    [GeneratedRegex(@"^\s+total: (?<total>[0-9]+)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex TestingPlatformTotal();

    // The testing platform's end of a run, unless it says a test failed (2): "Test run completed with non-success exit code: 3.".
    [GeneratedRegex(@"^Test run completed with non-success exit code: (?!2\.)|^Test run summary: (?!Failed!|Passed!)", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PlatformRunEnded();

    // The same for one test app: "Exit code: 137".
    [GeneratedRegex(@"^Exit code: (?!2\s*$)", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PlatformAppEnded();

    // pytest's section banners: "==== short test summary info ====".
    [GeneratedRegex(@"^=+ .+ =+$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestBanner();

    // In the short summary: "FAILED tests/test_x.py::test_y - AssertionError: ...". A node id has "::".
    [GeneratedRegex(@"^FAILED (?<name>\S+::\S+?)(?: - .*)?\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestSummary();

    // pytest -v: "tests/test_x.py::test_y FAILED     [ 66%]".
    [GeneratedRegex(@"^(?<name>\S+::\S+) FAILED(?:\s+\[\s*[0-9]+%\])?\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestVerbose();

    [GeneratedRegex(@"^\S+::\S+ ERROR(?:\s+\[\s*[0-9]+%\])?\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestVerboseError();

    // "===== 2 failed, 2 passed, 1 error in 0.02s =====", or without the rules under -q.
    [GeneratedRegex(@"^=*\s*(?<parts>[0-9]+ \w+(?:, [0-9]+ \w+)*) in [0-9.]+s(?: \([^)]*\))?\s*=*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestResult();

    [GeneratedRegex(@"(?<n>[0-9]+) failed", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestFailed();

    [GeneratedRegex(@"[1-9][0-9]* errors?\b", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex PytestErrors();

    // Jest: "FAIL ./sum.test.js", "PASS ./sub.test.js".
    [GeneratedRegex(@"^(?<state>FAIL|PASS) (?<file>[^\s>]+)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex JestFile();

    // Jest: "  ● sum › adds 1 + 2"; a test's own console output is indented further.
    [GeneratedRegex(@"^  ● (?<name>.+?)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex JestHeading();

    // "Tests:       2 failed, 1 passed, 3 total".
    [GeneratedRegex(@"^Tests:\s+(?:(?<failed>[0-9]+) failed)?.*[0-9]+ total", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex JestTests();

    // "Test Suites: 2 failed, 2 total"; "1 failed, 1 skipped, 2 of 3 total" when not every file ran.
    [GeneratedRegex(@"^Test Suites:\s+(?:(?<count>[0-9]+) [a-z]+, )*(?:[0-9]+ of )?(?<total>[0-9]+) total", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex JestSuites();

    // Vitest: " FAIL  src/sum.test.ts > sum > adds".
    [GeneratedRegex(@"^\s*FAIL\s+(?<name>\S+ > .+?)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VitestFail();

    // Vitest, a file that did not load: " FAIL  src/x.test.ts [ src/x.test.ts ]", or its heading "Failed Suites 1".
    [GeneratedRegex(@"^\s*FAIL\s+\S+ \[ |Failed Suites [0-9]+|Unhandled Errors", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VitestSuiteFailed();

    // "      Tests  1 failed | 1 passed (2)", with "2 expected fail", "1 skipped" and "1 todo" when there are any.
    [GeneratedRegex(@"^\s*Tests\s{2,}(?=(?:(?<failed>[0-9]+) failed)?)(?:(?<count>[0-9]+) [a-z ]+?(?: \| | (?=\()))*\((?<total>[0-9]+)\)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VitestTests();

    // " Test Files  1 failed (1)".
    [GeneratedRegex(@"^\s*Test Files\s{2,}(?:(?<count>[0-9]+) [a-z ]+?(?: \| | (?=\()))*\((?<total>[0-9]+)\)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex VitestFiles();

    // Go: "--- FAIL: TestParse (0.00s)", and a subtest indented.
    [GeneratedRegex(@"^\s*--- FAIL: (?<name>\S+) \([0-9.]+s\)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoFail();

    // "FAIL	example.com/demo/alpha	0.002s".
    [GeneratedRegex(@"^FAIL\t(?<package>\S+)\t[0-9.]+s\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoPackageFailed();

    // "ok  	example.com/demo/alpha	0.002s", "(cached)".
    [GeneratedRegex(@"^ok  \t\S+\t", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoPackagePassed();

    // "FAIL	example.com/demo/gamma [build failed]", "[setup failed]".
    [GeneratedRegex(@"^FAIL\t\S+ \[(?:build|setup) failed\]", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoBuildFailed();

    // A test binary that panicked stopped every test after it: "panic: assignment to entry in nil map".
    [GeneratedRegex(@"^panic: ", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoPanic();

    // The bare FAIL a failed test binary prints as it ends, before its package's line.
    [GeneratedRegex(@"^FAIL\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoBinaryFailed();

    // go test, of a test binary a signal ended: "signal: killed".
    [GeneratedRegex(@"^signal: ", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex GoSignal();

    // cargo test, as each test binary begins: "running 3 tests".
    [GeneratedRegex(@"^running [0-9]+ tests?\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CargoRunning();

    // cargo test, under "Caused by:", of a test binary that ended by a signal or with a code other than 101.
    [GeneratedRegex(@"^\s*process didn't exit successfully: ", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CargoCrashed();

    // cargo test: "test tests::refuses ... FAILED".
    [GeneratedRegex(@"^test (?<name>\S+) \.\.\. FAILED\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CargoFailed();

    // "test result: FAILED. 1 passed; 1 failed; 0 ignored; …", one per test binary.
    [GeneratedRegex(@"^test result: (?:ok|FAILED)\. [0-9]+ passed; (?<failed>[0-9]+) failed;", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex CargoResult();

    // node --test, of a file whose process ended badly: "  'test failed'" (spec), "  error: 'test failed'" (TAP).
    [GeneratedRegex(@"^\s+(?:error: )?'test failed'\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex NodeFileFailed();

    // node --test's spec reporter: "✖ refuses (0.58ms)", a subtest indented; "✖ failing tests:" has no time.
    [GeneratedRegex(@"^\s*✖ (?<name>.+?) \([0-9.]+ms\)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex NodeSpecFailed();

    // node --test's TAP: "not ok 1 - refuses", a subtest indented.
    [GeneratedRegex(@"^\s*not ok [0-9]+ - (?<name>.+?)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex TapNotOk();

    [GeneratedRegex(@"\s#\s*(?:TODO|SKIP)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, PatternMilliseconds)]
    private static partial Regex TapDirective();

    // node's summary: "ℹ fail 3" (spec) or "# fail 3" (TAP); "tests" and "cancelled" likewise.
    [GeneratedRegex(@"^(?<mark>ℹ|#) (?<what>tests|fail|cancelled) (?<n>[0-9]+)\s*$", RegexOptions.CultureInvariant, PatternMilliseconds)]
    private static partial Regex NodeCount();
}
