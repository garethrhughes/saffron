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

    /// <summary>Feature 0030: the agent chip's list drawn open with wrapping descriptions, to check it is not a strip.</summary>
    public const string AgentMenu = "agent-menu";

    /// <summary>The agent chip's list with the sheet's workflows that can't be chosen (LoopsAndStages, DQ-208, DQ-284).</summary>
    public const string WorkflowNeverStarts = "workflow-never-starts";

    /// <summary>A blocked agent that said a great deal: its box scrolls, and the card's sentence and buttons stay near (feature 0047, E-3).</summary>
    public const string RoundsBlockedLong = "rounds-blocked-long";

    /// <summary>The agent list of <see cref="WorkflowMenu"/>, where a start with a workflow is refused (WorkflowRows, DQ-148, DQ-151).</summary>
    public const string WorkflowRefused = "workflow-refused";

    /// <summary>A step header in every state WorkflowRows draws, for the geometry check (DQ-150). Not a thread that could happen.</summary>
    public const string WorkflowRows = "workflow-rows";

    /// <summary>A loop that used its rounds and asks the user (feature 0016, section 4; WsRounds): the rounds card.</summary>
    public const string RoundsExhausted = "rounds-exhausted";

    /// <summary>Feature 0028, round 2: a loop whose round changed nothing asks the user, its check failing the same way.</summary>
    public const string RoundsUnchanged = "rounds-unchanged";

    /// <summary>Feature 0028, round 2: an agent said it is blocked, and its words are the card's field.</summary>
    public const string RoundsBlocked = "rounds-blocked";

    /// <summary>A gate that waits for the user's sign-off (feature 0016, section 5; ThreadCards, DQ-10): the sign-off card.</summary>
    public const string GateWaiting = "gate-waiting";

    /// <summary>Feature 0034, AC-7 (DQ-237 provisional): a thread held at its start by the card asking to accept the project's commands.</summary>
    public const string CommandsCard = "commands-card";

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

    /// <summary>
    /// The agent list's rows as WorkflowRows draws its Workflows section (DQ-124, DQ-145, DQ-146): two that can run, one
    /// a project's file hides, one not run yet, and one whose file has a problem (its file name, as the engine gives it).
    /// </summary>
    private static IReadOnlyList<AgentChoice> WorkflowMenuChoices { get; } =
    [
        new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
        new("architect", "Plans a change", AgentOrigin.Project, null, "opus"),
        new("developer", "Builds it", AgentOrigin.Project, null, "sonnet"),
        new("reviewer", "Reviews a change", AgentOrigin.Project, null, "sonnet"),
        Workflow("feature", "Plan, build and review", AgentOrigin.Project, null, ["architect", "developer", "reviewer"]),
        Workflow("release-notes", "Release notes", AgentOrigin.Project, null, ["sower", "reaper"]),
        Workflow("nightly-triage", "Nightly triage", AgentOrigin.EveryProject, "Hidden: this project has a workflow of the same file name.", null),
        Workflow("diff-review", "Diff review", AgentOrigin.EveryProject, "A step uses thread.diff, which this version of Saffron can't give yet.", null),
        Workflow("broken", "broken", AgentOrigin.EveryProject, "broken.yml, line 7: until needs a field and a value.", null),
    ];

    private static IReadOnlyList<AgentChoice> NeverStartsChoices { get; } =
    [
        new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
        Workflow("build-with-review", "Build with review", AgentOrigin.Project, null, ["architect", "developer", "reviewer"]),
        Workflow("nightly", "Nightly check", AgentOrigin.Project, "It needs a check, and this project has no command for it.", null),
        Workflow("tidy", "Tidy up", AgentOrigin.Project, "It has no agent step, so there is nothing to start with.", null) with { StepCount = 1 },
        Workflow("release", "Release", AgentOrigin.Project, "It begins with a sign-off. Put an agent step first.", null) with { StepCount = 4 },
        Workflow("sweep", "Sweep", AgentOrigin.Project, "Its agents carry two different skills named review.", null) with { StepCount = 3 },
    ];

    private static AgentChoice Workflow(string file, string title, AgentOrigin origin, string? unavailable, IReadOnlyList<string>? agents) =>
        new(file, null, origin, unavailable)
        {
            Kind = AgentChoiceKind.Workflow,
            Key = "workflow:" + file,
            Title = title,
            StepAgents = agents,
        };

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

    /// <summary>WsRounds' thread: the steps of round 3, the reviewer's finding, then the rounds card.</summary>
    private static IReadOnlyList<ThreadItem> RoundsItems { get; } =
    [
        new UserMessageItem(1, "Put every model call behind one Provider interface, so Bedrock can be added later without touching core."),
        new StepHeaderItem(2, 1, "plan", "architect", "opus", StepOutcome.HandedOff),

        // Rounds 1 and 2 fold into one row above round 3 (WsRounds).
        new StepHeaderItem(3, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 1),
        new StepHeaderItem(4, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 1),
        new StepHeaderItem(5, 2, "build", "developer", "sonnet", StepOutcome.HandedOff, 2),
        new StepHeaderItem(6, 3, "review", "reviewer", "sonnet", StepOutcome.Done, 2),
        new StepHeaderItem(7, 3, "review", "reviewer", "sonnet", StepOutcome.Done) { Round = 3 },
        new AgentMessageItem(
            9,
            [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Cancelling stops events reaching core, but AnthropicProvider leaves the request open underneath. It should abort it.")])],
            IsStreaming: false, WasInterrupted: false, "sonnet"),
    ];

    private static FakeWorld WithRoundsExhausted(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        ThreadHeader header = MainHeader(ThreadState.NeedsYou) with { Reason = ThreadStateReason.RoundsExhausted };
        world.Threads.AddThread(header, RoundsItems, new ComposerState(SendBlock.AwaitingApproval, ReplyChips), ExampleEvents, rounds: new RoundsCard(10, 3, "reviewer"));
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted), ProjectSaffron, 0));
        return world;
    }

    private static FakeWorld WithRoundsEnded(TimeProvider? time, RoundsCard card)
    {
        FakeWorld world = ActiveThread(time);
        ThreadHeader header = MainHeader(ThreadState.NeedsYou) with { Reason = ThreadStateReason.RoundsExhausted };
        world.Threads.AddThread(header, RoundsItems, new ComposerState(SendBlock.AwaitingApproval, ReplyChips), ExampleEvents, rounds: card);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted), ProjectSaffron, 0));
        return world;
    }

    private static RoundsCard UnchangedCard { get; } = new(10, 2, "reviewer") { Reason = LoopEndReason.Unchanged, Checks = true };

    private static RoundsCard BlockedCard { get; } = new(10, 1, "developer")
    {
        Reason = LoopEndReason.Blocked,
        Blocked = new MarkedText("The three failing tests are in the payments module, which this task does not touch.\nThey failed before the change too: see the baseline.", []),
    };

    private static RoundsCard LongBlockedCard { get; } = BlockedCard with
    {
        Blocked = new MarkedText(string.Join('\n', Enumerable.Range(1, 80).Select(line => $"Test {line} of the payments module fails before the change too.")), []),
    };

    /// <summary>ThreadCards' gate: the architect handed off to the gate "design review", which shows its plan and file.</summary>
    private static FakeWorld WithGateWaiting(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        ThreadHeader header = MainHeader(ThreadState.NeedsYou) with { Reason = ThreadStateReason.Gate };
        GateCard gate = new(
            RequestSeq: 8,
            "design review",
            [
                new ReturnedField("architect.plan", ReturnedValueKind.Text, ["Plan in four steps: a Provider interface, an Anthropic adapter, a registry and one contract suite."]),
                new ReturnedField("architect.files", ReturnedValueKind.Paths, ["docs/plans/provider-interface.md"], PathLines: 1),
            ],
            ["accept", "revise"],
            Agent: "architect",
            Round: 1,
            MaxRounds: 3);
        world.Threads.AddThread(header, WorkflowItems.Take(3), new ComposerState(SendBlock.AwaitingApproval, ReplyChips), ExampleEvents, gate: gate);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.NeedsYou, ThreadStateReason.Gate), ProjectSaffron, 0));
        return world;
    }

    /// <summary>Feature 0034, AC-7: the acceptance card, a command from the project's file and two an agent named, one of them overridden by the file, before any step.</summary>
    private static FakeWorld WithCommandsCard(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        ThreadHeader header = MainHeader(ThreadState.NeedsYou) with { Reason = ThreadStateReason.Gate };
        GateCard card = new(RequestSeq: 2, "project-commands", [], ["accept", "not_now"])
        {
            Kind = GateCardKind.ProjectCommands,
            Commands =
            [
                new CommandToAccept("test", "dotnet test Saffron.slnx", ProjectCommandOrigin.Repository),
                new CommandToAccept("lint", "dotnet format Saffron.slnx --verify-no-changes", ProjectCommandOrigin.Agent),
                new CommandToAccept("test", "dotnet test", ProjectCommandOrigin.Agent) { ShadowedBy = ProjectCommandOrigin.Repository },
            ],
        };
        world.Threads.AddThread(header, WorkflowItems.Take(1), new ComposerState(SendBlock.AwaitingApproval, ReplyChips), ExampleEvents, gate: card);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.NeedsYou, ThreadStateReason.Gate), ProjectSaffron, 0));
        return world;
    }

    private static FakeWorld WithWorkflowRefused(TimeProvider? time)
    {
        FakeWorld world = WithWorkflowMenu(time);
        world.Threads.RefuseAgentsWith = "Its agents carry two different skills named engineering-rules.";
        return world;
    }

    /// <summary>
    /// Feature 0030: the new thread's agent chip with rows whose descriptions wrap to a second line, as the built-in
    /// assistant's does, over three sections that together stay under the list's 360 px cap. Drawn open, after the read.
    /// </summary>
    private static IReadOnlyList<AgentChoice> AgentMenuChoices { get; } =
    [
        new("assistant", "Saffron's own assistant: no instructions of its own, every tool.", AgentOrigin.BuiltIn, null),
        new("reviewer", "Reviews a change against the project's rules, and says what it would fix first.", AgentOrigin.Project, null, "sonnet"),
        new("triage", "Reads a new issue, finds the code it points at, and says whether it is a bug.", AgentOrigin.EveryProject, null, "sonnet"),
    ];

    private static FakeWorld WithWorkflowMenu(TimeProvider? time, IReadOnlyList<AgentChoice>? choices = null)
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
        world.Threads.Agents = choices ?? WorkflowMenuChoices;
        return world;
    }
}
