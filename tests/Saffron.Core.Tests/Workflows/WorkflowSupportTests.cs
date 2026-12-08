using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0015, DQ-146: the menu's line for a block this build does not run names no slice of the build plan.</summary>
public sealed class WorkflowSupportTests
{
    private static readonly WorkflowBlock[] BlocksNotRun =
    [
        new PublishBlock("publish", 4, null),
        new CallBlock(null, 4, "other", []),
    ];

    private static WorkflowDefinition Of(params WorkflowBlock[] blocks) => new("flow", "Flow", null, [], blocks);

    [Fact]
    public void Every_block_not_run_yet_says_this_version_cannot_run_it() =>
        BlocksNotRun.Select(WorkflowSupport.Reason).ShouldBe(BlocksNotRun.Select(block => $"Uses a {block.Kind} block, which this version of Saffron can't run yet."));

    [Fact]
    public void Every_block_but_publish_and_call_runs()
    {
        // Feature 0016, streams A to C: loop, if, gate, run and report run; a workflow is choosable only when every block it uses runs.
        AgentBlock step = new("developer", 3, "developer", [], StepContext.Fresh, null);
        WorkflowBlock gate = new GateBlock("ok", 4, [], []);
        WorkflowBlock run = new RunBlock("tests", 5, "dotnet test", []);
        WorkflowBlock report = new ReportBlock(null, 6, "all", "reports");

        WorkflowSupport.FirstNotRun(Of(new LoopBlock(null, 1, new SkippedCondition("developer"), 2, OnExhausted.Ask, [new IfBlock(null, 2, new SkippedCondition("developer"), [step, gate], [run])]), report))
            .ShouldBeNull();
        WorkflowSupport.FirstNotRun(Of(step, BlocksNotRun[0])).ShouldBe(BlocksNotRun[0]);
        WorkflowSupport.FirstNotRun(Of(new IfBlock(null, 1, new SkippedCondition("developer"), [step], [BlocksNotRun[1]]))).ShouldBe(BlocksNotRun[1]);
    }

    [Fact]
    public void A_step_given_the_diff_runs()
    {
        // Feature 0016, AC-8: thread.diff is given, so DQ-146's sentence for it is gone.
        AgentBlock review = new("review", 4, "reviewer", [new WithEntry("diff", new WithReference(new Reference(ReferenceKind.Thread, References.Diff, [])))], StepContext.Fresh, null);

        WorkflowSupport.FirstNotRun(Of(review)).ShouldBeNull();
    }
}
