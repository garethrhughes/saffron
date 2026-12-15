using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0028, AC-2: the failing test names Saffron recognises in a check's output, one recogniser per runner format, each
/// against output as the runner prints it. A name printed in more than one place is counted once.
/// </summary>
public sealed class TestFailuresTests
{
    /// <summary>xUnit v3 on VSTest: the runner's own [FAIL] line, then dotnet test's "Failed ... [12 ms]" for the same test.</summary>
    private const string XunitOnVsTest = """
          Determining projects to restore...
          All projects are up-to-date for restore.
          Saffron.Core.Tests -> /src/tests/Saffron.Core.Tests/bin/Debug/net11.0/Saffron.Core.Tests.dll
        Test run for /src/tests/Saffron.Core.Tests/bin/Debug/net11.0/Saffron.Core.Tests.dll (.NETCoreApp,Version=v11.0)
        A total of 1 test files matched the specified pattern.
        [xUnit.net 00:00:00.41]     Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value [FAIL]
        [xUnit.net 00:00:00.42]     Saffron.Core.Tests.Workflows.ParserTests.Reads_a_loop(rounds: 3) [FAIL]
          Failed Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value [12 ms]
          Error Message:
           Shouldly.ShouldAssertException : value
            should be
        2
            but was
        3
          Failed Saffron.Core.Tests.Workflows.ParserTests.Reads_a_loop(rounds: 3) [3 ms]

        Failed!  - Failed:     2, Passed:   148, Skipped:     0, Total:   150, Duration: 1 s - Saffron.Core.Tests.dll (net11.0)
        """;

    /// <summary>xUnit v3 on Microsoft.Testing.Platform (<c>dotnet test --solution</c>): "failed name (12ms)", and its summary.</summary>
    private const string XunitOnMtp = """
        Running tests from /src/tests/Saffron.Core.Tests/bin/Debug/net11.0/Saffron.Core.Tests.dll (net11.0|x64)
        failed Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value (12ms)
          Shouldly.ShouldAssertException : value
              should be
          2
              but was
          3
          Stack Trace:
             at Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value() in /src/tests/ParserTests.cs:line 40
        failed Saffron.Core.Tests.Workflows.WalkerTests.Ends_a_loop (1s 204ms)
        /src/tests/Saffron.Core.Tests/bin/Debug/net11.0/Saffron.Core.Tests.dll (net11.0|x64) failed with 2 error(s) (1s 532ms)
        Exit code: 2
          Standard output:
        Test run summary: Failed! - /src/tests/Saffron.Core.Tests/bin/Debug/net11.0/Saffron.Core.Tests.dll (net11.0|x64)
          total: 150
          failed: 2
          succeeded: 148
          skipped: 0
          duration: 2s 001ms
        """;

    /// <summary>pytest -rf: the verbose line and the short summary name the same test.</summary>
    private const string Pytest = """
        ============================= test session starts ==============================
        platform linux -- Python 3.12.3, pytest-8.3.3, pluggy-1.5.0
        collected 3 items

        tests/test_parse.py::test_reads PASSED                                   [ 33%]
        tests/test_parse.py::test_refuses FAILED                                 [ 66%]
        tests/test_parse.py::test_cases[a-1] FAILED                              [100%]

        =================================== FAILURES ===================================
        _________________________________ test_refuses _________________________________

            def test_refuses():
        >       assert parse("x") == 2
        E       AssertionError: assert 3 == 2

        tests/test_parse.py:9: AssertionError
        =========================== short test summary info ============================
        FAILED tests/test_parse.py::test_refuses - AssertionError: assert 3 == 2
        FAILED tests/test_parse.py::test_cases[a-1] - assert False
        ========================= 2 failed, 1 passed in 0.05s ==========================
        """;

    /// <summary>Jest --verbose: the file, the ✕ line, then the ● heading of the same test with its suite.</summary>
    private const string Jest = """
        FAIL src/sum.test.js
          sum
            ✓ adds 1 + 1 (2 ms)
            ✕ adds 1 + 2 to equal 3 (5 ms)

          ● sum › adds 1 + 2 to equal 3

            expect(received).toBe(expected) // Object.is equality

            Expected: 3
            Received: 4

          ● Console

            console.log
              hello

        Test Suites: 1 failed, 1 total
        Tests:       1 failed, 1 passed, 2 total
        """;

    /// <summary>Jest with no ● heading (a run cut short): the ✕ titles are what there is.</summary>
    private const string JestTitlesOnly = """
        FAIL src/sum.test.js
          sum
            ✕ adds 1 + 2 to equal 3 (5 ms)
            ✕ subtracts (1 ms)
        """;

    /// <summary>Vitest's default reporter: the × lines under the file, then "FAIL file > suite > title" for the same tests.</summary>
    private const string Vitest = """
         ❯ src/sum.test.ts (2 tests | 1 failed) 6ms
           × sum > adds 1 + 2 3ms
             → expected 4 to be 3 // Object.is equality

        ⎯⎯⎯⎯⎯⎯⎯ Failed Tests 1 ⎯⎯⎯⎯⎯⎯⎯

         FAIL  src/sum.test.ts > sum > adds 1 + 2
        AssertionError: expected 4 to be 3 // Object.is equality

         Test Files  1 failed (1)
              Tests  1 failed | 1 passed (2)
        """;

    private const string Go = """
        === RUN   TestParse
        === RUN   TestParse/empty
            parse_test.go:12: got 3, want 2
        --- FAIL: TestParse (0.00s)
            --- FAIL: TestParse/empty (0.00s)
        === RUN   TestWalk
        --- PASS: TestWalk (0.00s)
        FAIL
        FAIL	example.com/saffron/parse	0.004s
        FAIL
        """;

    /// <summary>cargo test: the "... FAILED" line, then the failures section, which names the test twice more.</summary>
    private const string Cargo = """
        running 2 tests
        test tests::adds ... ok
        test tests::refuses ... FAILED

        failures:

        ---- tests::refuses stdout ----
        thread 'tests::refuses' panicked at src/lib.rs:12:9:
        assertion `left == right` failed

        failures:
            tests::refuses

        test result: FAILED. 1 passed; 1 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
        """;

    /// <summary>node --test with the TAP reporter: a subtest that failed, its parent, and a TODO, which is not a failure.</summary>
    private const string NodeTap = """
        TAP version 13
        # Subtest: parse
            # Subtest: refuses
            not ok 1 - refuses
              ---
              duration_ms: 0.8
              failureType: 'testCodeFailure'
              ...
            1..1
        not ok 1 - parse
          ---
          duration_ms: 1.9
          ...
        # Subtest: later
        not ok 2 - later # TODO
        ok 3 - reads
        1..3
        # tests 3
        # fail 2
        """;

    [Fact]
    public void An_exit_code_of_0_has_no_failures_and_knows_it()
    {
        TestFailures.Of(0, XunitOnVsTest).ShouldBe(new TestFailures([], Known: true), TestFailuresComparer.Instance);
    }

    [Fact]
    public void XUnit_on_VSTest_names_each_test_once_from_its_FAIL_and_Failed_lines()
    {
        TestFailures.Of(1, XunitOnVsTest).Names.ShouldBe(
            ["Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value", "Saffron.Core.Tests.Workflows.ParserTests.Reads_a_loop(rounds: 3)"]);
    }

    [Fact]
    public void Dotnet_test_on_the_testing_platform_names_each_failed_test_and_not_its_summary()
    {
        TestFailures.Of(2, XunitOnMtp).ShouldBe(
            new TestFailures(["Saffron.Core.Tests.Workflows.ParserTests.Refuses_a_bad_value", "Saffron.Core.Tests.Workflows.WalkerTests.Ends_a_loop"], Known: true),
            TestFailuresComparer.Instance);
    }

    [Fact]
    public void Pytest_names_each_node_once_from_its_verbose_and_summary_lines()
    {
        TestFailures.Of(1, Pytest).Names.ShouldBe(["tests/test_parse.py::test_refuses", "tests/test_parse.py::test_cases[a-1]"]);
    }

    [Fact]
    public void Jest_names_a_test_by_its_suite_and_title_once_and_not_its_console_heading()
    {
        TestFailures.Of(1, Jest).Names.ShouldBe(["sum › adds 1 + 2 to equal 3"]);
    }

    [Fact]
    public void Jest_without_headings_names_its_crossed_titles()
    {
        TestFailures.Of(1, JestTitlesOnly).Names.ShouldBe(["adds 1 + 2 to equal 3", "subtracts"]);
    }

    [Fact]
    public void Vitest_names_a_test_once_by_its_file_suite_and_title()
    {
        TestFailures.Of(1, Vitest).Names.ShouldBe(["src/sum.test.ts > sum > adds 1 + 2"]);
    }

    [Fact]
    public void Go_names_each_failed_test_and_subtest_but_not_the_package()
    {
        TestFailures.Of(1, Go).Names.ShouldBe(["TestParse", "TestParse/empty"]);
    }

    [Fact]
    public void Cargo_names_a_failed_test_once()
    {
        TestFailures.Of(101, Cargo).Names.ShouldBe(["tests::refuses"]);
    }

    [Fact]
    public void Node_test_names_each_not_ok_test_but_not_a_todo()
    {
        TestFailures.Of(1, NodeTap).Names.ShouldBe(["refuses", "parse"]);
    }

    [Fact]
    public void Output_with_no_test_it_knows_has_no_names_and_says_so()
    {
        TestFailures.Of(1, "error: build failed\nsomething went wrong\n").ShouldBe(new TestFailures([], Known: false), TestFailuresComparer.Instance);
    }

    [Fact]
    public void A_command_that_timed_out_knows_nothing_about_its_failures()
    {
        TestFailures.Of(null, Go).Known.ShouldBeFalse();
    }

    [Fact]
    public void Terminal_colours_are_not_part_of_a_name()
    {
        TestFailures.Of(1, "\u001b[31m--- FAIL: TestParse (0.00s)\u001b[0m\n").Names.ShouldBe(["TestParse"]);
    }

    [Fact]
    public void A_hidden_character_in_a_name_is_drawn_not_kept()
    {
        TestFailures.Of(1, "--- FAIL: TestPa‮rse (0.00s)\n").Names.ShouldBe(["TestPa\\u{202E}rse"]);
    }

    [Fact]
    public void Names_are_kept_to_their_limit_in_number_and_length()
    {
        string many = string.Concat(Enumerable.Range(0, TestFailures.MostNames + 5).Select(index => $"--- FAIL: Test{index} (0.00s)\n"));
        string longName = "--- FAIL: Test" + new string('x', TestFailures.MostNameCharacters + 50) + " (0.00s)\n";

        TestFailures.Of(1, many).Names.Count.ShouldBe(TestFailures.MostNames);
        TestFailures.Of(1, longName).Names.ShouldHaveSingleItem().Length.ShouldBe(TestFailures.MostNameCharacters);
    }

    [Fact]
    public void Only_the_end_of_a_very_long_output_is_read()
    {
        string early = "--- FAIL: TestEarly (0.00s)\n";
        string filler = new('.', TestFailures.MostScannedCharacters);
        string late = "\n--- FAIL: TestLate (0.00s)\n";

        TestFailures.Of(1, early + filler + late).Names.ShouldBe(["TestLate"]);
    }

    private sealed class TestFailuresComparer : IEqualityComparer<TestFailures>
    {
        public static readonly TestFailuresComparer Instance = new();

        public bool Equals(TestFailures? x, TestFailures? y) => x is not null && y is not null && x.Known == y.Known && x.Names.SequenceEqual(y.Names);

        public int GetHashCode(TestFailures obj) => 0;
    }
}
