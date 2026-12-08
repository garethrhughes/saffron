using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0015, DQ-146: the menu's line for a block this build does not run names no slice of the build plan.</summary>
public sealed class WorkflowSupportTests
{
    private static readonly WorkflowBlock[] BlocksNotRun =
    [
        new LoopBlock(null, 4, new SkippedCondition("review"), null, OnExhausted.Fail, []),
        new IfBlock(null, 4, new SkippedCondition("review"), [], []),
        new GateBlock("ok", 4, [], []),
        new RunBlock("tests", 4, "dotnet test", []),
        new ReportBlock(null, 4, "review", "report.md"),
        new PublishBlock("publish", 4, null),
        new CallBlock(null, 4, "other", []),
    ];

    [Fact]
    public void Every_block_not_run_yet_says_this_version_cannot_run_it() =>
        BlocksNotRun.Select(WorkflowSupport.Reason).ShouldBe(BlocksNotRun.Select(block => $"Uses a {block.Kind} block, which this version of Saffron can't run yet."));

    [Fact]
    public void Loop_if_and_gate_run_and_run_and_report_do_not_yet()
    {
        // Feature 0016, streams A and B: loop, if and gate become runnable; a workflow is choosable only when every block it uses runs.
        AgentBlock step = new("developer", 3, "developer", [], StepContext.Fresh, null);
        WorkflowDefinition Of(params WorkflowBlock[] blocks) => new("flow", "Flow", null, [], blocks);

        WorkflowSupport.FirstNotRun(Of(new LoopBlock(null, 1, new SkippedCondition("developer"), 2, OnExhausted.Ask, [new IfBlock(null, 2, new SkippedCondition("developer"), [step], [])]))).ShouldBeNull();
        WorkflowBlock gate = new GateBlock("ok", 4, [], []);
        WorkflowSupport.FirstNotRun(Of(new LoopBlock(null, 1, new SkippedCondition("developer"), 2, OnExhausted.Ask, [step, gate]))).ShouldBeNull();
        WorkflowBlock run = new RunBlock("tests", 4, "dotnet test", []);
        WorkflowSupport.FirstNotRun(Of(new IfBlock(null, 1, new SkippedCondition("developer"), [step], [run]))).ShouldBe(run);
        WorkflowBlock report = new ReportBlock(null, 4, "all", "reports");
        WorkflowSupport.FirstNotRun(Of(step, report)).ShouldBe(report);
    }

    [Fact]
    public void A_step_given_the_diff_says_this_version_cannot_give_it_yet() =>
        WorkflowSupport.Reason(new AgentBlock("review", 4, "reviewer", [], StepContext.Fresh, null))
            .ShouldBe("A step uses thread.diff, which this version of Saffron can't give yet.");
}
