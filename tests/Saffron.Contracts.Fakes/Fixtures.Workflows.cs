using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Slice 4a's UI (feature 0013, sections 5 and 6): a workflow thread with a header row per step (Main.dc.html's step
/// header), the new thread's agent list with a Workflows section (DQ-124), and WorkflowRows' step header in every state.
/// </summary>
public static partial class Fixtures
{
    public const string WorkflowSteps = "workflow-steps";
    public const string WorkflowMenu = "workflow-menu";

    /// <summary>A step header in every state WorkflowRows draws, for the geometry check (DQ-150). Not a thread that could happen.</summary>
    public const string WorkflowRows = "workflow-rows";

    /// <summary>Main's task run as two steps: the architect handed off, then the developer's step, the last, is done.</summary>
    private static IReadOnlyList<ThreadItem> WorkflowItems { get; } =
    [
        new UserMessageItem(1, "Put every model call behind one Provider interface, so Bedrock can be added later without touching core."),
        new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
        new AgentMessageItem(
            4,
            [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Plan in four steps: a Provider interface, an Anthropic adapter, a registry, and one contract test suite.")])],
            IsStreaming: false, WasInterrupted: false, "opus"),
        new StepHeaderItem(7, 2, "build", "developer", "sonnet", StepOutcome.Done),
        new AgentMessageItem(
            9,
            [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Core asks the provider for its models now, and the shared suite cancels a stream part-way.")])],
            IsStreaming: false, WasInterrupted: false, "sonnet"),
    ];

    /// <summary>WorkflowRows' step headers, top to bottom: Handed off, Done, Failed, no outcome, then the newest, which is running.</summary>
    private static IReadOnlyList<ThreadItem> WorkflowRowItems { get; } =
    [
        new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),
        new StepHeaderItem(3, 3, "review", "reviewer", "sonnet", StepOutcome.Done),
        new StepHeaderItem(4, 2, "build", "developer", "sonnet", StepOutcome.Failed),
        new StepHeaderItem(5, 2, "build", "developer", "sonnet"),
        new StepHeaderItem(6, 2, "build", "developer", "sonnet"),
    ];

    /// <summary>The agent list's rows: the built-in, a home agent, then the project's and the home workflows, one not run yet.</summary>
    private static IReadOnlyList<AgentChoice> WorkflowMenuChoices { get; } =
    [
        new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
        new("reviewer", "Reviews a change", AgentOrigin.EveryProject, null, "opus"),
        new("feature", "Plan, build and review a change", AgentOrigin.Project, null)
        {
            Kind = AgentChoiceKind.Workflow,
            Key = "workflow:feature",
            Title = "Feature build",
            StepAgents = ["architect", "developer", "reviewer"],
        },
        new("review-loop", null, AgentOrigin.Project, "review-loop.yml, line 6: Uses a loop block, which this version of Saffron can't run yet.")
        {
            Kind = AgentChoiceKind.Workflow,
            Key = "workflow:review-loop",
            Title = "Review loop",
        },
        new("release", "Cut a release", AgentOrigin.EveryProject, null)
        {
            Kind = AgentChoiceKind.Workflow,
            Key = "workflow:release",
            Title = "Release",
            StepAgents = ["sower", "reaper"],
        },
    ];

    private static FakeWorld WithWorkflowSteps(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(MainHeader(ThreadState.Done), WorkflowItems, new ComposerState(SendBlock.None, ReplyChips), ExampleEvents);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Done, ThreadStateReason.None), ProjectSaffron, 0));
        return world;
    }

    private static FakeWorld WithWorkflowRows(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(MainHeader(ThreadState.Working), WorkflowRowItems, new ComposerState(SendBlock.None, ReplyChips), ExampleEvents);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Working, ThreadStateReason.None), ProjectSaffron, 0));
        return world;
    }

    private static FakeWorld WithWorkflowMenu(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        ProjectSource source = new(ProjectSaffron);
        world.Workspace.Publish(new SelectionChanged(new NewThreadSelected(source)));
        world.Workspace.SetNewThread(new NewThreadState(
            source,
            new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron),
            string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip(ComposerChipIds.Agent, "assistant", IsLiteral: false, HasMenu: true), Chip(ComposerChipIds.Model, "sonnet", isLiteral: true)]),
            OtherWorkingThreads: 0));
        world.Threads.Agents = WorkflowMenuChoices;
        return world;
    }
}
