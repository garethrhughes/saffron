using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0015, DQ-146: the menu's line for a block this build does not run names no slice of the build plan.</summary>
public sealed class WorkflowSupportTests
{
    private static readonly WorkflowBlock[] BlocksNotRun =
    [
        new CallBlock(null, 4, "other", []),
    ];

    private static WorkflowDefinition Of(params WorkflowBlock[] blocks) => new("flow", "Flow", null, [], blocks);

    [Fact]
    public void Every_block_not_run_yet_says_this_version_cannot_run_it() =>
        BlocksNotRun.Select(WorkflowSupport.Reason).ShouldBe(BlocksNotRun.Select(block => $"Uses a {block.Kind} block, which this version of Saffron can't run yet."));

    [Fact]
    public void Every_block_but_call_runs()
    {
        // Feature 0016, streams A to C: loop, if, gate, run and report run; feature 0035, AC-1: and publish. A workflow is
        // choosable only when every block it uses runs.
        AgentBlock step = new("developer", 3, "developer", [], StepContext.Fresh, null);
        WorkflowBlock gate = new GateBlock("ok", 4, [], []);
        WorkflowBlock run = new RunBlock("tests", 5, "dotnet test", []);
        WorkflowBlock report = new ReportBlock(null, 6, "all");
        WorkflowBlock publish = new PublishBlock("publish", 7, null);

        WorkflowSupport.FirstNotRun(Of(new LoopBlock(null, 1, new SkippedCondition("developer"), 2, OnExhausted.Ask, [new IfBlock(null, 2, new SkippedCondition("developer"), [step, gate], [run])]), report, publish))
            .ShouldBeNull();
        WorkflowSupport.FirstNotRun(Of(step, BlocksNotRun[0])).ShouldBe(BlocksNotRun[0]);
        WorkflowSupport.FirstNotRun(Of(new IfBlock(null, 1, new SkippedCondition("developer"), [step], [BlocksNotRun[0]]))).ShouldBe(BlocksNotRun[0]);
    }

    [Theory]
    [InlineData("developer.summary", null)]
    [InlineData("developer.nothing", "body_from names developer.nothing, which developer does not return.")]
    [InlineData("ok.feedback", null)]
    [InlineData("ok.verdict", "body_from names ok.verdict, which ok does not return.")]
    [InlineData("tests.output", null)]
    [InlineData("report.path", null)]
    [InlineData("first.committed", null)]
    public void A_pull_requests_body_names_a_field_its_step_returns(string bodyFrom, string? problem)
    {
        // Feature 0035, AC-4: body_from is one field of an earlier step's declared output, or the workflow does not load.
        ReturnsDeclaration returns = new([new ReturnField("summary", ReturnFieldType.Text, null, [], [])]);
        WorkflowDefinition workflow = Of(
            new AgentBlock("developer", 3, "developer", [], StepContext.Fresh, null), new GateBlock("ok", 4, [], []), new RunBlock("tests", 5, "dotnet test", []),
            new ReportBlock("report", 6, "all"), new PublishBlock("first", 7, null), new PublishBlock("publish", 9, bodyFrom));

        (int Line, string Message)? found = WorkflowSupport.BodyFromProblem(workflow, agent => agent == "developer" ? returns : null);

        found.ShouldBe(problem is null ? null : (9, problem));
    }

    [Fact]
    public void A_step_given_the_diff_runs()
    {
        // Feature 0016, AC-8: thread.diff is given, so DQ-146's sentence for it is gone.
        AgentBlock review = new("review", 4, "reviewer", [new WithEntry("diff", new WithReference(new Reference(ReferenceKind.Thread, References.Diff, [])))], StepContext.Fresh, null);

        WorkflowSupport.FirstNotRun(Of(review)).ShouldBeNull();
    }

    [Theory]
    [InlineData("verdict", null)]
    [InlineData("touches_security", null)]
    [InlineData("summary", "infosec.summary is not a one_of or boolean field that infosec returns, so a headline cannot name it.")]
    [InlineData("nothing", "infosec.nothing is not a one_of or boolean field that infosec returns, so a headline cannot name it.")]
    public void A_headline_names_a_one_of_or_boolean_field_an_agent_returns(string field, string? problem)
    {
        // Review of 3206997, Minor 5, and infosec's note: a headline shows a value from a closed set, never free text.
        ReturnsDeclaration returns = new(
        [
            new ReturnField("verdict", ReturnFieldType.OneOf, null, ["approved", "requires_changes"], []),
            new ReturnField("touches_security", ReturnFieldType.Boolean, null, [], []),
            new ReturnField("summary", ReturnFieldType.Text, null, [], []),
        ]);
        AgentBlock infosec = new("infosec", 3, "infosec", [], StepContext.Fresh, null);
        WorkflowDefinition workflow = Of(infosec, Headlined(new Reference(ReferenceKind.Step, "infosec", [field])));

        WorkflowSupport.HeadlineProblem(workflow, agent => agent == "infosec" ? returns : null).ShouldBe(problem is null ? ((int, string)?)null : (7, problem));
    }

    [Fact]
    public void A_headline_may_name_a_gates_decision_and_never_a_run_steps_field()
    {
        WorkflowDefinition gated = Of(new GateBlock("ok", 3, [], ["accept", "stop"]), Headlined(new Reference(ReferenceKind.Step, "ok", ["decision"])));
        WorkflowDefinition ran = Of(new RunBlock("check", 3, "make", []), Headlined(new Reference(ReferenceKind.Step, "check", ["exit_code"])));

        (WorkflowSupport.HeadlineProblem(gated, _ => null), WorkflowSupport.HeadlineProblem(ran, _ => null)).ShouldBe(
            (((int, string)?)null, (7, "check.exit_code is not a one_of or boolean field that check returns, so a headline cannot name it.")));
    }

    private static ReportBlock Headlined(Reference field) => new(null, 7, "all") { Headline = new ReportHeadline("Security review", field) };
}
