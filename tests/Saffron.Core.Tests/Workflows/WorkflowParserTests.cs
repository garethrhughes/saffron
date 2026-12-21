using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0013, sections 1 and 2 (AC-2, AC-3): the workflow file, each block kind, and each problem with its line.</summary>
public sealed class WorkflowParserTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private static WorkflowDefinition Parse(string text, string file = "cycle.yml") => WorkflowParser.Parse(Yaml, file, text);

    private static DefinitionFormatException Problem(string text, string file = "cycle.yml") =>
        Should.Throw<DefinitionFormatException>(() => WorkflowParser.Parse(Yaml, file, text));

    /// <summary>The plan's Feature cycle (proposal 0001, section 11), less its call, goes through the parser.</summary>
    private const string FeatureCycle = """
        name: Feature cycle
        inputs:
          brief: { from: task }
        steps:
          - loop:
              until: brief_ok.decision == "accept"
              on_exhausted: ask
              max_rounds: 5
              steps:
                - id: intake
                  agent: feature-intake
                  with: { brief: inputs.brief, feedback: brief_ok.feedback }
                - id: brief_ok
                  gate:
                    show: [intake.summary, intake.acceptance_criteria, intake.feature_doc]
                    answers: [accept, revise, stop]
          - if: intake.trivial == false
            steps:
              - loop:
                  until: proposal_ok.decision == "accept"
                  max_rounds: 5
                  steps:
                    - id: architect
                      agent: architect
                      with: { feature_doc: intake.feature_doc, feedback: proposal_ok.feedback }
                    - id: proposal_ok
                      gate:
                        show: [architect.summary, architect.proposal]
          - loop:
              until:
                any:
                  - infosec is skipped
                  - infosec.verdict in ["approved", "approved_with_exception"]
              max_rounds: 3
              steps:
                - loop:
                    until: reviewer.verdict in ["pass", "pass_with_comments"]
                    max_rounds: 3
                    steps:
                      - id: developer
                        agent: developer
                        context: continue
                        with:
                          proposal: architect.proposal
                          findings: [reviewer.findings, infosec.findings]
                      - id: checks
                        run: project.commands.test
                      - id: reviewer
                        agent: reviewer
                        context: fresh
                        with:
                          request: inputs.brief
                          diff: thread.diff
                - if:
                    any:
                      - developer.touches_security == true
                      - intake.privacy_pia == true
                  steps:
                    - id: infosec
                      agent: infosec
                      with: { diff: thread.diff }
          - id: decisions
            agent: decision-log
          - report:
              from: all
          - id: publish
            publish:
              pull_request: { body_from: decisions.summary }
        """;

    [Fact]
    public void The_plans_feature_cycle_parses()
    {
        WorkflowDefinition workflow = Parse(FeatureCycle);

        workflow.File.ShouldBe("cycle");
        workflow.Name.ShouldBe("Feature cycle");
        workflow.Inputs.ShouldBe([new WorkflowInput("brief", FromTask: true, Default: null)]);
        workflow.AgentNames().ShouldBe(["feature-intake", "architect", "developer", "reviewer", "infosec", "decision-log"]);
        workflow.AllBlocks().Select(block => block.Kind).Distinct().ShouldBe(["loop", "agent", "gate", "if", "run", "report", "publish"]);

        LoopBlock first = workflow.Steps[0].ShouldBeOfType<LoopBlock>();
        first.MaxRounds.ShouldBe(5);
        first.Until.ShouldBe(new CompareCondition(new Reference(ReferenceKind.Step, "brief_ok", ["decision"]), CompareOp.Equal, new Literal(LiteralKind.Text, "accept")));
        GateBlock gate = first.Steps[1].ShouldBeOfType<GateBlock>();
        gate.Show.Select(reference => reference.ToString()).ShouldBe(["intake.summary", "intake.acceptance_criteria", "intake.feature_doc"]);

        AgentBlock developer = workflow.AllBlocks().OfType<AgentBlock>().Single(step => step.StepId == "developer");
        developer.Context.ShouldBe(StepContext.Continue);
        developer.With[1].Value.ShouldBe(new WithList([
            new WithReference(new Reference(ReferenceKind.Step, "reviewer", ["findings"])),
            new WithReference(new Reference(ReferenceKind.Step, "infosec", ["findings"])),
        ]), new WithValueComparer());

        LoopBlock outer = workflow.Steps[2].ShouldBeOfType<LoopBlock>();
        AnyCondition any = outer.Until.ShouldBeOfType<AnyCondition>();
        any.Conditions[0].ShouldBe(new SkippedCondition("infosec"));
        InCondition among = any.Conditions[1].ShouldBeOfType<InCondition>();
        among.Values.Select(value => value.Text).ShouldBe(["approved", "approved_with_exception"]);
        workflow.Steps[^2].ShouldBeOfType<ReportBlock>().From.ShouldBe("all");
        workflow.Steps[^1].ShouldBeOfType<PublishBlock>().BodyFrom.ShouldBe("decisions.summary");
    }

    [Fact]
    public void Two_agent_steps_without_ids_take_the_agents_names_and_the_second_use_is_numbered()
    {
        WorkflowDefinition workflow = Parse("""
            name: Twice
            steps:
              - agent: developer
              - id: developer-2
                agent: reviewer
              - agent: developer
                with: { summary: developer.summary, note: plain words, quoted: '"a.b"' }
            """);

        AgentBlock[] steps = [.. workflow.Steps.Cast<AgentBlock>()];
        steps.Select(step => step.StepId).ShouldBe(["developer", "developer-2", "developer-3"]);
        steps[0].Context.ShouldBe(StepContext.Fresh);
        steps[2].With.Select(entry => entry.Value).ShouldBe(
            [new WithReference(new Reference(ReferenceKind.Step, "developer", ["summary"])), new WithLiteral("plain words"), new WithLiteral("a.b")],
            new WithValueComparer());
    }

    [Fact]
    public void A_report_without_an_id_is_given_one_as_an_agent_step_is()
    {
        // Feature 0016, section 8, as built: a report is a step execution like any, so its output is kept under an id.
        WorkflowDefinition workflow = Parse("name: A\nsteps:\n  - agent: report\n  - report: {}\n  - id: report-3\n    report: { from: all }\n  - report: {}\n");

        workflow.AllBlocks().Select(block => block.Id).ShouldBe(["report", "report-2", "report-3", "report-4"]);
    }

    [Fact]
    public void A_reports_headline_names_its_title_and_the_step_field_it_reads()
    {
        // Infosec's final review of 4c, M-1: the report and the Done row name the security review's outcome.
        WorkflowDefinition workflow = Parse("""
            name: A
            steps:
              - id: infosec
                agent: infosec
              - report:
                  headline:
                    title: Security review
                    field: infosec.verdict
            """);

        workflow.Steps[1].ShouldBeOfType<ReportBlock>().Headline.ShouldBe(
            new ReportHeadline("Security review", new Reference(ReferenceKind.Step, "infosec", ["verdict"])));
    }

    [Fact]
    public void A_report_without_a_headline_has_none()
    {
        Parse("name: A\nsteps:\n  - report: {}\n").Steps[0].ShouldBeOfType<ReportBlock>().Headline.ShouldBeNull();
    }

    [Theory]
    [InlineData("fresh_each_round: true", StepContext.Fresh)]
    [InlineData("fresh_each_round: false", StepContext.Continue)]
    public void Fresh_each_round_is_read_as_context(string line, StepContext expected)
    {
        Parse($"name: A\nsteps:\n  - agent: developer\n    {line}\n").Steps[0].ShouldBeOfType<AgentBlock>().Context.ShouldBe(expected);
    }

    [Fact]
    public void An_if_has_an_else_and_a_call_and_limits_parse()
    {
        WorkflowDefinition workflow = Parse("""
            name: Branches
            description: One line.
            steps:
              - id: dev
                agent: developer
                limits: { turns: 40, budget_usd: 2.5 }
              - if: dev.tests != "passed"
                steps:
                  - agent: developer
                else:
                  - call: design-direction
                    with: { proposal: dev.summary }
            """);

        workflow.Description.ShouldBe("One line.");
        workflow.Steps[0].ShouldBeOfType<AgentBlock>().Limits.ShouldBe(new StepLimits(40, 2.5m));
        IfBlock branch = workflow.Steps[1].ShouldBeOfType<IfBlock>();
        branch.When.ShouldBeOfType<CompareCondition>().Op.ShouldBe(CompareOp.NotEqual);
        branch.Else[0].ShouldBeOfType<CallBlock>().Workflow.ShouldBe("design-direction");
        branch.Steps[0].ShouldBeOfType<AgentBlock>().StepId.ShouldBe("developer");
    }

    [Theory]
    [InlineData("name: A\n", 1, "steps is missing.")]
    [InlineData("name: A\nsteps: []\n", 2, "steps is not a list of blocks.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\nextra: 1\n", 4, "Unknown key extra.")]
    [InlineData("name: A\nsteps:\n  - wait: 5\n", 3, "A step has none of")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    run: make\n", 3, "more than one of agent, run")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    colour: red\n", 4, "Unknown key colour.")]
    [InlineData("name: A\nsteps:\n  - id: Dev\n    agent: developer\n", 3, "The id Dev is not")]
    [InlineData("name: A\nsteps:\n  - id: a\n    agent: developer\n  - id: a\n    agent: reviewer\n", 5, "The id a is used twice.")]
    [InlineData("name: A\nsteps:\n  - id: inputs\n    agent: developer\n", 3, "reserved")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    with: { x: ghost.summary }\n", 4, "names the step ghost, which is not in this workflow.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    with: { x: inputs.brief }\n", 4, "which inputs does not declare.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    with: { x: thread.title }\n", 4, "thread.task or thread.diff")]
    [InlineData("name: A\nsteps:\n  - gate: { show: [] }\n", 3, "no id")]
    [InlineData("name: A\nsteps:\n  - id: r\n    run: make\n  - loop: { until: r.exit_code = 0, steps: [ { agent: developer } ] }\n", 5, "until: = is not an operator")]
    [InlineData("name: A\nsteps:\n  - loop: { until: ghost is skipped, steps: [ { agent: developer } ] }\n", 3, "ghost is skipped names a step")]
    [InlineData("name: A\nsteps:\n  - loop: { until: developer.x == 1, max_rounds: 0, steps: [ { agent: developer } ] }\n", 3, "max_rounds is a whole number from 1 to 100.")]
    [InlineData("name: A\nsteps:\n  - loop: { until: developer.x == 1, on_exhausted: retry, steps: [ { agent: developer } ] }\n", 3, "on_exhausted is ask, fail or continue.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    context: warm\n", 4, "context is fresh or continue.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    context: fresh\n    fresh_each_round: true\n", 5, "both context and fresh_each_round")]
    [InlineData("name: A\nsteps:\n  - report: { save_to: .saffron/reports/ }\n", 3, "save_to is no longer part of a workflow: Saffron keeps a workflow's report in its own store and shows it in the thread. Delete the save_to line.")]
    [InlineData("name: A\nsteps:\n  - report: { headline: { title: Security, field: ghost.verdict } }\n", 3, "names the step ghost, which is not in this workflow.")]
    [InlineData("name: A\nsteps:\n  - id: i\n    agent: infosec\n  - report: { headline: { title: Security, field: i } }\n", 5, "headline's field is one field of a step, such as infosec.verdict.")]
    [InlineData("name: A\nsteps:\n  - id: i\n    agent: infosec\n  - report: { headline: { title: Security, field: thread.task } }\n", 5, "headline's field is one field of a step, such as infosec.verdict.")]
    [InlineData("name: A\nsteps:\n  - id: i\n    agent: infosec\n  - report: { headline: { field: i.verdict } }\n", 5, "title is missing.")]
    [InlineData("name: A\nsteps:\n  - id: i\n    agent: infosec\n  - report: { headline: { title: \"Secu\u202Erity\", field: i.verdict } }\n", 5, "title has a character that draws as nothing")]
    [InlineData("name: A\nsteps:\n  - id: i\n    agent: infosec\n  - report: { headline: { title: Security, field: i.verdict, colour: red } }\n", 5, "Unknown key colour.")]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: project.commands.Check\n", 3, "run names a project command as project.commands.<name>")]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: make\n    with: { x: thread.task }\n", 5, "A run step takes no with:")]
    [InlineData("name: A\nsteps:\n  - agent: Developer\n", 3, "which is not an agent's name.")]
    [InlineData("name: A\nsteps:\n  - id: g\n    gate: { show: [thread.task] }\n", 4, "not a step's field")]
    [InlineData("name: A\nsteps:\n  - id: g\n    gate: { answers: [ok, ok] }\n", 4, "The answer ok")]
    [InlineData("name: A\ninputs:\n  brief: { from: task, default: x }\nsteps:\n  - agent: developer\n", 3, "both from and default")]
    [InlineData("name: |\n  two\n  lines\nsteps:\n  - agent: developer\n", 1, "name is more than one line.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    with: { \"abc\\n\": developer.summary }\n", 4, "The name abc\n in with is not")]
    [InlineData("name: A\ninputs:\n  \"abc\\n\": { from: task }\nsteps:\n  - agent: developer\n", 3, "The input abc\n is not")]
    public void Each_problem_names_its_line(string text, int line, string reason)
    {
        DefinitionFormatException problem = Problem(text);

        problem.Line.ShouldBe(line);
        problem.Message.ShouldContain(reason);
    }

    [Theory]
    [InlineData("    optional: true\n", true)]
    [InlineData("    optional: false\n", false)]
    [InlineData("", false)]
    public void A_run_step_naming_a_project_command_may_be_optional(string line, bool optional)
    {
        // ADR 0064, point 1.
        WorkflowDefinition workflow = Parse($"name: A\nsteps:\n  - agent: developer\n  - id: check\n    run: project.commands.check\n{line}");

        (workflow.Steps[1].ShouldBeOfType<RunBlock>().Optional, workflow.RequiredProjectCommands().Count).ShouldBe((optional, optional ? 0 : 1));
    }

    [Theory]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: make test\n    optional: true\n", 5, "optional is only for a run step that names a project command")]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: make test\n    optional: false\n", 5, "optional is only for a run step that names a project command")]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: project.commands.check\n    optional: maybe\n", 5, "optional is true or false.")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    optional: true\n", 4, "Unknown key optional.")]
    public void Optional_anywhere_but_a_project_commands_run_step_is_a_problem_at_its_line(string text, int line, string reason)
    {
        // ADR 0064, point 1: only project.commands.<name> can be missing, so only it can be optional.
        DefinitionFormatException problem = Problem(text);

        (problem.Line, problem.Message.Contains(reason, StringComparison.Ordinal)).ShouldBe((line, true), problem.Message);
    }

    // --- Feature 0028, AC-1 and AC-3: stop_when_unchanged, and a run step's baseline

    private const string LoopWith = "name: A\nsteps:\n  - loop:\n      until: d.ok == true\nLINE      steps:\n        - id: d\n          agent: developer\n";

    [Theory]
    [InlineData("", true)]
    [InlineData("      stop_when_unchanged: true\n", true)]
    [InlineData("      stop_when_unchanged: false\n", false)]
    public void A_loop_stops_when_unchanged_unless_it_says_not_to(string line, bool stops) =>
        Parse(LoopWith.Replace("LINE", line, StringComparison.Ordinal)).Steps[0].ShouldBeOfType<LoopBlock>().StopWhenUnchanged.ShouldBe(stops);

    [Theory]
    [InlineData("      stop_when_unchanged: sometimes\n")]
    [InlineData("      stop_when_unchanged: [true]\n")]
    public void A_stop_when_unchanged_that_is_not_true_or_false_is_refused_at_its_line(string line)
    {
        DefinitionFormatException problem = Problem(LoopWith.Replace("LINE", line, StringComparison.Ordinal));

        (problem.Line, problem.Message.Contains("stop_when_unchanged", StringComparison.Ordinal)).ShouldBe((5, true), problem.Message);
    }

    [Fact]
    public void A_run_step_may_name_an_earlier_run_step_as_its_baseline()
    {
        WorkflowDefinition workflow = Parse("name: A\nsteps:\n  - id: before\n    run: make test\n  - agent: developer\n  - id: after\n    run: make test\n    baseline: before\n");

        workflow.Steps[2].ShouldBeOfType<RunBlock>().Baseline.ShouldBe("before");
    }

    [Fact]
    public void A_check_may_name_Saffrons_own_check_before_the_change_as_its_baseline()
    {
        WorkflowDefinition workflow = Parse("name: A\nsteps:\n  - agent: developer\n  - id: check\n    run: project.commands.check\n    optional: true\n    baseline: baseline\n");

        workflow.Steps[1].ShouldBeOfType<RunBlock>().Baseline.ShouldBe(StartingCheck.StepId);
    }

    [Theory]
    [InlineData("name: A\nsteps:\n  - agent: developer\n  - id: after\n    run: make test\n    baseline: nowhere\n", 6, "baseline names nowhere, which is not an earlier run step")]
    [InlineData("name: A\nsteps:\n  - id: dev\n    agent: developer\n  - id: after\n    run: make test\n    baseline: dev\n", 7, "baseline names dev, which is not an earlier run step")]
    [InlineData("name: A\nsteps:\n  - id: after\n    run: make test\n    baseline: later\n  - id: later\n    run: make test\n", 5, "baseline names later, which is not an earlier run step")]
    [InlineData("name: A\nsteps:\n  - id: after\n    run: make test\n    baseline: after\n", 5, "baseline names after, which is not an earlier run step")]
    [InlineData("name: A\nsteps:\n  - id: after\n    run: make test\n    baseline: baseline\n", 5, "baseline names baseline, which is not an earlier run step")]
    [InlineData("name: A\nsteps:\n  - agent: developer\n    baseline: x\n", 4, "Unknown key baseline.")]
    public void A_baseline_that_is_not_an_earlier_run_step_is_refused_at_its_line(string text, int line, string reason)
    {
        DefinitionFormatException problem = Problem(text);

        (problem.Line, problem.Message.Contains(reason, StringComparison.Ordinal)).ShouldBe((line, true), problem.Message);
    }

    [Theory]
    [InlineData("name: A\nsteps:\n  - id: dev\n    agent: developer\n  - id: ship\n    publish:\n      pull_request: { body_from: dev }\n", 7, WorkflowParser.BodyFromShape)]
    [InlineData("name: A\nsteps:\n  - id: dev\n    agent: developer\n  - id: ship\n    publish:\n      pull_request: { body_from: dev.summary.text }\n", 7, WorkflowParser.BodyFromShape)]
    [InlineData("name: A\nsteps:\n  - id: dev\n    agent: developer\n  - id: ship\n    publish:\n      pull_request: { body_from: thread.task }\n", 7, WorkflowParser.BodyFromShape)]
    [InlineData("name: A\nsteps:\n  - id: ship\n    publish:\n      pull_request: { body_from: dev.summary }\n  - id: dev\n    agent: developer\n", 5, "body_from names dev, which is not a step before this one.")]
    [InlineData("name: A\nsteps:\n  - id: ship\n    publish:\n      pull_request: { body_from: ship.commit }\n", 5, "body_from names ship, which is not a step before this one.")]
    public void A_pull_requests_body_that_is_not_a_field_of_an_earlier_step_is_refused_at_its_line(string text, int line, string reason)
    {
        // Feature 0035, AC-4.
        DefinitionFormatException problem = Problem(text);

        (problem.Line, problem.Message.Contains(reason, StringComparison.Ordinal)).ShouldBe((line, true), problem.Message);
    }

    [Fact]
    public void A_pull_requests_body_naming_one_field_of_an_earlier_step_parses()
    {
        WorkflowDefinition workflow = Parse("name: A\nsteps:\n  - id: dev\n    agent: developer\n  - id: ship\n    publish:\n      pull_request: { body_from: dev.summary }\n");

        workflow.Steps[1].ShouldBeOfType<PublishBlock>().BodyFrom.ShouldBe("dev.summary");
    }

    [Theory]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: npm ci\n    network: true\n", 5)]
    [InlineData("name: A\nsteps:\n  - id: c\n    run: project.commands.check\n    network: false\n", 5)]
    public void A_run_step_cannot_ask_for_the_network(string text, int line)
    {
        // Feature 0024, AC-2: only an agent's command can ask, and the user approves each run.
        DefinitionFormatException problem = Problem(text);

        (problem.Line, problem.Message).ShouldBe((line, WorkflowParser.RunStepNetwork));
    }

    [Fact]
    public void The_run_step_network_error_says_why_and_what_can_ask()
    {
        WorkflowParser.RunStepNetwork.ShouldBe(
            "A run step cannot ask for the network. Delete the network line: an agent's command can ask for it, and the user approves each run.");
    }

    [Fact]
    public void A_command_named_by_an_optional_and_a_required_step_is_required()
    {
        WorkflowDefinition workflow = Parse("name: A\nsteps:\n  - agent: d\n  - id: a\n    run: project.commands.check\n    optional: true\n  - id: b\n    run: project.commands.check\n  - id: c\n    run: project.commands.lint\n    optional: true\n");

        (string.Join(',', workflow.ProjectCommands()), string.Join(',', workflow.RequiredProjectCommands())).ShouldBe(("check,lint", "check"));
    }

    [Fact]
    public void A_duplicate_key_and_a_yaml_error_are_problems_with_lines()
    {
        Problem("name: A\nname: B\nsteps:\n  - agent: d\n").Message.ShouldContain("A key appears twice.");
        Problem("name: A\nsteps:\n  - agent: [d\n").Line.ShouldNotBeNull();
    }

    [Fact]
    public void The_file_name_size_depth_and_count_are_capped()
    {
        Problem("name: A\nsteps:\n  - agent: d\n", "Cycle.yml").Message.ShouldContain("file name");
        Problem("name: A\nsteps:\n  - agent: d\n", "cycle.yaml").Message.ShouldContain("ending .yml");
        Problem("name: A\n# " + new string('x', WorkflowParser.MaxBytes) + "\nsteps:\n  - agent: d\n").Message.ShouldContain("larger than 256 KiB");

        string deep = "name: A\nsteps:\n";
        string indent = "  ";
        for (int level = 0; level < WorkflowParser.MaxDepth; level++)
        {
            deep += $"{indent}- if: d.x == 1\n{indent}  steps:\n";
            indent += "    ";
        }

        deep += $"{indent}- agent: d\n";
        Problem(deep).Message.ShouldContain("nested more than 8 deep");

        string many = "name: A\nsteps:\n" + string.Concat(Enumerable.Range(0, WorkflowParser.MaxBlocks + 1).Select(n => $"  - id: s{n}\n    agent: d\n"));
        Problem(many).Message.ShouldContain("more than 200 blocks");
    }

    [Fact]
    public void Conditions_nest_four_deep_and_no_more()
    {
        static string Nested(int depth) => depth == 0 ? "d.x == 1" : $"{{ all: [ {Nested(depth - 1)} ] }}";

        Parse($"name: A\nsteps:\n  - agent: d\n  - if: {Nested(4)}\n    steps: [ {{ agent: e }} ]\n");
        Problem($"name: A\nsteps:\n  - agent: d\n  - if: {Nested(5)}\n    steps: [ {{ agent: e }} ]\n").Message.ShouldContain("nested more than 4 deep");
    }

    [Fact]
    public void A_loops_until_and_an_ifs_condition_keep_their_text_as_written_for_the_stages_view()
    {
        // Feature 0018, AC-1 and AC-4: "IF · <condition as written>", "... loop until <condition as written>".
        WorkflowDefinition definition = Parse(
            "name: A\nsteps:\n  - loop:\n      until: 'reviewer.verdict  ==  \"approved\"'\n      steps:\n        - agent: reviewer\n"
            + "  - if: reviewer.verdict in [\"a\", \"b\"]\n    steps: [ { agent: e } ]\n");

        ((LoopBlock)definition.Steps[0]).UntilText.ShouldBe("reviewer.verdict  ==  \"approved\"");
        ((IfBlock)definition.Steps[1]).WhenText.ShouldBe("reviewer.verdict in [\"a\", \"b\"]");
    }

    [Fact]
    public void An_all_or_any_condition_is_written_back_joined_by_and_or_or_with_a_nested_one_in_brackets()
    {
        // Feature 0018, as built: a condition written as a list has no one line to show, so it is joined.
        WorkflowDefinition definition = Parse(
            "name: A\nsteps:\n  - agent: d\n  - if: { all: [ d.x == 1, { any: [ d.y == 2, d is skipped ] } ] }\n    steps: [ { agent: e } ]\n");

        ((IfBlock)definition.Steps[1]).WhenText.ShouldBe("d.x == 1 and (d.y == 2 or d is skipped)");
    }

    /// <summary>Records holding lists compare by reference; this compares <see cref="WithValue"/> trees by content.</summary>
    private sealed class WithValueComparer : IEqualityComparer<WithValue>
    {
        public bool Equals(WithValue? x, WithValue? y) => (x, y) switch
        {
            (WithList a, WithList b) => a.Items.SequenceEqual(b.Items, this),
            _ => object.Equals(x, y),
        };

        public int GetHashCode(WithValue obj) => 0;
    }
}
