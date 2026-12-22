using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0028, AC-2 (round 2; ADR 0069, point 2): the failing tests Saffron recognises in a check's output, and when it
/// knows that is all of them. Saffron never guesses a pass: the names are known only when the runner's own summary accounts
/// for every failure, nothing aborted, and the output was not cut. The samples in <c>TestOutputs</c> are real output, each
/// captured from its runner (xUnit v3's in-process runner and the testing platform, pytest, node --test, go test, cargo test
/// and Jest), with paths shortened.
/// </summary>
public sealed class TestFailuresTests
{
    private static string Sample(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", "TestOutputs", name + ".txt"));

    private static TestFailures Known(params string[] names) => new(names, Known: true);

    private static readonly TestFailures Unknown = new([], Known: false);

    // --- Real output that accounts for every failure

    [Fact]
    public void XUnit_v3s_own_runner_names_every_failed_test_its_summary_counts()
    {
        // The passing test printed "[FAIL] not ok 9 - fake FAILED …" to the console; it is not a failure.
        TestFailures.Of(1, Sample("xunit-v3-in-process")).ShouldBe(
            Known(
                "Saffron.Core.Tests.TempSampleFailTests.Throws_on_purpose",
                "Saffron.Core.Tests.TempSampleFailTests.Adds_two_numbers",
                "Saffron.Core.Tests.TempSampleFailTests.A_theory(value: 2)"),
            Comparer.Instance);
    }

    [Fact]
    public void Dotnet_test_on_the_testing_platform_names_every_failed_test_its_summary_counts()
    {
        TestFailures.Of(2, Sample("xunit-v3-mtp")).ShouldBe(
            Known(
                "Saffron.Core.Tests.TempSampleFailTests.Throws_on_purpose",
                "Saffron.Core.Tests.TempSampleFailTests.Adds_two_numbers",
                "Saffron.Core.Tests.TempSampleFailTests.A_theory(value: 2)"),
            Comparer.Instance);
    }

    [Fact]
    public void Pytest_names_its_short_summary_and_not_a_passing_tests_printed_FAILED_line()
    {
        TestFailures.Of(1, Sample("pytest-failures")).ShouldBe(Known("tests/test_parse.py::test_refuses", "tests/test_parse.py::test_cases[2]"), Comparer.Instance);
    }

    [Fact]
    public void Pytest_verbose_names_the_same_tests()
    {
        TestFailures.Of(1, Sample("pytest-verbose")).ShouldBe(Known("tests/test_parse.py::test_refuses", "tests/test_parse.py::test_cases[2]"), Comparer.Instance);
    }

    [Fact]
    public void Node_tests_spec_reporter_names_its_failures_and_not_a_passing_tests_not_ok_line()
    {
        TestFailures.Of(1, Sample("node-spec")).ShouldBe(Known("refuses", "parse", "adds"), Comparer.Instance);
    }

    [Fact]
    public void Node_tests_tap_reporter_names_the_same_failures_and_not_a_todo()
    {
        TestFailures.Of(1, Sample("node-tap")).ShouldBe(Known("refuses", "parse", "adds"), Comparer.Instance);
    }

    [Fact]
    public void Go_names_each_failed_test_with_its_package_so_two_packages_do_not_collide()
    {
        // Go prints no count; a test that prints "--- FAIL:" itself is named too, which can only add a failure.
        TestFailures.Of(1, Sample("go-two-packages")).ShouldBe(
            Known(
                "example.com/demo/alpha TestFake",
                "example.com/demo/alpha TestParse",
                "example.com/demo/alpha TestParse/empty",
                "example.com/demo/beta TestParse"),
            Comparer.Instance);
    }

    [Fact]
    public void Go_verbose_names_the_same_tests()
    {
        TestFailures.Of(1, Sample("go-verbose")).Names.ShouldBe(["example.com/demo/alpha TestFake", "example.com/demo/alpha TestParse", "example.com/demo/alpha TestParse/empty"]);
    }

    [Fact]
    public void Cargo_names_every_failed_test_its_results_count()
    {
        TestFailures.Of(101, Sample("cargo-no-fail-fast")).ShouldBe(Known("tests::refuses", "integrates"), Comparer.Instance);
    }

    [Fact]
    public void Jest_names_each_test_with_its_file_so_two_files_do_not_collide_and_not_a_console_heading()
    {
        TestFailures.Of(1, Sample("jest-two-files")).ShouldBe(
            Known("./other.test.js › sum › adds 1 + 2", "./sum.test.js › sum › adds 1 + 2"), Comparer.Instance);
    }

    [Fact]
    public void Vitest_names_each_test_by_its_file_suite_and_title()
    {
        TestFailures.Of(1, Vitest).ShouldBe(Known("src/sum.test.ts > sum > adds 1 + 2"), Comparer.Instance);
    }

    // --- Output that does not account for its failures is unknown

    [Theory]
    [InlineData("pytest-fixture-error")]
    [InlineData("pytest-collection-error")]
    [InlineData("go-build-failed")]
    [InlineData("go-panic")]
    [InlineData("jest-suite-failed-to-run")]
    public void A_run_that_aborted_or_errored_outside_a_test_is_unknown(string sample)
    {
        TestFailures.Of(1, Sample(sample)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("xunit-v3-in-process", "Failed: 3,", "Failed: 4,")]
    [InlineData("xunit-v3-mtp", "  failed: 3", "  failed: 4")]
    [InlineData("pytest-failures", "2 failed, 2 passed", "3 failed, 2 passed")]
    [InlineData("node-spec", "ℹ fail 3", "ℹ fail 4")]
    [InlineData("node-tap", "# fail 3", "# fail 4")]
    [InlineData("cargo-no-fail-fast", "1 passed; 1 failed;", "1 passed; 2 failed;")]
    [InlineData("jest-two-files", "Tests:       2 failed", "Tests:       3 failed")]
    public void A_runner_whose_own_count_disagrees_with_the_names_is_unknown(string sample, string count, string other)
    {
        TestFailures.Of(1, Sample(sample).Replace(count, other, StringComparison.Ordinal)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("xunit-v3-in-process", "=== TEST EXECUTION SUMMARY ===")]
    [InlineData("xunit-v3-mtp", "Test run summary: Failed!")]
    [InlineData("node-spec", "ℹ fail 3")]
    [InlineData("cargo-no-fail-fast", "test result: FAILED. 1 passed; 1 failed")]
    public void Names_with_no_count_from_their_runner_are_unknown(string sample, string summary)
    {
        // A run that stopped before its summary: the names may not be all of them.
        string output = Sample(sample);
        TestFailures.Of(1, output[..output.IndexOf(summary, StringComparison.Ordinal)]).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("Catastrophic failure: System.InvalidOperationException: the runner stopped")]
    [InlineData("[FATAL ERROR] System.InvalidOperationException")]
    [InlineData("The active test run was aborted. Reason: Test host process crashed")]
    [InlineData("Test host process crashed with exit code 134")]
    public void A_dotnet_run_with_an_abort_marker_is_unknown(string marker)
    {
        TestFailures.Of(1, Sample("xunit-v3-in-process") + marker + "\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void An_xunit_summary_with_errors_outside_a_test_is_unknown()
    {
        TestFailures.Of(1, Sample("xunit-v3-in-process").Replace("Errors: 0,", "Errors: 1,", StringComparison.Ordinal)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_node_run_with_a_cancelled_test_is_unknown()
    {
        TestFailures.Of(1, Sample("node-spec").Replace("ℹ cancelled 0", "ℹ cancelled 1", StringComparison.Ordinal)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_vitest_suite_that_failed_to_load_is_unknown()
    {
        TestFailures.Of(1, VitestSuiteFailed).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Unittests_summary_is_not_a_test_name()
    {
        TestFailures.Of(1, "Ran 3 tests in 0.001s\n\nFAILED (failures=3)\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Output_that_was_cut_is_unknown()
    {
        TestFailures.Of(1, Sample("xunit-v3-in-process"), cut: true).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void More_failures_than_Saffron_keeps_are_unknown()
    {
        int count = TestFailures.MostNames + 1;
        string many = string.Concat(Enumerable.Range(0, count).Select(index => $"test t{index} ... FAILED\n"))
            + $"\ntest result: FAILED. 0 passed; {count} failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n";

        TestFailures.Of(101, many).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Output_with_no_runner_it_knows_is_unknown()
    {
        TestFailures.Of(1, "error: build failed\nsomething went wrong\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_recogniser_that_runs_out_of_time_is_unknown()
    {
        // Infosec LOW-1: a pattern's time limit is never a crash, and never a guess.
        TestFailures.UnknownOnTimeout(() => throw new System.Text.RegularExpressions.RegexMatchTimeoutException()).ShouldBe(Unknown, Comparer.Instance);
    }

    // --- Round 3: fail-fast, unread runners, and each guard alone

    [Fact]
    public void Cargo_stopping_at_its_first_failing_test_binary_is_unknown()
    {
        // Reviewer round 3, item 1: cargo's default fail-fast never ran the binaries after the first that failed.
        TestFailures.Of(101, Sample("cargo-stops-early")).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("pytest-then-unittest")]
    [InlineData("mocha")]
    [InlineData("rspec")]
    [InlineData("maven")]
    [InlineData("gradle")]
    public void A_runner_Saffron_does_not_read_beside_one_it_does_is_unknown(string unread)
    {
        // Reviewer round 3, item 2: only output from recognised runners is accounted for; any other runner's summary
        // means failures Saffron cannot name.
        string output = unread == "pytest-then-unittest" ? Sample(unread) : Sample("pytest-failures") + Unread(unread);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_package_that_failed_with_no_failed_test_is_unknown()
    {
        // TestMain exited non-zero, or a test called os.Exit: the package failed and named no test.
        TestFailures.Of(1, "--- FAIL: TestA (0.00s)\nFAIL\nFAIL\texample.com/a\t0.01s\nFAIL\nFAIL\texample.com/b\t0.01s\nFAIL\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_failed_test_in_a_package_that_passed_is_unknown()
    {
        TestFailures.Of(1, "--- FAIL: TestFake (0.00s)\nok  \texample.com/b\t0.01s\n--- FAIL: TestA (0.00s)\nFAIL\nFAIL\texample.com/a\t0.01s\nFAIL\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_failed_test_whose_package_line_never_came_is_unknown_beside_another_runner()
    {
        TestFailures.Of(101, Cargo("test tests::refuses ... FAILED") + "--- FAIL: TestA (0.00s)\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_fail_line_that_is_not_at_the_start_of_its_line_is_unknown()
    {
        // Infosec round 2, item 6: a line drawn over by a carriage return or a cursor sequence, which the cleaned output hides.
        TestFailures.Of(1, "--- FAIL: TestA (0.00s)\nhidden\r--- FAIL: TestB (0.00s)\nFAIL\nFAIL\texample.com/a\t0.01s\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_vitest_file_that_failed_to_load_beside_failing_tests_is_unknown()
    {
        string both = Vitest.Replace(" Test Files  1 failed (1)", " Test Files  2 failed (2)", StringComparison.Ordinal)
            + "\n⎯⎯⎯⎯⎯⎯ Failed Suites 1 ⎯⎯⎯⎯⎯⎯⎯\n\n FAIL  src/broken.test.ts [ src/broken.test.ts ]\nError: Cannot find module './missing'\n";

        TestFailures.Of(1, both).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_pytest_error_line_in_the_short_summary_alone_is_unknown()
    {
        string output = Sample("pytest-failures").Replace(
            "FAILED tests/test_parse.py::test_cases[2]\n", "FAILED tests/test_parse.py::test_cases[2]\nERROR tests/test_parse.py::test_uses_db - RuntimeError\n", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("!!!!!!!!!!!!!!!!!!!! Interrupted: 1 error during collection !!!!!!!!!!!!!!!!!!!!")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!! stopping after 1 failures !!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    public void A_pytest_run_that_was_interrupted_or_stopped_early_alone_is_unknown(string marker)
    {
        string output = Sample("pytest-failures").Replace(
            "=========================== short test summary info", marker + "\n=========================== short test summary info", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void An_xunit_summary_a_test_printed_is_not_counted_and_makes_the_run_unknown()
    {
        // Reviewer round 3, item 4: a test printed a summary line for an assembly that never ran. Infosec round 3, C-1: a
        // summary-shaped line before the heading is something Saffron cannot account for.
        string output = Sample("xunit-v3-in-process").Replace(
            "  Finished:", "   Other.Tests  Total: 9, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 0.100s\n  Finished:", StringComparison.Ordinal);

        (TestFailures.SuitesOf(output), TestFailures.Of(1, output).Known).ShouldBe((1, false));
    }

    [Fact]
    public void An_xunit_fail_line_xunit_did_not_write_makes_the_run_unknown()
    {
        // Infosec round 3, C-1: a line ending " [FAIL]" that is not at xUnit's indent may be a real one drawn after a test's
        // unterminated output.
        string output = Sample("xunit-v3-in-process").Replace(
            "[FAIL] not ok 9", "      Fake.Printed.Name [FAIL]\n[FAIL] not ok 9", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_fail_line_after_a_tests_unterminated_output_is_unknown()
    {
        // Infosec round 3, C-1: Go wrote its fail line onto the end of a test's own output, so the line patterns miss it.
        string output = "--- FAIL: TestA (0.00s)\nprinted without a line end--- FAIL: TestB (0.00s)\nFAIL\nFAIL\texample.com/a\t0.01s\nFAIL\n";

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Go_fail_text_inside_another_runners_output_is_not_read()
    {
        // The xUnit sample's passing test prints "--- FAIL: TestFake (0.00s)" mid-line; with no Go package line it is text.
        TestFailures.Of(1, Sample("xunit-v3-in-process")).Known.ShouldBeTrue();
    }

    [Fact]
    public void A_passing_unittest_stage_beside_pytest_failures_stays_known()
    {
        // Reviewer round 4, item 2: unittest's "Ran N tests" is printed by a passing run too.
        string output = Sample("pytest-failures") + "..\n----------------------------------------------------------------------\nRan 2 tests in 0.000s\n\nOK\n";

        TestFailures.Of(1, output).ShouldBe(Known("tests/test_parse.py::test_refuses", "tests/test_parse.py::test_cases[2]"), Comparer.Instance);
    }

    [Fact]
    public void Each_xunit_test_app_reads_only_its_own_summary()
    {
        // Reviewer round 4, item 3: a check runs each test app in turn; a line the second app's test printed before its
        // own heading is not read as a summary of the first.
        string first = "xUnit.net v3 In-Process Runner v4.0.3+384aa7f0b4 (64-bit .NET 11.0.0)\n  Starting:    A.Tests\n  Finished:    A.Tests\n"
            + "=== TEST EXECUTION SUMMARY ===\n   A.Tests  Total: 2, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 0.100s\n";
        string second = Sample("xunit-v3-in-process").Replace(
            "  Finished:", "   Other.Tests  Total: 9, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 0.100s\n  Finished:", StringComparison.Ordinal);

        TestFailures.SuitesOf(first + second).ShouldBe(2);
    }

    [Fact]
    public void A_passing_test_that_prints_build_failed_mid_line_stays_known()
    {
        // Reviewer round 5, item 4: Gradle's "BUILD FAILED" starts its line; the same words inside a test's print are not it.
        string output = Sample("pytest-failures").Replace(
            "=========================== short test summary info",
            "log: retried after BUILD FAILED in the stub\n=========================== short test summary info",
            StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Known("tests/test_parse.py::test_refuses", "tests/test_parse.py::test_cases[2]"), Comparer.Instance);
    }

    /// <summary>A failing summary from a runner Saffron does not read, as each prints it.</summary>
    private static string Unread(string runner) => runner switch
    {
        "mocha" => "\n  2 passing (8ms)\n  1 failing\n\n  1) parse\n       refuses:\n     AssertionError: expected 3 to equal 4\n",
        "rspec" => "\nFailures:\n\n  1) Parser refuses\n     Failure/Error: expect(parse).to eq(4)\n\nFinished in 0.01 seconds\n3 examples, 1 failure\n",
        "maven" => "[ERROR] Tests run: 3, Failures: 1, Errors: 0, Skipped: 0\n[INFO] BUILD FAILURE\n",
        "gradle" => "ParserTest > refuses() FAILED\n\n3 tests completed, 1 failed\n\nFAILURE: Build failed with an exception.\n\nBUILD FAILED in 2s\n",
        _ => throw new ArgumentOutOfRangeException(nameof(runner)),
    };

    // --- Issue #60: a run that was cut short, as each runner says it (samples recorded from the runners)

    [Theory]
    [InlineData("go-killed")]
    [InlineData("go-exited")]
    [InlineData("node-file-killed-spec")]
    [InlineData("node-file-killed-tap")]
    [InlineData("pytest-exit-called")]
    [InlineData("pytest-interrupted")]
    [InlineData("pytest-worker-lost")]
    [InlineData("jest-bailed")]
    [InlineData("jest-worker-lost")]
    [InlineData("vitest-bailed")]
    [InlineData("vitest-worker-lost")]
    [InlineData("mtp-killed")]
    public void A_run_that_was_cut_short_is_unknown(string sample)
    {
        TestFailures.Of(1, Sample(sample)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("pytest-then-make-killed")]
    [InlineData("pytest-then-bash-killed")]
    [InlineData("pytest-then-sh-killed")]
    public void A_program_that_make_or_a_shell_says_a_signal_ended_makes_the_run_unknown(string sample)
    {
        // The stage after the tests was killed, and the wrapper turned its 137 into an ordinary 1 or 2.
        TestFailures.Of(2, Sample(sample)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("make: *** [Makefile:4: s] Segmentation fault (core dumped)", false)]
    [InlineData("make[1]: *** [Makefile:6: e] Error 139", false)]
    [InlineData("make: *** [Makefile:6: e] Error 127", false)]
    [InlineData("Segmentation fault (core dumped)", false)]
    [InlineData("check.sh: line 2: 3750889 Aborted                 (core dumped) python3 lint.py", false)]
    [InlineData("make: *** [Makefile:8: n] Error 1", true)]
    [InlineData("make: *** [Makefile:10: m] Error 2", true)]
    [InlineData("make: *** [Makefile:10: test] Error 101", true)]
    [InlineData("the worker was Killed by the test, as it should be", true)]
    [InlineData("make: *** [Makefile:4: s] Terminated", false)]
    [InlineData("Terminated", true)]
    [InlineData("check.sh: line 4: 3750889 Terminated              python3 -m http.server", true)]
    public void Only_a_wrappers_own_line_about_a_signal_counts(string line, bool known)
    {
        TestFailures.Of(2, Sample("pytest-known-failure") + line + "\n").Known.ShouldBe(known);
    }

    [Theory]
    [InlineData("cargo-aborted", "")]
    [InlineData("cargo-aborted", "running 3 tests\n")]
    [InlineData("cargo-exited-101", "")]
    public void A_cargo_test_binary_that_ended_before_its_result_is_unknown(string sample, string without)
    {
        // Beside another binary's known failure, which its own count accounts for. An exit code of 101 has no "Caused by".
        string output = Sample(sample);
        output = without.Length == 0 ? output : output.Replace(without, string.Empty, StringComparison.Ordinal);

        TestFailures.Of(101, Cargo("test tests::refuses ... FAILED") + output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("still workingFAIL\n", true)]
    [InlineData("still workingFAIL\nmore\n", false)]
    [InlineData("still working\n", false)]
    public void A_go_test_that_printed_with_no_line_end_does_not_hide_the_end_of_its_package(string end, bool known)
    {
        // Go writes its FAIL straight after a passing test's own text; only the line right before the package's counts so.
        TestFailures.Of(1, "--- FAIL: TestA (0.00s)\n" + end + "FAIL\tdemo\t0.01s\nFAIL\n").Known.ShouldBe(known);
    }

    [Theory]
    [InlineData("!!! careful !!!", true)]
    [InlineData("we saw it stopping after 2 failures, and Interrupted: by hand", true)]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!! the plugin says no more of this !!!!!!!!!!!!!!!!!!!!!!!!!", false)]
    [InlineData("! the plugin says no more of this, and says it at such a length that no room is left !", false)]
    [InlineData("!!!!! KeyboardInterrupt !!!!!", false)]
    [InlineData("!!!!! xdist.dsession.Interrupted: stopping after 1 failures !!!!!", false)]
    public void Only_pytests_own_banner_says_it_stopped(string line, bool known)
    {
        // Its own is as wide as its other banners, 80 here, or says one of its own texts.
        TestFailures.Of(1, Sample("pytest-known-failure") + line + "\n").Known.ShouldBe(known);
    }

    [Fact]
    public void A_pytest_banner_is_measured_by_the_width_of_its_others()
    {
        string narrow = Sample("pytest-known-failure").Replace("=========================== short test summary info ============================", "======= short test summary info ========", StringComparison.Ordinal);

        TestFailures.Of(1, narrow + "!!!!!!!!!! the plugin says no !!!!!!!!!!!\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Another_programs_exit_code_line_is_not_the_testing_platforms()
    {
        TestFailures.Of(1, "Exit code: 1\n" + Sample("pytest-known-failure")).Known.ShouldBeTrue();
    }

    [Fact]
    public void A_vitest_file_in_no_count_did_not_run()
    {
        string output = Sample("vitest-complete").Replace("1 failed | 1 passed (2)", "1 failed | 1 passed (3)", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    // --- Infosec G-3: numbers are ASCII digits; one that does not fit makes the run unknown, and never throws

    [Theory]
    [InlineData("xunit-v3-in-process", "Failed: 3,")]
    [InlineData("xunit-v3-in-process", "Errors: 0,")]
    [InlineData("mtp-complete", "  failed: 1")]
    [InlineData("mtp-complete", "  total: 3")]
    [InlineData("pytest-known-failure", "1 failed, 2 passed")]
    [InlineData("node-complete", "ℹ fail 1")]
    [InlineData("node-complete", "ℹ tests 4")]
    [InlineData("node-complete", "ℹ cancelled 0")]
    [InlineData("cargo-no-fail-fast", "1 passed; 1 failed;")]
    [InlineData("jest-two-files", "2 failed, 2 total")]
    [InlineData("jest-two-files", "Tests:       2 failed")]
    [InlineData("vitest-complete", "1 failed | 3 passed (4)")]
    [InlineData("vitest-complete", "1 failed | 1 passed (2)")]
    public void A_count_that_does_not_fit_or_is_not_in_ascii_digits_is_unknown_or_unread(string sample, string count)
    {
        string output = Sample(sample);
        output.ShouldContain(count);
        string huge = output.Replace(count, System.Text.RegularExpressions.Regex.Replace(count, "[0-9]+", "99999999999"), StringComparison.Ordinal);
        string arabic = output.Replace(count, System.Text.RegularExpressions.Regex.Replace(count, "[0-9]", "\u0663"), StringComparison.Ordinal);

        TestFailures.Of(1, huge).ShouldBe(Unknown, Comparer.Instance);
        Should.NotThrow(() => TestFailures.Of(1, arabic));
        Should.NotThrow(() => (TestFailures.LessThan(huge, output), TestFailures.LessThan(output, huge), TestFailures.LessThan(arabic, output)));
    }

    [Fact]
    public void Counts_that_fit_alone_but_not_together_saturate()
    {
        const string Half = "2000000000";
        string twice = string.Concat(Enumerable.Repeat($"ℹ tests {Half}\nℹ fail {Half}\nTest Suites: {Half} failed, {Half} total\nTest Suites: {Half} failed, {Half} passed, {Half} total\n Test Files  {Half} failed | {Half} passed (2)\nTest run summary: Failed!\n  total: {Half}\n  failed: {Half}\n\n", 2));

        TestFailures.Of(1, twice).ShouldBe(Unknown, Comparer.Instance);
        TestFailures.LessThan(twice, Sample("node-complete")).ShouldBe(RanLess.No);
        TestFailures.LessThan(Sample("node-complete"), twice).ShouldNotBe(RanLess.No);
    }

    [Theory]
    [InlineData("go-exited-message-one")]
    [InlineData("go-exited-message-sub")]
    [InlineData("go-exited-message-lines")]
    [InlineData("go-exited-message-output")]
    public void A_known_go_failure_whose_message_ends_in_FAIL_does_not_hide_a_test_that_exited(string sample)
    {
        // TestB called os.Exit, so TestC's new failure never ran. What a test logs is indented and its line ended by Go itself.
        TestFailures.Of(1, Sample(sample)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("0%\r")]
    [InlineData("0%\u001b[2K\u001b[1G")]
    public void A_go_message_drawn_over_from_the_start_of_its_line_does_not_hide_it_either(string drawn)
    {
        string output = Sample("go-exited-message-one").Replace("want PASS, got FAIL", drawn + "FAIL", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_go_run_whose_tests_print_dots_is_read()
    {
        TestFailures.Of(1, Sample("go-dots")).ShouldBe(Known("demo TestA"), Comparer.Instance);
    }

    [Fact]
    public void A_go_run_killed_after_another_run_ended_is_unknown()
    {
        // The FAIL that ends the first go test is not the second package's.
        TestFailures.Of(1, Sample("go-two-packages") + Sample("go-exited")).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void An_xunit_test_app_that_ended_before_its_summary_is_unknown()
    {
        // A check that runs its test apps in turn: the last one was killed before it named a failure.
        const string Killed = "xUnit.net v3 In-Process Runner v4.0.3+384aa7f0b4 (64-bit .NET 11.0.0)\n  Starting:    B.Tests\n";

        TestFailures.Of(1, Sample("xunit-v3-in-process") + Killed).ShouldBe(Unknown, Comparer.Instance);
        TestFailures.Of(1, Killed + Sample("xunit-v3-in-process")).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("Exit code: 2", "Exit code: 8")]
    [InlineData("non-success exit code: 2.", "non-success exit code: 3.")]
    [InlineData("Test run summary: Failed!", "Test run summary: Aborted!")]
    public void A_testing_platform_app_that_did_not_end_with_failed_tests_is_unknown(string from, string to)
    {
        string output = Sample("mtp-complete");
        output.ShouldContain(from);

        TestFailures.Of(2, output.Replace(from, to, StringComparison.Ordinal)).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void A_last_cargo_test_binary_with_no_result_is_unknown()
    {
        TestFailures.Of(101, Cargo("test tests::refuses ... FAILED") + "running 3 tests\n").ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("FFatal Python error: Segmentation fault")]
    [InlineData("INTERNALERROR> Traceback (most recent call last):")]
    public void A_pytest_process_that_crashed_is_unknown(string line)
    {
        // faulthandler writes onto the end of the progress line.
        TestFailures.Of(1, line + "\n" + Sample("pytest-known-failure")).ShouldBe(Unknown, Comparer.Instance);
    }

    [Theory]
    [InlineData("Test Suites: 1 failed, 1 skipped, 2 total")]
    [InlineData("Test Suites: 1 failed, 1 skipped, 1 passed, 2 of 3 total")]
    public void A_jest_run_with_a_skipped_file_ran_to_its_end(string suites)
    {
        // Jest prints "2 of 3 total" for a skipped file too: only a file that is in no count did not run.
        string output = Sample("jest-two-files").Replace("Test Suites: 2 failed, 2 total", suites, StringComparison.Ordinal);

        TestFailures.Of(1, output).Known.ShouldBeTrue();
    }

    [Fact]
    public void A_vitest_run_with_skipped_todo_and_expected_failures_ran_to_its_end()
    {
        string output = Sample("vitest-complete").Replace(
            "1 failed | 3 passed (4)", "1 failed | 3 passed | 2 expected fail | 1 skipped | 1 todo (8)", StringComparison.Ordinal);

        TestFailures.Of(1, output).ShouldBe(Known("a.test.mjs > s > A"), Comparer.Instance);
    }

    // --- Exit codes, cleaning and limits

    [Fact]
    public void An_exit_code_of_0_has_no_failures_and_knows_it_whatever_it_prints()
    {
        TestFailures.Of(0, "ok 1 - x\nnot ok 9 - fake\n    Fake.Name [FAIL]\nFAILED tests/x.py::y\n").ShouldBe(Known(), Comparer.Instance);
    }

    [Fact]
    public void A_command_that_timed_out_knows_nothing_about_its_failures()
    {
        TestFailures.Of(null, Sample("cargo-no-fail-fast")).ShouldBe(Unknown, Comparer.Instance);
    }

    [Fact]
    public void Terminal_colours_are_not_part_of_a_name()
    {
        TestFailures.Of(101, Cargo("\u001b[31mtest tests::refuses ... FAILED\u001b[0m")).Names.ShouldBe(["tests::refuses"]);
    }

    [Fact]
    public void A_hidden_character_in_a_name_is_drawn_not_kept()
    {
        TestFailures.Of(101, Cargo("test tests::re‮fuses ... FAILED")).Names.ShouldBe(["tests::re\\u{202E}fuses"]);
    }

    [Fact]
    public void A_long_name_is_kept_to_its_limit_without_the_cut_lines_marker()
    {
        // A line over 2,000 characters is drawn cut, ending "…N more characters"; that is not the name.
        string name = "tests/a.py::" + new string('x', 2100);
        string output = "=== short test summary info ===\nFAILED " + name + "\n=== 1 failed in 0.01s ===\n";

        string kept = TestFailures.Of(1, output).Names.ShouldHaveSingleItem();

        (kept.Length, kept.Contains("more characters", StringComparison.Ordinal)).ShouldBe((TestFailures.MostNameCharacters, false));
    }

    [Fact]
    public void The_suites_a_run_reports_are_counted_so_a_run_that_stopped_early_can_be_told()
    {
        (TestFailures.SuitesOf(Sample("cargo-no-fail-fast")), TestFailures.SuitesOf(Sample("cargo-stops-early"))).ShouldBe((3, 1));
    }

    /// <summary>One failed cargo test line, with its result.</summary>
    private static string Cargo(string line) =>
        "running 1 test\n" + line + "\n\ntest result: FAILED. 0 passed; 1 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n";

    /// <summary>Vitest's default reporter (hand-written: Vitest is not installed where the samples were captured).</summary>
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

    /// <summary>Vitest when a test file fails to load: no test in it ran.</summary>
    private const string VitestSuiteFailed = """
         ❯ src/broken.test.ts (0 test)

        ⎯⎯⎯⎯⎯⎯ Failed Suites 1 ⎯⎯⎯⎯⎯⎯⎯

         FAIL  src/broken.test.ts [ src/broken.test.ts ]
        Error: Cannot find module './missing'

         Test Files  1 failed (1)
              Tests  no tests
        """;

    private sealed class Comparer : IEqualityComparer<TestFailures>
    {
        public static readonly Comparer Instance = new();

        public bool Equals(TestFailures? x, TestFailures? y) => x is not null && y is not null && x.Known == y.Known && x.Names.SequenceEqual(y.Names);

        public int GetHashCode(TestFailures obj) => 0;
    }
}
