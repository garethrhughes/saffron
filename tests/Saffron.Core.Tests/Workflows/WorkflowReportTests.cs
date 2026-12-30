using System.Text.Json;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0016, section 8 and AC-9: the report's name and content, each execution in order with its round, outcome and returned fields.</summary>
public sealed class WorkflowReportTests
{
    private static readonly DateOnly Day = new(2026, 12, 8);

    [Fact]
    public void The_file_is_named_by_the_date_and_the_last_eight_of_the_thread_id_its_random_part() =>
        WorkflowReport.FileName(Day, "0193a1b2c3d4e5f6a7b8c9d0e1f2a3b4").ShouldBe("2026-12-08-e1f2a3b4.md");

    [Fact]
    public void Two_threads_started_in_the_same_millisecond_get_different_names() =>
        WorkflowReport.FileName(Day, "0193a1b2c3d47000a7b8c9d0e1f2a3b4").ShouldNotBe(WorkflowReport.FileName(Day, "0193a1b2c3d47000a7b8c9d055667788"));

    [Fact]
    public void A_skip_with_a_line_says_it_at_the_top_and_under_its_outcome()
    {
        // ADR 0064, point 2: the report says that no tests ran.
        ReportExecution[] executions = [new("check", "run", 1, "skipped", null, "No check command; no tests ran.")];

        WorkflowReport.Compose("Build with review", Day, executions).ShouldBe("""
            No check command; no tests ran.

            # Build with review

            2026-12-08

            ## 1. check (round 1)

            run, skipped

            No check command; no tests ran.

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_skips_line_follows_the_headline_once_however_many_rounds_skipped()
    {
        // Infosec of 697f054, L-1: the headline stays the first line.
        ReportExecution[] executions =
        [
            new("check", "run", 1, "skipped", null, "No check command; no tests ran."),
            new("check", "run", 2, "skipped", null, "No check command; no tests ran."),
        ];

        WorkflowReport.Compose("Feature cycle", Day, executions, "Security review: approved, no tests ran").Split('\n')[..4]
            .ShouldBe(["Security review: approved, no tests ran", "", "No check command; no tests ran.", ""]);
    }

    /// <summary>Feature 0051, AC-15: why a check ran twice is nothing the reader must know first.</summary>
    [Fact]
    public void A_note_that_is_not_said_first_stands_under_its_execution_alone()
    {
        string report = WorkflowReport.Compose("Checked", Day, [new("check", "run", 1, "completed", null, "Run again.") { IsSaidFirst = false }]);

        report.ShouldStartWith("# Checked\n");
        report.ShouldContain("run, completed\n\nRun again.\n");
    }

    [Fact]
    public void Each_execution_is_listed_in_order_with_its_round_doer_outcome_and_fields_fenced()
    {
        using JsonDocument developer = JsonDocument.Parse("""{"summary":"Made it.","files":["a.cs"]}""");
        using JsonDocument check = JsonDocument.Parse("""{"exit_code":0,"summary":"Exited 0.","output":"ok ``` fenced\n"}""");
        ReportExecution[] executions =
        [
            new("developer", "agent developer", 1, "completed", developer.RootElement),
            new("check", "run", 1, "completed", check.RootElement),
            new("reviewer", "agent reviewer", 1, "skipped", null),
            new("brief_ok", "gate", null, "failed", null),
        ];

        WorkflowReport.Compose("Build with review", Day, executions).ShouldBe("""
            # Build with review

            2026-12-08

            ## 1. developer (round 1)

            agent developer, completed

            ### summary
            ```
            Made it.
            ```

            ### files
            ```json
            [
              "a.cs"
            ]
            ```

            ## 2. check (round 1)

            run, completed

            ### exit_code
            ```
            0
            ```

            ### summary
            ```
            Exited 0.
            ```

            ## 3. reviewer (round 1)

            agent reviewer, skipped

            ## 4. brief_ok

            gate, failed

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_run_steps_output_is_never_in_the_report_only_its_exit_code_and_summary()
    {
        // Infosec of stream D, L-3: a command's output may hold what it printed from the user's machine; the report, a file
        // in the user's folder that may be checked in, keeps the exit code and the summary only.
        using JsonDocument check = JsonDocument.Parse("""{"exit_code":1,"summary":"Exited 1.","output":"SECRET-LINE"}""");

        string report = WorkflowReport.Compose("Flow", Day, [new("check", RunBlock.KindName, null, "completed", check.RootElement)]);

        report.ShouldNotContain("SECRET-LINE");
        report.ShouldNotContain("### output");
        report.ShouldContain("### exit_code");
        report.ShouldContain("Exited 1.");
    }

    [Fact]
    public void A_workflow_that_ran_nothing_yet_says_so() =>
        WorkflowReport.Compose("Flow", Day, []).ShouldBe("# Flow\n\n2026-12-08\n\nNo step has run.\n");

    [Fact]
    public void A_headline_is_the_reports_first_line_above_its_title()
    {
        // Infosec's final review of 4c, M-1: the security review's outcome is the first thing the report says.
        WorkflowReport.Compose("Flow", Day, [], "Security review: approved").ShouldBe("Security review: approved\n\n# Flow\n\n2026-12-08\n\nNo step has run.\n");
    }
}
