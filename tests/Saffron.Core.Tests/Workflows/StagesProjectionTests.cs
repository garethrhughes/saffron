using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0018, AC-1, AC-3 and AC-4's engine part: Stages and the strip as a pure function of a thread's events and its
/// copy; rows, sections, marks and right labels; the loop the workflow is in; what happened after a step.
/// </summary>
public sealed class StagesProjectionTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string BuildWithReview = """
        name: Build with review
        steps:
          - agent: architect
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 3
              steps:
                - agent: developer
                - agent: reviewer
          - if: reviewer.verdict == "security"
            steps:
              - agent: infosec
          - report:
              from: all
        """;

    /// <summary>Feature cycle's shape (ADR 0061, point 6): intake and its gate in a loop, a run, a review loop, an if, a report.</summary>
    private const string FeatureCycle = """
        name: Feature cycle
        steps:
          - loop:
              until: brief_ok.decision == "accept"
              max_rounds: 5
              steps:
                - id: intake
                  agent: feature-intake
                - id: brief_ok
                  gate:
                    show: [intake.summary]
                    answers: [accept, revise, stop]
          - id: check
            run: make check
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 3
              steps:
                - agent: developer
                - agent: reviewer
          - if: reviewer.security_relevant == true
            steps:
              - agent: infosec
          - report:
              from: all
        """;

    private const string Nested = """
        name: Nested
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              steps:
                - loop:
                    until: developer.summary == "Done."
                    steps:
                      - agent: developer
                - agent: reviewer
        """;

    private const string Developer = """{"summary":"Made it."}""";
    private const string Changes = """{"verdict":"changes_requested"}""";
    private const string Approved = """{"verdict":"approved"}""";

    private static readonly Dictionary<string, string> ReviewerTypes = new() { ["verdict"] = "one_of" };
    private static readonly Dictionary<string, string> DeveloperTypes = new() { ["summary"] = "text" };

    private static WorkflowDefinition Parse(string text) => WorkflowParser.Parse(Yaml, "flow.yml", text);

    /// <summary>Build with review, round 1 changes requested, round 2 approved, the if passed over, the report written, done.</summary>
    private static Log FinishedBuildWithReview()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", Developer, DeveloperTypes);
        log.Handoff("e1", "architect", "developer");
        log.Step("e2", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e2", "developer", Developer, DeveloperTypes);
        log.Handoff("e2", "developer", "reviewer");
        log.Step("e3", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e3", "reviewer", Changes, ReviewerTypes);
        log.Condition("e3", [new(1)], "until", result: false, round: 1);
        log.Handoff("e3", "reviewer", "developer");
        log.Step("e4", "developer", [new(1, Round: 2), new(0)], begins: true, round: 2);
        log.End("e4", "developer", Developer, DeveloperTypes);
        log.Handoff("e4", "developer", "reviewer");
        log.Step("e5", "reviewer", [new(1, Round: 2), new(1)], begins: true, round: 2);
        log.End("e5", "reviewer", Approved, ReviewerTypes);
        log.Condition("e5", [new(1)], "until", result: true, round: 2);
        log.Condition("e5", [new(2)], "if", result: false, round: null);
        log.Skip("e5", "infosec", [new(2, Branch: "then"), new(0)]);
        log.Handoff("e5", "reviewer", "report");
        log.Step("e6", "report", [new(3)], begins: null, agent: string.Empty);
        log.Report("e6", "reports/2026-12-14-abcdef12.md");
        log.End("e6", "report", """{"path":"reports/2026-12-14-abcdef12.md"}""", new Dictionary<string, string> { ["path"] = "path" });
        log.State("done");
        return log;
    }

    private const string Published = """
        name: Published
        steps:
          - agent: developer
          - id: publish
            publish: {}
        """;

    [Theory]
    [InlineData("""{"committed":true,"commit":"abc","pushed":true,"remote":"origin","branch":"b"}""", "committed and pushed")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":false,"remote":null,"branch":"b"}""", "committed")]
    [InlineData("""{"committed":false,"commit":"abc","pushed":true,"remote":"origin","branch":"b"}""", "pushed")]
    [InlineData("""{"committed":false,"commit":null,"pushed":false,"remote":null,"branch":null,"opened":false,"pull_request":null}""", "not published")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":true,"remote":"origin","branch":"b","opened":true,"pull_request":{"number":12,"url":"https://github.com/o/r/pull/12"}}""", "committed, pushed and opened #12")]
    [InlineData("""{"committed":false,"commit":"abc","pushed":true,"remote":"origin","branch":"b","opened":true,"pull_request":{"number":12,"url":"https://github.com/o/r/pull/12"}}""", "pushed and opened #12")]
    [InlineData("""{"committed":false,"commit":"abc","pushed":false,"remote":null,"branch":"b","opened":true,"pull_request":{"number":7,"url":"https://github.com/o/r/pull/7"}}""", "opened #7")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":true,"remote":"origin","branch":"b","opened":false,"pull_request":null}""", "committed and pushed")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":true,"remote":"origin","branch":"b","without_hooks":true}""", "committed and pushed, without hooks")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":false,"remote":null,"branch":"b","without_hooks":true}""", "committed, without hooks")]
    [InlineData("""{"committed":false,"commit":"abc","pushed":true,"remote":"origin","branch":"b","without_hooks":true}""", "pushed, without hooks")]
    [InlineData("""{"committed":true,"commit":"abc","pushed":true,"remote":"origin","branch":"b","without_hooks":false}""", "committed and pushed")]
    public void A_completed_publish_step_is_a_numbered_row_saying_what_it_published(string output, string label)
    {
        // Feature 0035, AC-1; feature 0036 (DQ-259) with a pull request.
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Handoff("e1", "developer", "publish");
        log.Step("e2", "publish", [new(1)], begins: null, agent: string.Empty);
        log.End("e2", "publish", output, PublishOutput.Types);
        log.State("done");

        StageRow row = StagesProjection.Build(log.Events, Parse(Published)).Sections.SelectMany(section => section.Rows).Single(row => row.Step == "publish");

        (row.Kind, row.Number, row.Mark, row.RightLabel).ShouldBe((StageKind.Publish, (int?)2, StageMark.Done, label));
    }

    [Fact]
    public void A_publish_step_with_nothing_to_publish_is_drawn_as_a_skip_with_its_reason()
    {
        // Feature 0035, AC-3.
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Handoff("e1", "developer", "publish");
        log.Step("e2", "publish", [new(1)], begins: null, agent: string.Empty);
        log.End("e2", "publish", """{"committed":false,"commit":null,"pushed":false,"remote":null,"branch":null,"opened":false,"pull_request":null}""", PublishOutput.Types, skipped: SkipReasons.NothingToPublish);
        log.State("done");

        StageRow row = StagesProjection.Build(log.Events, Parse(Published)).Sections.SelectMany(section => section.Rows).Single(row => row.Step == "publish");

        (row.Kind, row.Mark, row.RightLabel, row.Note).ShouldBe((StageKind.Skipped, StageMark.Skipped, "skipped, nothing to publish", "Nothing to commit or push."));
        SkipReasons.PillLine(SkipReasons.NothingToPublish, Parse(Published).AllBlocks().OfType<PublishBlock>().Single()).ShouldBe("Skipped: nothing to commit or push.");
    }

    [Fact]
    public void A_finished_build_with_review_has_a_row_per_execution_in_sections_and_ends_with_done_ready_to_commit()
    {
        StagesView view = StagesProjection.Build(FinishedBuildWithReview().Events, Parse(BuildWithReview));

        view.Sections.Select(section => (section.Kind, section.Title)).ShouldBe(
        [
            (StageSectionKind.Steps, (string?)null), (StageSectionKind.LoopRound, "Loop · round 1"), (StageSectionKind.LoopRound, "Loop · round 2"),
            (StageSectionKind.If, "If · reviewer.verdict == \"security\""), (StageSectionKind.Finish, "Finish"),
        ]);
        view.Sections.SelectMany(section => section.Rows).Select(row => (row.Name, row.Number, row.Round, row.Mark, row.RightLabel)).ShouldBe(
        [
            ("architect", (int?)1, (int?)null, StageMark.Done, (string?)"handed off"),
            ("developer", 2, 1, StageMark.Done, "handed off"),
            ("reviewer", 3, 1, StageMark.Against, "changes requested"),
            ("developer", 2, 2, StageMark.Done, "handed off"),
            ("reviewer", 3, 2, StageMark.Done, "approved"),
            ("infosec", 4, null, StageMark.Skipped, "skipped, branch not taken"),
            ("report", null, null, StageMark.Done, "written"),
            ("Done", null, null, StageMark.Done, "ready to commit"),
        ]);
        (view.Finished, view.CurrentKey, view.Loop, view.ReportPath).ShouldBe((true, (string?)null, (StripLoop?)null, "reports/2026-12-14-abcdef12.md"));
    }

    private const string OptionalCheck = """
        name: Build with review
        steps:
          - loop:
              until:
                all:
                  - any: [check.exit_code == 0, check is skipped]
                  - reviewer.verdict == "approved"
              max_rounds: 3
              steps:
                - agent: developer
                - id: check
                  run: project.commands.check
                  optional: true
                - if:
                    any: [check.exit_code == 0, check is skipped]
                  steps:
                    - agent: reviewer
          - report:
              from: all
        """;

    /// <summary>Build with review in a project with no check command: the check skipped, the reviewer's approval, done.</summary>
    private static Log NoCheckCommand(string? reason = SkipReasons.NoCommand)
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Skip("e1", "check", [new(0, Round: 1), new(1)], reason);
        log.Condition("e1", [new(0, Round: 1), new(2)], "if", result: true, round: null);
        log.Handoff("e1", "developer", "reviewer");
        log.Step("e2", "reviewer", [new(0, Round: 1), new(2, Branch: "then"), new(0)], begins: true, round: 1);
        log.End("e2", "reviewer", Approved, ReviewerTypes);
        log.Condition("e2", [new(0)], "until", result: true, round: 1);
        log.Handoff("e2", "reviewer", "report");
        log.Step("e3", "report", [new(1)], begins: null, agent: string.Empty);
        log.End("e3", "report", """{"path":"reports/r.md"}""", new Dictionary<string, string> { ["path"] = "path" });
        log.State("done");
        return log;
    }

    [Fact]
    public void A_check_skipped_for_want_of_a_command_is_a_skipped_row_whose_line_says_no_tests_ran()
    {
        // ADR 0064, point 2: Stages and the strip show the skip, and the row says why.
        StagesView view = StagesProjection.Build(NoCheckCommand().Events, Parse(OptionalCheck));

        StageRow check = view.Sections.SelectMany(section => section.Rows).Single(row => row.Step == "check");
        (check.Kind, check.Mark, check.RightLabel, check.Note).ShouldBe((StageKind.Skipped, StageMark.Skipped, "skipped, no command", "No check ran, so no tests ran."));
        view.Pills.Single(pill => pill.Step == "check").Mark.ShouldBe(StageMark.Skipped);
        view.Sections.SelectMany(section => section.Rows).Single(row => row.Step == "reviewer").Mark.ShouldBe(StageMark.Done);
    }

    [Fact]
    public void The_pill_of_another_missing_command_says_that_it_did_not_run()
    {
        SkipReasons.PillLine(SkipReasons.NoCommand, new RunBlock("lint", 3, RunBlock.ProjectCommandsPrefix + "lint", [])).ShouldBe("Skipped: no lint command, so it did not run.");
    }

    /// <summary>Infosec of round E: an else is passed over because its condition was true, and an if inside a branch not taken without its condition being read.</summary>
    [Theory]
    [InlineData("else")]
    [InlineData("nested")]
    public void A_step_of_a_branch_not_taken_is_never_said_to_have_had_a_false_condition(string step)
    {
        WorkflowDefinition workflow = Parse("""
            name: Branches
            inputs:
              x: { default: "y" }
            steps:
              - agent: developer
              - if: inputs.x == "y"
                steps:
                  - agent: reviewer
                else:
                  - id: else
                    agent: infosec
                  - if: inputs.x == "z"
                    steps:
                      - id: nested
                        agent: infosec
            """);
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Condition("e1", [new(1)], "if", result: true, round: null);
        log.Skip("e1", "else", [new(1, Branch: "else"), new(0)]);
        log.Skip("e1", "nested", [new(1, Branch: "else"), new(1, Branch: "then"), new(0)]);

        StagesView view = StagesProjection.Build(log.Events, workflow);

        view.Pills.Single(pill => pill.Step == step).Note.ShouldBe("Skipped: its branch wasn't taken.");
        view.Sections.SelectMany(section => section.Rows).Single(row => row.Step == step).RightLabel.ShouldBe("skipped, branch not taken");
    }

    [Fact]
    public void A_step_skipped_for_a_reason_this_build_does_not_know_says_only_that_it_was()
    {
        StagesProjection.Build(NoCheckCommand(reason: "of_a_later_build").Events, Parse(OptionalCheck)).Sections.SelectMany(section => section.Rows)
            .Single(row => row.Step == "check").RightLabel.ShouldBe("skipped");
    }

    [Fact]
    public void The_strip_pill_of_a_check_skipped_for_want_of_a_command_carries_its_line_and_every_other_skip_its_own()
    {
        // Infosec of 697f054, L-1: a no-command skip is told apart from a branch not taken.
        StripPill skipped = StagesProjection.Build(NoCheckCommand().Events, Parse(OptionalCheck)).Pills.Single(pill => pill.Step == "check");
        StripPill branch = StagesProjection.Build(NoCheckCommand(reason: null).Events, Parse(OptionalCheck)).Pills.Single(pill => pill.Step == "check");

        // DQ-209: every pill that is skipped says why; a reason this build doesn't know is not said to be a condition.
        StripPill unknown = StagesProjection.Build(NoCheckCommand(reason: "of_a_later_build").Events, Parse(OptionalCheck)).Pills.Single(pill => pill.Step == "check");
        (skipped.Note, branch.Note, unknown.Note).ShouldBe(("Skipped: no check to run, so no tests ran.", "Skipped: its branch wasn't taken.", "Skipped."));
    }

    [Theory]
    [InlineData(SkipReasons.NoCommand, "Review: approved, no tests ran")]
    [InlineData(null, "Review: approved")]
    public void The_headline_says_no_tests_ran_when_the_check_was_skipped_for_want_of_a_command(string? reason, string headline)
    {
        // Infosec of 697f054, L-1 (ADR 0064, Consequences): every summary of the run says that no tests ran.
        string withHeadline = OptionalCheck.Replace("from: all", "from: all\n      headline: { title: Review, field: reviewer.verdict }", StringComparison.Ordinal);

        StagesProjection.Build(NoCheckCommand(reason).Events, Parse(withHeadline)).Sections.SelectMany(section => section.Rows).Single(row => row.Kind == StageKind.Done)
            .Note.ShouldBe(headline);
    }

    [Fact]
    public void A_skip_an_if_made_keeps_its_label_and_has_no_line()
    {
        StageRow check = StagesProjection.Build(NoCheckCommand(reason: null).Events, Parse(OptionalCheck)).Sections.SelectMany(section => section.Rows).Single(row => row.Step == "check");

        (check.RightLabel, check.Note).ShouldBe(("skipped, branch not taken", (string?)null));
    }

    [Fact]
    public void A_report_path_with_a_hidden_character_from_an_older_event_is_drawn_with_the_replacement_character()
    {
        // Infosec over 4c stream D, L-A: the parser refuses such a save_to now; an event written before it is still shown safely.
        Log log = FinishedBuildWithReview();
        log.Report("e6", "reports/a\u202Etxt.md");

        StagesProjection.Build(log.Events, Parse(BuildWithReview)).ReportPath.ShouldBe("reports/a\uFFFDtxt.md");
    }

    /// <summary>Feature 0050, AC-7: Stages and the strip have the mark of what the step returned, and the header's word for it.</summary>
    [Fact]
    public void A_review_against_the_workflow_has_the_cross_in_stages_and_in_the_strip()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", """{"plan":"p"}""", new Dictionary<string, string> { ["plan"] = "text" });
        log.Handoff("e1", "architect", "developer");
        log.Step("e2", "developer", [new(1, 1), new(0)], begins: true);
        log.End("e2", "developer", Developer, DeveloperTypes);
        log.Handoff("e2", "developer", "reviewer");
        log.Step("e3", "reviewer", [new(1, 1), new(1)], begins: true);
        log.End("e3", "reviewer", """{"verdict":"changes_requested"}""", ReviewerTypes);

        StagesView view = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        StageRow row = view.Sections.SelectMany(section => section.Rows).Single(row => row.Step == "reviewer");
        (row.Mark, row.RightLabel).ShouldBe((StageMark.Against, "changes requested"));
        StripPill pill = view.Pills.Single(pill => pill.Step == "reviewer");
        (pill.Mark, pill.Word, pill.Round).ShouldBe((StageMark.Against, "changes requested", (int?)1));

        // DQ-542: the next round has begun, and this step hasn't run in it.
        log.Handoff("e3", "reviewer", "developer");
        log.Step("e4", "developer", [new(1, 2), new(0)], begins: true);
        view = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        view.Pills.Select(each => (each.Step, each.Mark)).Take(3).ShouldBe([("architect", StageMark.Done), ("developer", StageMark.Working), ("reviewer", StageMark.NotYet)]);
        (view.Pills[2].Word, view.Pills[2].LatestKey).ShouldBe(((string?)null, "e3"));
        view.Sections.SelectMany(section => section.Rows).First(each => each.Step == "reviewer").Mark.ShouldBe(StageMark.Against);
    }

    [Fact]
    public void The_same_log_gives_the_same_rows_however_often_it_is_read()
    {
        // AC-1: a pure function of the log and the copy, so a restart that reads the log again shows the same rows.
        Log log = FinishedBuildWithReview();
        WorkflowDefinition definition = Parse(BuildWithReview);

        Rows(StagesProjection.Build(log.Events, definition)).ShouldBe(Rows(StagesProjection.Build(log.Events, Parse(BuildWithReview))));
    }

    [Fact]
    public void The_strip_has_a_pill_per_agent_gate_and_run_step_in_file_order_each_with_its_latest_executions_mark()
    {
        // AC-4: an if and a loop give their inner steps; a report is no pill.
        Log log = new();
        log.State("working");
        log.Step("e1", "intake", [new(0, Round: 1), new(0)], begins: true, round: 1, agent: "feature-intake");
        log.End("e1", "intake", """{"summary":"S"}""", DeveloperTypes);
        log.Handoff("e1", "intake", "brief_ok");
        log.Step("e2", "brief_ok", [new(0, Round: 1), new(1)], begins: null, round: 1, agent: string.Empty);
        log.State("needs_you");

        StagesView view = StagesProjection.Build(log.Events, Parse(FeatureCycle));

        view.Pills.Select(pill => (pill.Step, pill.Kind, pill.Label, pill.Mark, pill.IsCurrent)).ShouldBe(
        [
            ("intake", StageKind.Agent, "feature-intake", StageMark.Done, false), ("brief_ok", StageKind.Gate, "brief_ok", StageMark.NeedsYou, true),
            ("check", StageKind.Run, "check", StageMark.NotYet, false), ("developer", StageKind.Agent, "developer", StageMark.NotYet, false),
            ("reviewer", StageKind.Agent, "reviewer", StageMark.NotYet, false), ("infosec", StageKind.Agent, "infosec", StageMark.NotYet, false),
        ]);
        view.CurrentKey.ShouldBe("e2");
        view.Sections.Single().Rows[^1].RightLabel.ShouldBe("needs you");
        view.Loop.ShouldBe(new StripLoop(["feature-intake"], "brief_ok.decision == \"accept\"", 1, 5, "feature-intake loops until brief_ok.decision == \"accept\""), new LoopComparer());
    }

    [Fact]
    public void A_running_step_is_working_and_the_loop_it_is_in_gives_its_sentence_and_round()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", Developer, DeveloperTypes);
        log.Handoff("e1", "architect", "developer");
        log.Step("e2", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);

        StagesView view = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        view.Sections[^1].Rows.Single().Mark.ShouldBe(StageMark.Working);
        view.Sections[^1].Rows.Single().RightLabel.ShouldBe("working");
        view.Loop!.Sentence.ShouldBe("developer and reviewer loop until reviewer.verdict == \"approved\"");
        (view.Loop.Round, view.Loop.MaxRounds).ShouldBe((1, (int?)3));
    }

    [Fact]
    public void A_handoff_back_round_a_loop_that_has_not_begun_its_step_shows_the_next_round_at_the_step_it_named()
    {
        // Stopped between the steps after the handoff (feature 0013): the strip is at the step named, in the next round.
        Log log = new();
        log.State("working");
        log.Step("e3", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e3", "reviewer", Changes, ReviewerTypes);
        log.Condition("e3", [new(1)], "until", result: false, round: 1);
        log.Handoff("e3", "reviewer", "developer");
        log.State("stopped");

        StagesView view = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        view.Pills.Single(pill => pill.IsCurrent).Step.ShouldBe("developer");
        view.CurrentKey.ShouldBeNull();
        view.Loop!.Round.ShouldBe(2);
    }

    [Fact]
    public void A_nested_loops_rows_carry_both_rounds_outer_first_with_one_level_of_depth()
    {
        // DQ-190.
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 2), new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", """{"summary":"Done."}""", DeveloperTypes);
        log.Condition("e1", [new(0, Round: 2), new(0)], "until", result: true, round: 1);
        log.Handoff("e1", "developer", "reviewer");
        log.Step("e2", "reviewer", [new(0, Round: 2), new(1)], begins: true, round: 2);

        StagesView view = StagesProjection.Build(log.Events, Parse(Nested));

        view.Sections.Select(section => (section.Title, section.Depth)).ShouldBe([("Loop · round 2 › Loop · round 1", 1), ("Loop · round 2", 0)]);
        view.Sections[0].Rounds.ShouldBe([2, 1]);
    }

    [Fact]
    public void A_false_if_with_an_else_puts_the_else_rows_under_else_and_the_skipped_ones_under_if()
    {
        const string Branch = """
            name: Branch
            steps:
              - agent: developer
              - if: developer.summary == "Made it."
                steps:
                  - agent: reviewer
                else:
                  - agent: fixer
            """;
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", """{"summary":"Other."}""", DeveloperTypes);
        log.Condition("e1", [new(1)], "if", result: false, round: null);
        log.Skip("e1", "reviewer", [new(1, Branch: "then"), new(0)]);
        log.Handoff("e1", "developer", "fixer");
        log.Step("e2", "fixer", [new(1, Branch: "else"), new(0)], begins: true);

        StagesView view = StagesProjection.Build(log.Events, Parse(Branch));

        view.Sections.Select(section => (section.Kind, section.Title, section.Rows.Single().Name)).ShouldBe(
        [
            (StageSectionKind.Steps, (string?)null, "developer"), (StageSectionKind.If, "If · developer.summary == \"Made it.\"", "reviewer"),
            (StageSectionKind.Else, "Else · developer.summary == \"Made it.\"", "fixer"),
        ]);
    }

    [Fact]
    public void A_failed_step_is_failed_and_a_stopped_one_stopped_with_no_label()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", output: null, types: null, outcome: "interrupted");
        log.State("stopped");
        log.Step("e1b", "architect", [new(0)], begins: null);
        log.End("e1b", "architect", output: null, types: null, outcome: "failed");
        log.State("failed");

        StagesView stopped = StagesProjection.Build(log.Events.Take(4), Parse(BuildWithReview));
        StagesView failed = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        stopped.Sections.Single().Rows.Single().Mark.ShouldBe(StageMark.Stopped);
        // A resume of the step is the same execution: still one row.
        failed.Sections.Single().Rows.Single().Mark.ShouldBe(StageMark.Failed);
        failed.Sections.Single().Rows.Single().RightLabel.ShouldBeNull();
    }

    private const string DeveloperThenCheck = """
        name: Checked
        steps:
          - agent: developer
          - id: check
            run: project.commands.check
        """;

    // --- feature 0023, AC-12: a step that did not succeed never shows the tick

    [Theory]
    [InlineData("check", """{"exit_code":1,"summary":"Exited 1.","output":"FAIL"}""", "completed", "exit 1")]
    [InlineData("check", """{"exit_code":null,"summary":"Timed out.","output":""}""", "completed", "timed out")]
    [InlineData("check", null, "failed", null)]
    [InlineData("developer", null, "failed", null)]
    public void A_step_that_ended_failed_has_the_failed_mark_in_the_stage_list_and_the_strip(string step, string? output, string outcome, string? label)
    {
        // A run that failed to start, or that the user refused, ends "failed", as an agent's failed step does.
        Log log = new();
        log.State("working");
        log.Step("e1", step, [new(step == "check" ? 1 : 0)], begins: null, agent: step == "check" ? string.Empty : null);
        log.End("e1", step, output, output is null ? null : new Dictionary<string, string> { ["exit_code"] = "number" }, outcome);

        StagesView view = StagesProjection.Build(log.Events, Parse(DeveloperThenCheck));

        StageRow row = view.Sections.SelectMany(section => section.Rows).Single();
        (row.Mark, row.RightLabel).ShouldBe((StageMark.Failed, label));
        view.Pills.Single(pill => pill.Step == step).Mark.ShouldBe(StageMark.Failed);
    }

    [Fact]
    public void A_step_that_was_interrupted_has_the_stopped_mark_never_the_tick()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "check", [new(1)], begins: null, agent: string.Empty);
        log.End("e1", "check", output: null, types: null, outcome: "interrupted");
        log.State("stopped");

        StagesView view = StagesProjection.Build(log.Events, Parse(DeveloperThenCheck));

        (view.Sections.Single().Rows.Single().Mark, view.Pills.Single(pill => pill.Step == "check").Mark).ShouldBe((StageMark.Stopped, StageMark.Stopped));
    }

    [Fact]
    public void A_run_that_exited_0_keeps_the_tick()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "check", [new(1)], begins: null, agent: string.Empty);
        log.End("e1", "check", """{"exit_code":0,"summary":"Exited 0.","output":""}""", new Dictionary<string, string> { ["exit_code"] = "number" });

        StagesProjection.Build(log.Events, Parse(DeveloperThenCheck)).Sections.Single().Rows.Single().Mark.ShouldBe(StageMark.Done);
    }

    [Fact]
    public void A_skipped_run_keeps_its_skipped_look_and_no_failed_mark()
    {
        StagesView view = StagesProjection.Build(NoCheckCommand().Events, Parse(OptionalCheck));

        view.Pills.Single(pill => pill.Step == "check").Mark.ShouldBe(StageMark.Skipped);
    }

    [Fact]
    public void A_run_steps_label_is_its_exit_code_and_a_gates_its_decision_with_underscores_as_spaces()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "brief_ok", [new(0, Round: 1), new(1)], begins: null, round: 1, agent: string.Empty);
        log.End("e1", "brief_ok", """{"decision":"one_more","feedback":null}""", new Dictionary<string, string> { ["decision"] = "one_of", ["feedback"] = "text" });
        log.Step("e2", "check", [new(1)], begins: null, agent: string.Empty);
        log.End("e2", "check", """{"exit_code":0,"summary":"Exited 0.","output":""}""", new Dictionary<string, string> { ["exit_code"] = "number" });
        log.Step("e3", "check", [new(1)], begins: null, agent: string.Empty);
        log.End("e3", "check", """{"exit_code":null,"summary":"Timed out.","output":""}""", new Dictionary<string, string> { ["exit_code"] = "number" });

        StagesView view = StagesProjection.Build(log.Events, Parse(FeatureCycle));

        view.Sections.SelectMany(section => section.Rows).Select(row => row.RightLabel).ShouldBe(["one more", "exit 0", "timed out"]);
    }

    [Fact]
    public void A_4a_log_with_paths_and_no_frames_is_read_as_top_level_steps()
    {
        // 4a's step_started has path [i] and no number, round or frames (feature 0013).
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", frames: null, begins: true, path: [0]);
        log.End("e1", "architect", Developer, DeveloperTypes);
        log.Handoff("e1", "architect", "developer");
        log.Step("e2", "developer", frames: null, begins: true, path: [1]);
        log.End("e2", "developer", Developer, DeveloperTypes);
        log.State("done");

        StagesView view = StagesProjection.Build(log.Events, Parse("name: Two\nsteps:\n  - agent: architect\n  - agent: developer\n"));

        view.Sections.Select(section => section.Title).ShouldBe([null, "Finish"]);
        view.Sections[0].Rows.Select(row => (row.Name, row.Number)).ShouldBe([("architect", (int?)1), ("developer", 2)]);
    }

    /// <summary>Feature 0044: a step's calls here don't know who ran a command, nor a long one's text, so they give no run at all.</summary>
    [Fact]
    public void A_steps_command_gives_no_half_filled_run()
    {
        Log log = FinishedBuildWithReview();
        StoredEvent call = new(
            log.Events[0].ThreadId, log.Events[^1].Seq + 1, "e3", EventKinds.ToolCall, log.Events[^1].At,
            """{"call_id":"c1","tool":"Bash","effect":"runs","target":"ls","verdict":"allowed","input_chars":16,"input":"{\"command\":\"ls\"}","input_truncated":false}""");

        ToolCallItem item = StageDetails.Build([.. log.Events, call], Parse(BuildWithReview), "e3")!.ToolCalls.ShouldHaveSingleItem();

        (item.Kind, item.Target, item.Run).ShouldBe((ToolKind.Command, "ls", null));
    }

    [Fact]
    public void What_happened_next_names_the_condition_as_written_its_result_and_the_round_that_began()
    {
        // AC-3 and DQ-192.
        Log log = FinishedBuildWithReview();
        WorkflowDefinition definition = Parse(BuildWithReview);

        StageNext round = StageDetails.Build(log.Events, definition, "e3")!.Next!;
        StageNext ended = StageDetails.Build(log.Events, definition, "e5")!.Next!;
        StageNext none = StageDetails.Build(log.Events, definition, "e2")!.Next!;

        (round.Condition, round.Result, round.Sentence).ShouldBe(("reviewer.verdict == \"approved\"", false, "The loop went round again: developer, round 2."));
        (ended.Result, ended.Sentence).ShouldBe((true, "The loop ended. Next: report."));
        none.ShouldBeNull();
    }

    [Fact]
    public void A_branch_passed_over_names_the_step_skipped_and_how_many_more()
    {
        WorkflowDefinition definition = Parse("name: B\nsteps:\n  - agent: developer\n  - if: developer.summary == \"x\"\n    steps:\n      - agent: reviewer\n      - agent: infosec\n      - agent: fixer\n");
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Condition("e1", [new(1)], "if", result: false, round: null);
        log.Skip("e1", "reviewer", [new(1, Branch: "then"), new(0)]);
        log.Skip("e1", "infosec", [new(1, Branch: "then"), new(1)]);
        log.Skip("e1", "fixer", [new(1, Branch: "then"), new(2)]);
        log.State("done");

        StageNext next = StageDetails.Build(log.Events, definition, "e1")!.Next!;

        (next.Result, next.Sentence, next.Kind).ShouldBe((false, "Passed this branch over: reviewer and 2 more were skipped.", StageNextKind.PassedBranchOver));
    }

    [Fact]
    public void A_branch_passed_over_does_not_count_an_optional_step_skipped_in_the_branch_taken()
    {
        // Review of 697f054, Major 2: a skip for want of a command is not one the condition made.
        WorkflowDefinition definition = Parse(
            "name: B\nsteps:\n  - agent: developer\n  - if: developer.summary == \"x\"\n    steps:\n      - report: {}\n    else:\n      - id: check\n        run: project.commands.check\n        optional: true\n  - agent: closer\n");
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0)], begins: true);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Condition("e1", [new(1)], "if", result: false, round: null);
        log.Skip("e1", "check", [new(1, Branch: "else"), new(0)], SkipReasons.NoCommand);
        log.State("done");

        StageNext next = StageDetails.Build(log.Events, definition, "e1")!.Next!;

        (next.Kind, next.Sentence, next.Step, next.MoreSkipped).ShouldBe((StageNextKind.PassedBranchOver, "Passed this branch over.", (string?)null, 0));
    }

    [Fact]
    public void The_loop_ending_with_the_workflow_says_so_and_a_branch_taken_names_its_first_step()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "reviewer", [new(0, Round: 1), new(1)], begins: true, round: 1);
        log.End("e1", "reviewer", Approved, ReviewerTypes);
        log.Condition("e1", [new(0)], "until", result: true, round: 1);
        log.State("done");
        Log branch = new();
        branch.Step("e1", "architect", [new(0)], begins: true);
        branch.End("e1", "architect", Developer, DeveloperTypes);
        branch.Condition("e1", [new(2)], "if", result: true, round: null);

        const string Last = "name: L\nsteps:\n  - loop:\n      until: reviewer.verdict == \"approved\"\n      steps:\n        - agent: developer\n        - agent: reviewer\n";
        StageDetails.Build(log.Events, Parse(Last), "e1")!
            .Next!.Sentence.ShouldBe("The loop ended, and so did the workflow.");
        StageDetails.Build(branch.Events, Parse(BuildWithReview), "e1")!.Next!.Sentence.ShouldBe("Took this branch: infosec.");
    }

    /// <summary>Feature 0050, AC-7: neither is the tick, and neither is the cross of a review against the work.</summary>
    [Theory]
    [InlineData("blocked", "blocked")]
    [InlineData("failed", "says it failed")]
    public void A_step_that_says_it_is_blocked_or_failed_is_warned_of_in_stages_and_in_the_strip(string verdict, string word)
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e1", "reviewer", $$"""{"verdict":"{{verdict}}"}""", ReviewerTypes);

        StagesView view = StagesProjection.Build(log.Events, Parse(BuildWithReview));

        StageRow row = view.Sections.Single().Rows.Single();
        StripPill pill = view.Pills.Single(each => each.Step == "reviewer");
        (row.Mark, row.RightLabel, pill.Mark, pill.Word).ShouldBe((StageMark.Warned, word, StageMark.Warned, word));
    }

    /// <summary>DQ-542 is of one loop: another loop's rounds are counted from 1 again, and say nothing of what ran before it.</summary>
    [Fact]
    public void A_later_round_of_another_loop_leaves_a_steps_mark_as_it_is()
    {
        const string TwoLoops = """
            name: Two loops
            steps:
              - loop:
                  until: reviewer.verdict == "approved"
                  steps:
                    - agent: reviewer
              - loop:
                  until: tester.verdict == "approved"
                  steps:
                    - agent: tester
            """;
        Log log = new();
        log.State("working");
        log.Step("e1", "reviewer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "reviewer", Approved, ReviewerTypes);
        log.Handoff("e1", "reviewer", "tester");
        log.Step("e2", "tester", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e2", "tester", Changes, ReviewerTypes);
        log.Handoff("e2", "tester", "tester");
        log.Step("e3", "tester", [new(1, Round: 2), new(0)], begins: true, round: 2);

        StripPill pill = StagesProjection.Build(log.Events, Parse(TwoLoops)).Pills.Single(each => each.Step == "reviewer");

        (pill.Mark, pill.Word).ShouldBe((StageMark.Done, "approved"));
    }

    /// <summary>A reply starts a step again: neither its old word nor "handed off" is what it has done now.</summary>
    [Fact]
    public void A_step_that_goes_on_has_lost_its_word_and_that_it_handed_off()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", """{"plan":"p"}""", new Dictionary<string, string> { ["plan"] = "text" });
        log.Handoff("e1", "architect", "developer");
        StagesProjection.Build(log.Events, Parse(BuildWithReview)).Sections.Single().Rows.Single().RightLabel.ShouldBe("handed off");

        log.Step("e2", "architect", [new(0)], begins: null);
        log.End("e2", "architect", """{"plan":"q"}""", new Dictionary<string, string> { ["plan"] = "text" });
        StagesProjection.Build(log.Events, Parse(BuildWithReview)).Sections.Single().Rows.Single().RightLabel.ShouldBe("done");

        Log review = new();
        review.State("working");
        review.Step("r1", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        review.End("r1", "reviewer", Changes, ReviewerTypes);
        review.Step("r2", "reviewer", [new(1, Round: 1), new(1)], begins: null, round: 1);
        StripPill pill = StagesProjection.Build(review.Events, Parse(BuildWithReview)).Pills.Single(each => each.Step == "reviewer");
        (pill.Mark, pill.Word).ShouldBe((StageMark.Working, null));
    }

    [Fact]
    public void A_failed_step_retried_is_working_again()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "architect", [new(0)], begins: true);
        log.End("e1", "architect", output: null, types: null, outcome: "failed");
        log.State("failed");
        log.State("working");
        log.Step("e1b", "architect", [new(0)], begins: null);
        StagesView view = StagesProjection.Build(log.Events, Parse(BuildWithReview));
        view.Sections.Single().Rows.Single().Mark.ShouldBe(StageMark.Working);
    }

    [Fact]
    public void A_reply_to_an_earlier_agent_after_a_gate_stop_makes_it_current()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "intake", [new(0, Round: 1), new(0)], begins: true, round: 1, agent: "feature-intake");
        log.End("e1", "intake", """{"summary":"S"}""", DeveloperTypes);
        log.Handoff("e1", "intake", "brief_ok");
        log.Step("g1", "brief_ok", [new(0, Round: 1), new(1)], begins: null, round: 1, agent: string.Empty);
        log.End("g1", "brief_ok", """{"decision":"stop","feedback":null}""", new Dictionary<string, string> { ["decision"] = "one_of" });
        log.State("stopped");
        log.State("working");
        log.Step("e1c", "intake", [new(0, Round: 1), new(0)], begins: null, round: 1, agent: "feature-intake");
        StagesView view = StagesProjection.Build(log.Events, Parse(FeatureCycle));
        view.Pills.Single(p => p.IsCurrent).Step.ShouldBe("intake");
        view.Pills.Single(p => p.Step == "intake").Mark.ShouldBe(StageMark.Working);
    }

    [Fact]
    public void A_gate_asked_again_after_a_stop_is_a_new_row_and_the_current_one()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "intake", [new(0, Round: 1), new(0)], begins: true, round: 1, agent: "feature-intake");
        log.End("e1", "intake", """{"summary":"S"}""", DeveloperTypes);
        log.Step("g1", "brief_ok", [new(0, Round: 1), new(1)], begins: null, round: 1, agent: string.Empty);
        log.End("g1", "brief_ok", """{"decision":"stop","feedback":null}""", new Dictionary<string, string> { ["decision"] = "one_of" });
        log.State("stopped");
        log.Step("g2", "brief_ok", [new(0, Round: 1), new(1)], begins: null, round: 1, agent: string.Empty);
        log.State("needs_you");

        StagesView view = StagesProjection.Build(log.Events, Parse(FeatureCycle));

        Rows(view).Select(row => (row.Key, row.Mark)).ShouldBe([("e1", StageMark.Done), ("g1", StageMark.Done), ("g2", StageMark.NeedsYou)]);
        view.CurrentKey.ShouldBe("g2");
    }

    [Fact]
    public void A_loop_inside_an_if_keeps_the_if_in_its_rows_section()
    {
        const string Guarded = """
            name: Guarded
            steps:
              - agent: architect
              - if: architect.plan == "big"
                steps:
                  - loop:
                      until: reviewer.verdict == "approved"
                      steps:
                        - agent: developer
                        - agent: reviewer
            """;
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(1, Branch: "then"), new(0, Round: 2), new(0)], begins: true, round: 2);

        StageSection section = StagesProjection.Build(log.Events, Parse(Guarded)).Sections.Single();

        (section.Kind, section.Title, section.Depth).ShouldBe((StageSectionKind.LoopRound, "If · architect.plan == \"big\" › Loop · round 2", 1));
    }

    [Fact]
    public void A_loop_that_ended_before_its_next_step_began_names_the_step_from_the_handoff_or_the_copy()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e2", "reviewer", Approved, ReviewerTypes);
        log.Condition("e2", [new(1, Round: 1)], "until", result: true, round: 1);
        WorkflowDefinition definition = Parse(BuildWithReview);

        string fromCopy = StageDetails.Build(log.Events, definition, "e2")!.Next!.Sentence;
        log.Handoff("e2", "reviewer", "infosec");
        string fromHandoff = StageDetails.Build(log.Events, definition, "e2")!.Next!.Sentence;

        (fromCopy, fromHandoff).ShouldBe(("The loop ended. Next: infosec.", "The loop ended. Next: infosec."));
    }

    [Fact]
    public void An_inner_loop_that_ends_with_nothing_after_it_in_its_outer_loop_says_only_that_it_ended()
    {
        const string Inner = """
            name: Inner
            steps:
              - loop:
                  until: reviewer.verdict == "approved"
                  steps:
                    - agent: reviewer
                    - loop:
                        until: developer.summary == "Made it."
                        steps:
                          - agent: developer
              - agent: infosec
            """;
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 1), new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Condition("e1", [new(0, Round: 1), new(1, Round: 1)], "until", result: true, round: 1);

        StageNext next = StageDetails.Build(log.Events, Parse(Inner), "e1")!.Next!;

        (next.Kind, next.Sentence).ShouldBe((StageNextKind.LoopEnded, "The loop ended."));
    }

    [Fact]
    public void The_diff_line_gives_the_size_the_steps_end_recorded_and_no_number_for_an_older_log()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e2", "reviewer", Changes, ReviewerTypes, diff: 12345);
        log.Step("e3", "developer", [new(1, Round: 2), new(0)], begins: true, round: 2);
        log.Step("e4", "reviewer", [new(1, Round: 2), new(1)], begins: true, round: 2);
        log.End("e4", "reviewer", Approved, ReviewerTypes);
        WorkflowDefinition definition = Parse(Diffed);

        StageDetails.Build(log.Events, definition, "e2")!.DiffLine.ShouldBe("The thread's diff when this step began: 12,345 characters. The diff itself isn't kept.");
        StageDetails.Build(log.Events, definition, "e4")!.DiffLine.ShouldBe("The thread's diff when this step began. The diff itself isn't kept.");
    }

    [Fact]
    public void A_step_that_was_sent_no_diff_is_given_none_as_the_composer_sent_it()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        log.End("e2", "reviewer", Approved, ReviewerTypes, diffNone: true);

        StageDetail detail = StageDetails.Build(log.Events, Parse(Diffed), "e2")!;

        (detail.DiffLine, detail.Given!.Contains("### changes\n```\n(none)\n```", StringComparison.Ordinal)).ShouldBe(((string?)null, true));
    }

    /// <summary>Feature cycle's security review (infosec's final review of 4c, M-1): a loop until infosec is skipped or approves, and a report that names it.</summary>
    private const string Secured = """
        name: Secured
        steps:
          - loop:
              until:
                any:
                  - infosec is skipped
                  - infosec.verdict in ["approved", "approved_with_exception"]
              max_rounds: 2
              on_exhausted: ask
              steps:
                - agent: developer
                - if: developer.touches_security == true
                  steps:
                    - agent: infosec
          - report:
              headline:
                title: Security review
                field: infosec.verdict
        """;

    private static readonly Dictionary<string, string> InfosecTypes = new() { ["verdict"] = "one_of" };

    /// <summary>Secured, with infosec's verdict in each round (null for a skip), the loop's until as it ended each round, then the report and done.</summary>
    private static Log SecuredLog(params (string? Verdict, bool Until)[] rounds)
    {
        Log log = new();
        log.State("working");
        for (int index = 0; index < rounds.Length; index++)
        {
            int round = index + 1;
            string developer = "d" + round.ToString(System.Globalization.CultureInfo.InvariantCulture);
            log.Step(developer, "developer", [new(0, Round: round), new(0)], begins: true, round: round);
            log.End(developer, "developer", Developer, DeveloperTypes);
            if (rounds[index].Verdict is string verdict)
            {
                log.Condition(developer, [new(0, Round: round), new(1)], "if", result: true, round: null);
                string infosec = "i" + round.ToString(System.Globalization.CultureInfo.InvariantCulture);
                log.Step(infosec, "infosec", [new(0, Round: round), new(1, Branch: "then"), new(0)], begins: true, round: round);
                log.End(infosec, "infosec", $$"""{"verdict":"{{verdict}}"}""", InfosecTypes);
                log.Condition(infosec, [new(0, Round: round)], "until", result: rounds[index].Until, round: round);
            }
            else
            {
                log.Condition(developer, [new(0, Round: round), new(1)], "if", result: false, round: null);
                log.Skip(developer, "infosec", [new(0, Round: round), new(1, Branch: "then"), new(0)]);
                log.Condition(developer, [new(0, Round: round)], "until", result: rounds[index].Until, round: round);
            }

        }

        log.Step("r", "report", [new(1)], begins: null, agent: string.Empty);
        log.Report("r", "reports/2026-12-14-abcdef12.md");
        log.End("r", "report", """{"path":"reports/2026-12-14-abcdef12.md"}""", new Dictionary<string, string> { ["path"] = "path" });
        log.State("done");
        return log;
    }

    /// <summary>The Done row's right label and the note under its name (review of 3206997, Major 2).</summary>
    private static (string? Label, string? Note) Done(Log log, string workflow = Secured)
    {
        StageRow done = StagesProjection.Build(log.Events, Parse(workflow)).Sections[^1].Rows[^1];
        return (done.RightLabel, done.Note);
    }

    [Fact]
    public void The_done_row_keeps_ready_to_commit_and_names_a_security_review_that_approved_under_its_name()
    {
        // Infosec's final review of 4c, M-1; review of 3206997, Major 2: the headline is a second line, not the right label.
        Done(SecuredLog(("approved", true))).ShouldBe(("ready to commit", "Security review: approved"));
    }

    [Fact]
    public void The_done_row_names_a_security_review_that_still_asked_for_changes_when_its_rounds_ran_out()
    {
        Done(SecuredLog(("requires_changes", false), ("requires_changes", false))).Note.ShouldBe("Security review: requires changes, accepted at the round limit");
    }

    [Fact]
    public void The_done_row_names_a_review_step_passed_over_as_skipped()
    {
        // The shipped Feature cycle always runs its security review (the owner, 2026-12-14); another workflow may pass its step over.
        Done(SecuredLog((null, true))).Note.ShouldBe("Security review: skipped");
    }

    [Fact]
    public void A_workflow_with_no_headline_has_a_done_row_with_no_note()
    {
        StagesProjection.Build(FinishedBuildWithReview().Events, Parse(BuildWithReview)).Sections[^1].Rows[^1].Note.ShouldBeNull();
    }

    [Fact]
    public void The_reports_headline_is_the_last_verdict_its_field_names()
    {
        StagesProjection.Headline(SecuredLog(("requires_changes", false), ("approved", true)).Events, Parse(Secured)).ShouldBe("Security review: approved");
    }

    [Fact]
    public void A_workflow_whose_report_has_no_headline_has_none()
    {
        StagesProjection.Headline(FinishedBuildWithReview().Events, Parse(BuildWithReview)).ShouldBeNull();
    }

    /// <summary>A loop whose until needs both the reviewer and infosec (review of 3206997, Major 1).</summary>
    private const string BothMustPass = """
        name: Both
        steps:
          - loop:
              until:
                all:
                  - reviewer.verdict == "pass"
                  - infosec.verdict == "approved"
              max_rounds: 1
              on_exhausted: ask
              steps:
                - agent: reviewer
                - agent: infosec
          - report:
              headline: { title: Security review, field: infosec.verdict }
        """;

    [Fact]
    public void A_loop_ended_at_its_limit_by_another_steps_clause_adds_no_suffix_to_an_approved_verdict()
    {
        // Review of 3206997, Major 1: only the headline field's own clause being false is "accepted at the round limit".
        Log log = new();
        log.Step("r1", "reviewer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("r1", "reviewer", """{"verdict":"block"}""", ReviewerTypes);
        log.Step("i1", "infosec", [new(0, Round: 1), new(1)], begins: true, round: 1);
        log.End("i1", "infosec", Approved, InfosecTypes);
        log.Condition("i1", [new(0, Round: 1)], "until", result: false, round: 1);
        log.State("done");

        StagesProjection.Headline(log.Events, Parse(BothMustPass)).ShouldBe("Security review: approved");
    }

    [Fact]
    public void A_loop_that_goes_on_when_its_rounds_run_out_says_so_and_never_that_anyone_accepted()
    {
        // Review of 3206997, Major 1: with on_exhausted: continue nobody accepted anything.
        Log log = new();
        log.Step("i1", "infosec", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", """{"verdict":"requires_changes"}""", InfosecTypes);
        log.Condition("i1", [new(0, Round: 1)], "until", result: false, round: 1);

        StagesProjection.Headline(log.Events, Parse("""
            name: Continue
            steps:
              - loop:
                  until: infosec.verdict == "approved"
                  max_rounds: 1
                  on_exhausted: continue
                  steps:
                    - agent: infosec
              - report:
                  headline: { title: Security review, field: infosec.verdict }
            """)).ShouldBe("Security review: requires changes, rounds ran out");
    }

    [Fact]
    public void A_false_until_written_before_the_steps_last_run_adds_no_suffix()
    {
        // Review of 3206997, mutation of EndedAtRoundLimit's seq check: a round's false until is followed by the next round.
        Log log = new();
        log.Step("i1", "infosec", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", """{"verdict":"requires_changes"}""", InfosecTypes);
        log.Condition("i1", [new(0, Round: 1)], "until", result: false, round: 1);
        log.Step("i2", "infosec", [new(0, Round: 2), new(0)], begins: true, round: 2);
        log.End("i2", "infosec", """{"verdict":"requires_changes"}""", InfosecTypes);

        StagesProjection.Headline(log.Events, Parse(InfosecLoop)).ShouldBe("Security review: requires changes");
    }

    [Fact]
    public void A_false_until_of_a_loop_in_the_other_branch_adds_no_suffix()
    {
        // Review of 3206997, mutation of EndedAtRoundLimit's loop path: a frame's branch is part of the path.
        Log log = new();
        log.Step("i1", "infosec", [new(0, Branch: "else"), new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", """{"verdict":"requires_changes"}""", InfosecTypes);
        log.Condition("i1", [new(0, Branch: "then"), new(0, Round: 1)], "until", result: false, round: 1);

        StagesProjection.Headline(log.Events, Parse("""
            name: Branches
            steps:
              - if: inputs.x == "y"
                steps:
                  - loop:
                      until: infosec.verdict == "approved"
                      steps:
                        - id: other
                          agent: infosec
                else:
                  - loop:
                      until: infosec.verdict == "approved"
                      steps:
                        - agent: infosec
              - report:
                  headline: { title: Security review, field: infosec.verdict }
            inputs:
              x: { default: "y" }
            """)).ShouldBe("Security review: requires changes");
    }

    [Fact]
    public void A_headline_step_in_an_inner_loop_takes_the_suffix_from_that_loop_not_the_outer_one()
    {
        // Review of 3206997: the innermost loop holding the step decides; here it ended at its limit and the outer one passed.
        Log log = new();
        log.Step("i1", "infosec", [new(0, Round: 1), new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", """{"verdict":"requires_changes"}""", InfosecTypes);
        log.Condition("i1", [new(0, Round: 1), new(0, Round: 1)], "until", result: false, round: 1);
        log.Condition("i1", [new(0, Round: 1)], "until", result: true, round: 1);

        StagesProjection.Headline(log.Events, Parse("""
            name: Nested
            steps:
              - loop:
                  until: infosec.summary == null
                  steps:
                    - loop:
                        until: infosec.verdict == "approved"
                        max_rounds: 1
                        steps:
                          - agent: infosec
              - report:
                  headline: { title: Security review, field: infosec.verdict }
            """)).ShouldBe("Security review: requires changes, accepted at the round limit");
    }

    [Theory]
    [InlineData("true", "Touches security: true")]
    [InlineData("false", "Touches security: false")]
    public void A_boolean_headline_field_says_its_value_as_the_json_does(string flag, string headline)
    {
        // Re-review of 20175f1, Major: a headline may name a boolean field, so its value is said, never "no value".
        Log log = new();
        log.Step("d1", "developer", [new(0)], begins: true);
        log.End("d1", "developer", $$"""{"touches_security":{{flag}}}""", new Dictionary<string, string> { ["touches_security"] = "boolean" });

        StagesProjection.Headline(log.Events, Parse("""
            name: Flagged
            steps:
              - agent: developer
              - report:
                  headline: { title: Touches security, field: developer.touches_security }
            """)).ShouldBe(headline);
    }

    /// <summary>DQ-207: a review that ended against the change has the warn triangle on the Done row, whatever word says so; one that approved has none.</summary>
    [Theory]
    [InlineData("requires_changes", true, true)]
    [InlineData("changes_requested", true, true)]
    [InlineData("block", false, true)]
    [InlineData("block", true, false)]
    [InlineData("approved", true, false)]
    [InlineData("blocked", true, true)]
    [InlineData("needs_info", true, true)]
    [InlineData("needs_input", true, true)]
    [InlineData("needs_you", true, true)]
    public void The_done_rows_headline_warns_when_the_review_ended_against_the_change(string verdict, bool met, bool warns)
    {
        Log log = new();
        log.Step("i1", "infosec", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", $$"""{"verdict":"{{verdict}}"}""", InfosecTypes);
        log.Condition("i1", [new(0, Round: 1)], "until", result: met, round: 1);
        log.State("done");

        StageRow done = StagesProjection.Build(log.Events, Parse(InfosecLoop)).Sections[^1].Rows[^1];

        (done.Kind, done.Mark, done.NoteWarns).ShouldBe((StageKind.Done, StageMark.Done, warns));
    }

    /// <summary>Infosec L-6: an agent that approves and says that it is blocked has said both, also once the user goes on.</summary>
    [Theory]
    [InlineData("only the owner can decide", true)]
    [InlineData("  ", false)]
    public void The_done_rows_headline_warns_when_the_review_approved_and_was_blocked(string blocked, bool warns)
    {
        Log log = new();
        log.Step("i1", "infosec", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("i1", "infosec", $$"""{"verdict":"approved","blocked":"{{blocked}}"}""", InfosecTypes);
        log.Condition("i1", [new(0, Round: 1)], "until", result: true, round: 1);
        log.State("done");

        StageRow done = StagesProjection.Build(log.Events, Parse(InfosecLoop)).Sections[^1].Rows[^1];

        done.NoteWarns.ShouldBe(warns);
    }

    /// <summary>DQ-478 (infosec H-S23): no value is never an approval, and "gave no answer" is said only of a review that completed without one.</summary>
    [Theory]
    [InlineData("skipped", null, "skipped")]
    [InlineData("not begun", null, "didn't run")]
    [InlineData("completed", "{}", "ran, and gave no answer")]
    [InlineData("completed", null, "ran, and gave no answer")]
    [InlineData("completed", """{"verdict":null}""", "no value")]
    [InlineData("completed", """{"verdict":["approved"]}""", "no value")]
    [InlineData("failed", null, "no value")]
    [InlineData("interrupted", null, "no value")]
    public void A_review_that_gave_no_value_has_the_triangle_and_says_why(string how, string? returned, string said)
    {
        Log log = new();
        if (how == "skipped")
        {
            log.Skip("w1", "infosec", [new(0, Round: 1), new(0)]);
        }
        else if (how != "not begun")
        {
            log.Step("i1", "infosec", [new(0, Round: 1), new(0)], begins: true, round: 1);
            log.End("i1", "infosec", returned, InfosecTypes, how);
        }

        log.State("done");

        StageRow done = StagesProjection.Build(log.Events, Parse(InfosecLoop)).Sections[^1].Rows[^1];

        (done.Note, done.NoteWarns).ShouldBe(("Security review: " + said, true));
    }

    private const string InfosecLoop = """
        name: Infosec loop
        steps:
          - loop:
              until: infosec.verdict == "approved"
              max_rounds: 3
              steps:
                - agent: infosec
          - report:
              headline: { title: Security review, field: infosec.verdict }
        """;

    [Fact]
    public void A_hidden_character_in_the_strips_loop_condition_is_drawn_with_the_replacement_character()
    {
        // Review of 3206997, a mutation that survived: the strip's sentence and its until.
        WorkflowDefinition parsed = Parse(BuildWithReview);
        WorkflowDefinition definition = parsed with
        {
            Steps = [parsed.Steps[0], (LoopBlock)parsed.Steps[1] with { UntilText = "reviewer.verdict == \"appro\u202Eved\"" }, parsed.Steps[2], parsed.Steps[3]],
        };
        Log log = new();
        log.State("working");
        log.Step("e2", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);

        StripLoop loop = StagesProjection.Build(log.Events, definition).Loop!;

        (loop.Until, loop.Sentence.Contains('\u202E', StringComparison.Ordinal)).ShouldBe(("reviewer.verdict == \"appro\uFFFDved\"", false));
    }

    [Fact]
    public void A_step_the_copy_does_not_have_is_named_with_hidden_characters_replaced()
    {
        // Review of 3206997, a mutation that survived: a name the log gives for a step the copy does not have.
        Log log = new();
        log.State("working");
        log.Step("e1", "ghost", [new(9)], begins: true, agent: "dev\u202Eeloper");

        Rows(StagesProjection.Build(log.Events, Parse(BuildWithReview))).Single().Name.ShouldBe("dev\uFFFDeloper");
    }

    [Fact]
    public void A_hidden_character_in_a_verdict_from_an_older_log_is_drawn_with_the_replacement_character()
    {
        // Infosec's final review of 4c, L-1: the declaration refuses such a value now; a log written before is still shown safely.
        Log log = SecuredLog(("appro\u202Eved", true));
        StagesView view = StagesProjection.Build(log.Events, Parse(Secured));

        (view.Sections.SelectMany(section => section.Rows).Single(row => row.Key == "i1").RightLabel, Done(log).Note).ShouldBe(
            ("appro\uFFFDved", "Security review: appro\uFFFDved"));
    }

    [Fact]
    public void A_hidden_character_in_a_condition_as_written_is_drawn_with_the_replacement_character()
    {
        // Infosec's final review of 4c, L-1, defence in depth: the parser refuses one in a string; the copy is still drawn safely.
        WorkflowDefinition parsed = Parse(BuildWithReview);
        LoopBlock loop = (LoopBlock)parsed.Steps[1];
        IfBlock branch = (IfBlock)parsed.Steps[2];
        WorkflowDefinition definition = parsed with
        {
            Steps = [parsed.Steps[0], loop with { UntilText = "reviewer.verdict == \"appro\u202Eved\"" }, branch with { WhenText = "reviewer.verdict == \"sec\u200Burity\"" }, parsed.Steps[3]],
        };
        Log log = FinishedBuildWithReview();

        StagesView view = StagesProjection.Build(log.Events, definition);
        StageNext next = StageDetails.Build(log.Events, definition, "e3")!.Next!;

        (view.Sections[3].Title, view.Sections[3].Condition, next.Condition).ShouldBe(
            ("If · reviewer.verdict == \"sec\uFFFDurity\"", "reviewer.verdict == \"sec\uFFFDurity\"", "reviewer.verdict == \"appro\uFFFDved\""));
    }

    [Fact]
    public void What_a_step_was_given_is_drawn_with_hidden_characters_replaced_and_its_lines_kept()
    {
        // Infosec's final review of 4c, L-2: only the copy drawn; what the agent was sent is unchanged.
        Log log = new();
        log.Message("e1", "user", "Add a theme\u202E\nand\ttest it");
        log.State("working");
        log.Step("e1", "developer", [new(1, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "reviewer", [new(1, Round: 1), new(1)], begins: true, round: 1);
        WorkflowDefinition definition = Parse(Diffed);

        string given = StageDetails.Build(log.Events, definition, "e1")!.Given!;

        (given.Contains("Add a theme\uFFFD\nand\ttest it", StringComparison.Ordinal), given.Contains('\u202E', StringComparison.Ordinal)).ShouldBe((true, false));
    }

    private const string Diffed = """
        name: Diffed
        steps:
          - agent: architect
          - loop:
              until: reviewer.verdict == "approved"
              steps:
                - agent: developer
                - agent: reviewer
                  with:
                    changes: thread.diff
        """;

    private static List<(string Key, string Name, StageMark Mark, string? Label)> Rows(StagesView view) =>
        [.. view.Sections.SelectMany(section => section.Rows).Select(row => (row.Key, row.Name, row.Mark, row.RightLabel))];

    private sealed class LoopComparer : IEqualityComparer<StripLoop>
    {
        public bool Equals(StripLoop? x, StripLoop? y) =>
            x is not null && y is not null && x.Agents.SequenceEqual(y.Agents) && (x.Until, x.Round, x.MaxRounds, x.Sentence) == (y.Until, y.Round, y.MaxRounds, y.Sentence);

        public int GetHashCode(StripLoop obj) => 0;
    }

    /// <summary>A thread's events as the engine writes them, numbered in order.</summary>
    // --- Feature 0051, AC-15: the check that runs again before its loop ends

    private const string CheckedLoop = """
        name: Checked
        steps:
          - loop:
              until: check.exit_code == 0
              steps:
                - agent: developer
                - id: check
                  run: project.commands.check
                - id: tidy
                  run: make tidy
          - agent: closer
        """;

    /// <summary>A round whose check ran, then ran again at the same place, stopped and went on.</summary>
    private static Log CheckedTwice()
    {
        CursorFrame[] at = [new(0, Round: 1), new(1)];
        Dictionary<string, string> types = new() { ["exit_code"] = "number" };
        const string Exited = """{"exit_code":0,"summary":"Exited 0.","output":""}""";
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "check", at, begins: null, round: 1, agent: string.Empty);
        log.End("e2", "check", Exited, types);
        log.Step("e3", "tidy", [new(0, Round: 1), new(2)], begins: null, round: 1, agent: string.Empty);
        log.End("e3", "tidy", Exited, types);
        log.Condition("e3", [new(0)], "until", result: true, round: 1, checkAgain: true);
        log.Step("e4", "check", at, begins: null, round: 1, agent: string.Empty);
        log.End("e4", "check", output: null, types: null, outcome: "stopped");
        log.Step("e5", "check", at, begins: null, round: 1, agent: string.Empty);
        log.End("e5", "check", Exited, types);
        log.Condition("e5", [new(0)], "until", result: true, round: 1);
        log.Step("e6", "closer", [new(1)], begins: true);
        return log;
    }

    [Fact]
    public void A_check_that_ran_again_before_its_loop_ended_is_a_second_row_that_says_why_also_after_a_stop()
    {
        StagesView view = StagesProjection.Build(CheckedTwice().Events, Parse(CheckedLoop));

        view.Sections.SelectMany(section => section.Rows).Select(row => (row.Step, row.Round, row.Note)).ShouldBe(
            [("developer", 1, null), ("check", 1, null), ("tidy", 1, null), ("check", 1, StagesFold.CheckAgainNote), ("closer", null, null)]);
    }

    /// <summary>Review of ce897a38: the first check never came to its end, so the second is the round's own check, not the one before the loop ends.</summary>
    [Theory]
    [InlineData("stopped")]
    [InlineData("failed")]
    public void A_check_that_starts_after_one_that_did_not_end_never_says_that_it_ran_again(string outcome)
    {
        CursorFrame[] at = [new(0, Round: 1), new(1)];
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Step("e2", "check", at, begins: null, round: 1, agent: string.Empty);
        log.End("e2", "check", output: null, types: null, outcome: outcome);

        // The step before it answered a message in between, so the check's row doesn't go on.
        log.Step("e3", "developer", [new(0, Round: 1), new(0)], begins: null, round: 1);
        log.End("e3", "developer", Developer, DeveloperTypes);
        log.Step("e4", "check", at, begins: null, round: 1, agent: string.Empty);

        StagesProjection.Build(log.Events, Parse(CheckedLoop)).Sections.SelectMany(section => section.Rows).Where(row => row.Step == "check").ShouldAllBe(row => row.Note != StagesFold.CheckAgainNote);
        StagesProjection.Build(log.Events, Parse(CheckedLoop)).Sections.SelectMany(section => section.Rows).Count(row => row.Step == "check").ShouldBe(2);
    }

    [Fact]
    public void What_happened_after_it_says_that_the_loop_was_about_to_end()
    {
        IReadOnlyList<StoredEvent> events = CheckedTwice().Events;

        StageDetails.Build(events, Parse(CheckedLoop), "e3")!.Next!.Sentence.ShouldBe("The loop is about to end. First its check runs again, for the projects that haven't passed on these files.");
        StageDetails.Build(events, Parse(CheckedLoop), "e4")!.Next!.Sentence.ShouldBe("The loop ended. Next: closer.");
    }

    [Fact]
    public void Only_a_check_at_the_place_it_ran_to_its_end_in_a_loop_ran_again()
    {
        WorkflowDefinition definition = Parse(CheckedLoop);
        WorkflowBlock check = definition.AllBlocks().Single(block => block.Id == "check");
        CursorFrame[] at = [new(0, Round: 1), new(1)];

        StagesFold.IsCheckAgain(check, at, [new(0, Round: 1), new(1)]).ShouldBeTrue();
        StagesFold.IsCheckAgain(check, null, at).ShouldBeFalse();
        StagesFold.IsCheckAgain(check, at, [new(0, Round: 2), new(1)]).ShouldBeFalse();
        StagesFold.IsCheckAgain(check, [new(1)], [new(1)]).ShouldBeFalse();
        StagesFold.IsCheckAgain(definition.AllBlocks().Single(block => block.Id == "tidy"), at, at).ShouldBeFalse();
    }

    [Fact]
    public void A_check_the_last_round_passed_over_says_so_on_its_latest_row()
    {
        Log log = new();
        log.State("working");
        log.Step("e1", "developer", [new(0, Round: 1), new(0)], begins: true, round: 1);
        log.End("e1", "developer", Developer, DeveloperTypes);
        log.Skip("e1", "check", [new(0, Round: 1), new(1)]);
        log.Condition("e1", [new(0)], "until", result: true, round: 1, passedOver: "check");

        StageRow row = StagesProjection.Build(log.Events, Parse(CheckedLoop)).Sections.SelectMany(section => section.Rows).Single(row => row.Step == "check");
        (row.Mark, row.Note).ShouldBe((StageMark.Skipped, StagesFold.CheckPassedOverNote));
    }

    internal sealed class Log
    {
        private readonly List<StoredEvent> _events = [];

        public IReadOnlyList<StoredEvent> Events => _events;

        public void State(string to) => Add(null, EventKinds.StateChanged, JsonSerializer.Serialize(new StateChangedPayload("x", to), EventJson.Default.StateChangedPayload));

        public void Message(string execution, string role, string text) =>
            Add(execution, EventKinds.Message, JsonSerializer.Serialize(new MessagePayload(role, text), EventJson.Default.MessagePayload));

        public void Step(string execution, string step, IReadOnlyList<CursorFrame>? frames, bool? begins, int? round = null, string? agent = null, IReadOnlyList<int>? path = null, int? given = null) =>
            Add(execution, EventKinds.StepStarted, JsonSerializer.Serialize(
                new StepStartedPayload(agent ?? step, agent == string.Empty ? string.Empty : "sonnet", "run", Step: step, Path: path ?? frames?.Select(frame => frame.I).ToList(), Begins: begins,
                    Given: given, Round: round, Frames: frames),
                EventJson.Default.StepStartedPayload));

        public void End(string execution, string step, string? output, IReadOnlyDictionary<string, string>? types, string outcome = "completed", int? diff = null, bool? diffNone = null, string? skipped = null) =>
            Add(execution, EventKinds.StepFinished, JsonSerializer.Serialize(
                new StepFinishedPayload(outcome, output is null ? null : JsonElement.Parse(output), types, Step: step, Diff: diff, DiffNone: diffNone, Skipped: skipped), EventJson.Default.StepFinishedPayload));

        public void Condition(string execution, IReadOnlyList<CursorFrame> path, string kind, bool result, int? round, bool? checkAgain = null, string? passedOver = null) =>
            Add(execution, EventKinds.Condition, JsonSerializer.Serialize(new ConditionPayload(path, kind, result, round) { CheckAgain = checkAgain, CheckPassedOver = passedOver }, EventJson.Default.ConditionPayload));

        public void Skip(string execution, string step, IReadOnlyList<CursorFrame> path, string? reason = null) =>
            Add(execution, EventKinds.Skipped, JsonSerializer.Serialize(new SkippedPayload(step, path, reason), EventJson.Default.SkippedPayload));

        public void Handoff(string execution, string from, string to) =>
            Add(execution, EventKinds.Handoff, JsonSerializer.Serialize(new HandoffPayload(from, to), EventJson.Default.HandoffPayload));

        public void Report(string execution, string path) =>
            Add(execution, EventKinds.ReportWritten, JsonSerializer.Serialize(new ReportWrittenPayload(path), EventJson.Default.ReportWrittenPayload));

        private void Add(string? execution, string kind, string payload) =>
            _events.Add(new StoredEvent("t", _events.Count + 1, execution, kind, DateTimeOffset.UnixEpoch, payload));
    }
}
