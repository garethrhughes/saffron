using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The named fixtures the Linux head shows in place of the engine (feature brief 0001, section 7.3): the
/// three frames' own example content, and scripted states no frame draws. A name may end in
/// <c>@workspace</c> or <c>@providers</c> to choose the screen it opens on.
/// The vendor's names appear here because this is example content; production UI code never writes them.
/// </summary>
public static partial class Fixtures
{
    public const string WsNew = "WsNew";
    public const string Main = "Main";
    public const string Providers = "Providers";

    /// <summary>Settings, Projects with a project open (docs/design/SettingsProjectCommands.dc.html; feature 0047, round D).</summary>
    public const string SettingsProjectCommands = "SettingsProjectCommands";

    /// <summary>The same with a project of three folders with project files (feature 0051, AC-31; the headings of docs/design/RunAnswers.dc.html, DQ-552).</summary>
    public const string SettingsProjectParts = "SettingsProjectParts";

    /// <summary>Settings, Sandbox (docs/design/SettingsSandbox.dc.html; feature 0047, round D).</summary>
    public const string SettingsSandbox = "SettingsSandbox";
    public const string Agents = "Agents";

    /// <summary>AgentsMarkdown.dc.html (DQ-88): developer open in the Markdown view with its third line edited and not saved.</summary>
    public const string AgentsMarkdown = "AgentsMarkdown";

    /// <summary>Skills.dc.html (feature 0011): the skill caveman open, its files SKILL.md and SOURCE.md, carried by developer and reviewer.</summary>
    public const string Skills = "Skills";
    /// <summary>
    /// No frame: developer open on a file longer than the editor, whose third line (a description over the limit) wraps
    /// over several rows and is the line its load problem names, as the owner's long SKILL.md was (2026-12-07). The live
    /// check of the editor's selection, scrolling and colouring runs on it.
    /// </summary>
    public const string AgentsLongFile = "agents-long-file";
    public const string FirstRun = "first-run";
    public const string KeychainUnavailable = "keychain-unavailable";
    public const string KeychainLocked = "keychain-locked";
    public const string TokenRejected = "token-rejected";
    public const string RuntimeMissing = "runtime-missing";
    public const string UsageLimit = "usage-limit";
    public const string Streaming = "streaming";
    public const string LongThread = "long-thread";
    public const string MigrationFailed = "migration-failed";
    public const string DatabaseNewer = "database-newer";
    public const string StorageUnavailable = "storage-unavailable";
    public const string Tools = "tools";
    public const string ToolsDenied = "tools-denied";
    public const string FailedAfterTools = "failed-after-tools";
    public const string RuntimeChanged = "runtime-changed";
    public const string RuntimeUntested = "runtime-untested";
    public const string WaitingApproval = "waiting-approval";
    public const string WaitingApprovalNoOffer = "waiting-approval-no-offer";
    public const string TwoWaiting = "two-waiting";

    /// <summary>A workflow's run step waiting for the user: the card names the workflow and where the command came from (infosec L-1, DQ-187).</summary>
    public const string WaitingRunStep = "waiting-run-step";

    /// <summary>Feature 0024 (review round 1, m4): a command that had the network, then one that asks for it, waiting on its card.</summary>
    public const string WaitingNetwork = "waiting-network";

    /// <summary>The network card of a command that starts in a folder and that the last commit doesn't list (DQ-513).</summary>
    public const string NetworkFolder = "waiting-network-folder";

    /// <summary>Feature 0039: a call of a connection's tool that was cut off, then the card that asks about another.</summary>
    public const string WaitingConnection = "waiting-connection";

    /// <summary>Feature 0047: the rows a connection's calls leave and the ones that say what was left out, then the plain card (ConnectionsUse.dc.html).</summary>
    public const string ConnectionRows = "connection-rows";

    /// <summary>Feature 0039 (security, M-1): the same card for a tool that takes as much as a server may send, laid out in 8,000 lines.</summary>
    public const string WaitingConnectionLong = "waiting-connection-long";

    /// <summary>Feature 0047: the same card with 60 numbered lines in what the tool takes, and in the cut-off call's result, so that each can be looked for in the pixels.</summary>
    public const string WaitingConnectionNumbered = "waiting-connection-numbered";

    /// <summary>Feature 0025 (review round 1, item 5): a command whose proxy reached one registry and refused another host.</summary>
    public const string RegistryRow = "registry-row";

    /// <summary>Feature 0034, AC-9 (DQ-238): a workflow's run of a detected project command, its source under its row.</summary>
    public const string RunRowSource = "run-row-source";

    /// <summary>A check that seems not to have started for want of a tool's version: its row, and the question before the change (feature 0051, AC-26 to AC-28).</summary>
    public const string MissingVersion = "missing-version";

    /// <summary>The card for a check of six projects, with a line that was allowed before, and the row of one that ran, with what it covered and what it didn't (feature 0051, AC-13 and AC-20).</summary>
    public const string CheckLines = "check-lines";
    public const string CheckCovered = "check-covered";

    /// <summary>Issues #83 and #84: the Main and WsNew frames' message boxes, whose text the head sets from code once <see cref="SetTextTwice"/> is typed.</summary>
    public const string MessageBox = "message-box";
    public const string MessageBoxNewThread = "message-box-new-thread";
    public const string SetTextTwice = "set";
    public const string FirstSetText = "one";
    public const string SecondSetText = "two\nlines";

    public const string NewThreadProject = "new-thread-project";
    public const string NewThreadNotARepo = "new-thread-not-a-repo";
    public const string ThreadInWorktree = "thread-in-worktree";
    public const string ProjectMissing = "project-missing";
    public const string DeleteWorktreeThread = "delete-worktree-thread";

    public const int LongThreadItems = 5000;

    private const char ScreenSeparator = '@';
    private const string ProjectSaffron = "saffron";
    private const string ProjectNotes = "squirrel-notes";
    private const string ProjectFragile = "fragile";
    private const string SaffronPath = "~/Documents/saffron";
    private const string WorktreeBranch = "feat/provider-interface";
    private const string MainBase = "main";
    private const string ProviderName = "Anthropic";
    private const string CredentialLabel = "Claude token";
    private const string RuntimeName = "Claude Code";
    private const string AccountName = "Claude";
    private const string RuntimeVersion = "2.1.332";
    private const string NewerRuntimeVersion = "2.1.340";
    private const string RuntimeFoundPath = "~/.local/bin/claude";
    private const string RuntimeVersionsFolder = "~/.local/share/claude/versions/";
    private const string ProjectFiles = "Claude files (CLAUDE.md, settings, hooks)";
    private const string SetupCommand = "claude setup-token";
    private const int LongThreadSeed = 20261130;
    private const int LongReplyParagraphs = 400;
    private const int ScriptedReplyRepeats = 36;

    public static readonly ThreadId MainThread = new("fixture-model-calls");
    public static readonly ThreadId WorkflowFileThread = new("fixture-workflow-file");
    public static readonly ThreadId OutlineThread = new("fixture-outline");
    public static readonly ThreadId EmbeddingThread = new("fixture-embedding");
    public static readonly ThreadId ScriptedThread = new("fixture-scripted");
    public static readonly ProviderId Provider = new("anthropic");

    /// <summary>The definition the Agents fixture opens, as the frame does.</summary>
    public static readonly DefinitionRef OpenDefinition = new(DefinitionKind.Agent, "developer", AgentOrigin.Project);

    /// <summary>The skill the Skills fixture opens, as the frame does.</summary>
    public static readonly DefinitionRef OpenSkill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);

    /// <summary>The definition the fixture called <paramref name="name"/> opens on the Agents and skills screen.</summary>
    public static DefinitionRef OpenedDefinition(string? name) => name is Skills or SkillsMoreThanFit ? OpenSkill : OpenDefinition;

    /// <summary>12:30 on the day the frames were exported: the usage-limit fixture's reset time.</summary>
    public static readonly DateTimeOffset UsageLimitResetsAt = new(2026, 11, 30, 12, 30, 0, TimeSpan.Zero);

    public static IReadOnlyList<string> Names { get; } =
    [
        WsNew, Main, Providers, Agents, AgentsMarkdown, Skills, AgentsLongFile, FirstRun, KeychainUnavailable, KeychainLocked, TokenRejected, RuntimeMissing, UsageLimit,
        Streaming, ReplyForms, ReplyTables, ReplyNested, ReplyLinks, ReplySheet, ReplySite, ReplyCopied, ReplyLinkWarning, ReplyLinkFailed, ReplyLinkFull, ReplyLong, ReplySlow, LongThread, MigrationFailed, DatabaseNewer, StorageUnavailable,
        Tools, ToolRows, TextSelection, TextSelectionLong, ToolsDenied, FailedAfterTools, RuntimeChanged, RuntimeUntested,
        WaitingApproval, WaitingApprovalNoOffer, TwoWaiting, WaitingRunStep, WaitingNetwork, WaitingConnection, WaitingConnectionLong, WaitingConnectionNumbered, ConnectionRows, RegistryRow, RunRowSource, MissingVersion, CheckLines, CheckCovered, CardAfterScroll, MessageBox, MessageBoxNewThread,
        NewThreadProject, NewThreadNotARepo, ThreadInWorktree, ProjectMissing, DeleteWorktreeThread,
        ThreadWithChanges, ThreadMoreMenu, ChangesScratchpad, ChangesNothingYet, ChangesNoChanges, ChangesNotRecorded, ChangesBinary, ChangesCut, ChangesNotes, Changes20000Lines, MoreThanFits, ManyFiles, Fades, SkillsMoreThanFit,
        ThreadReturned, SecondMiss,
        ChangesGitMissing, ChangesPanelFrame, ChangesWindow, ChangesRequestGoes,
        WorkflowSteps, WorkflowMenu, AgentMenu, WorkflowNeverStarts, RoundsBlockedLong, WorkflowRefused, WorkflowRows, RoundsExhausted, RoundsUnchanged, RoundsBlocked, GateWaiting, CommandsCard,
        WorkflowStrip, StagesOpen, StagesHeadline, StagesGiven, StagesGivenLong, FileView, FileViewRefused, FileViewLarge, FileViewFormatted, FileViewNotFormatted,
        WsDone,
        HeldDraft,
        WsDoneWarnings,
        WsDoneWarningsPush,
        WsDoneWarningsStop,
        WsDoneWarningsStopFull,
        WsDoneWarningsStopHooks,
        WsDonePullRequest,
        WsDonePullRequestOpen,
        WsDonePullRequestToken,
        WsDoneRule,
        WsDoneHooks,
        WsDoneNoWayOut,
        HeldPullRequest,
        WsDoneOutside,
        WsDoneOutsideList,
        RefusedOpened,
        NetworkFolder,
        WsDonePullRequestFull,
        CommitRowLong,
        WsAll,
        AllThreadsEmpty,
        ThreadQueued,
        AllThreadsPaused,
        ThreadPaused,
        SettingsGeneral,
        SettingsProjectCommands,
        SettingsProjectParts,
        ProjectRemoving,
        SettingsSandbox,
        AnswersList, AnswersBefore, AnswersRows, AnswersCard, AnswersSetting, AnswersWarning, AnswersNewThread,
        ConnectionsServers, ConnectionsLeft, ConnectionsEmpty, ConnectionsValue, ConnectionsFailed, ConnectionsFolder, ConnectionsFileProblem, ConnectionsRemoving, ConnectionsAdding,
        Terminal, TerminalEmpty, TerminalWaiting, TerminalWaitingLong, TerminalWaitingTall, TerminalWaitingUnseen, TerminalLive,
        Shell, ShellLooks, ShellLive, ShellBenchPlain, ShellBenchColoured, ShellBenchMarks, ShellBenchPlainTall, ShellBenchColouredTall, ShellBenchMarksTall, ShellLeaks,
        ShellPage, ShellPageSplit, ShellPageRunAgain, ShellPageBusy, ShellPageLive,
        ConnectionsQuestion, ConnectionsQuestionUnclear, ConnectionsQuestionChanged, ConnectionsProject, ConnectionsLine, ConnectionsSetting, ConnectionsMissing, ConnectionsPlain,
    ];

    /// <summary>The fixture called <paramref name="name"/>, or null when there is none.</summary>
    public static FakeWorld? Create(string name, TimeProvider? time = null)
    {
        string[] parts = name.Split(ScreenSeparator, 2);
        FakeWorld? world = parts[0] switch
        {
            WsNew => NewThread(time),
            Main => ActiveThread(time),
            Providers => Connected(time, FixtureScreen.Providers),
            Agents => AgentsAndSkills(time),
            AgentsMarkdown => AgentsAndSkills(time, MarkdownDeveloper(SavedDescription)),
            Skills => SkillPage(time),
            AgentsLongFile => LongFile(time),
            FirstRun => NotConnected(time, ProviderConnection.NotConnected, SecretStoreProblem.None, SendBlock.CredentialMissing, isStored: false),
            KeychainUnavailable => NotConnected(time, ProviderConnection.SecretStoreUnavailable, SecretStoreProblem.NoProvider, SendBlock.SecretStoreUnavailable, isStored: false),
            KeychainLocked => Locked(time),
            TokenRejected => Failed(time, ProviderConnection.CredentialRejected, SendBlock.CredentialRejected, new RunErrorItem(3, RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null)),
            RuntimeMissing => MissingRuntime(time),
            UsageLimit => Failed(time, ProviderConnection.Connected, SendBlock.None, new RunErrorItem(3, RunErrorKind.UsageLimit, Retryable: true, UsageLimitResetsAt)),
            Streaming => Stream(time),
            LongThread => Long(time),
            ReplyForms => Replied(time, FormsReply),
            ReplyTables => Replied(time, TablesReply),
            ReplyNested => Replied(time, NestedReply),
            ReplyLinks => Replied(time, LinksReply),
            ReplyLinkFull => Replied(time, FullLinkReply),
            ReplySheet or ReplySite or ReplyCopied or ReplyLinkWarning or ReplyLinkFailed => Replied(time, SheetReply),
            ReplyLong => LongMarkdown(time),
            ReplySlow => LongMarkdown(time, SlowReplyTokensPerSecond),
            MigrationFailed => new FakeWorld(time, new EngineStart(EngineStartOutcome.MigrationFailedAndRestored, FakeEngineHost.FixtureLogDirectory)),
            DatabaseNewer => new FakeWorld(time, new EngineStart(EngineStartOutcome.DatabaseNewerThanApp, FakeEngineHost.FixtureLogDirectory)),
            StorageUnavailable => new FakeWorld(time, new EngineStart(EngineStartOutcome.StorageUnavailable, FakeEngineHost.FixtureLogDirectory)),
            Tools => WithTools(time),
            ToolRows => WithToolRows(time),
            TextSelection or TextSelectionLong => WithTextToSelect(time, isLong: parts[0] == TextSelectionLong),
            ToolsDenied => WithDeniedTools(time),
            FailedAfterTools => FailedPartWay(time),
            RuntimeChanged => UntrustedRuntime(time, RuntimeTrust.Changed),
            RuntimeUntested => UntrustedRuntime(time, RuntimeTrust.Untested),
            // DQ-37/47: Always allow is always the exact command; no fixture offers a prefix any more.
            WaitingApproval => Waiting(time, [new WaitingCommand("npm install --save-dev msw", ApprovalOfferKind.Exact)]),
            WaitingApprovalNoOffer => Waiting(time, [new WaitingCommand("python3 scripts/stall.py", ApprovalOfferKind.None)]),
            TwoWaiting => Waiting(time, [new WaitingCommand("echo a", ApprovalOfferKind.Exact), new WaitingCommand("echo b", ApprovalOfferKind.Exact)]),
            WaitingRunStep => Waiting(time, [new WaitingCommand("dotnet test", ApprovalOfferKind.None, "Build with review", new RunCommandSource("check", AgentOrigin.Project))]),
            WaitingNetwork => Waiting(time, [new WaitingCommand("npm ci", ApprovalOfferKind.Network)], networked: "dotnet restore"),
            WaitingConnection => WithConnectionCard(time, "{\n  \"type\": \"object\",\n  \"required\": [\n    \"note\",\n    \"text\"\n  ]\n}"),
            WaitingConnectionLong => WithConnectionCard(
                time, "{\n  \"type\": \"object\",\n  \"enum\": [\n" + string.Concat(Enumerable.Repeat("    0,\n", 7_994)) + "    0\n  ]\n}"),
            WaitingConnectionNumbered => WithNumberedLines(time),
            ConnectionRows => WithConnectionRows(time),
            RegistryRow => WithRegistryUse(time),
            RunRowSource => WithRunRowSource(time),
            MissingVersion => WithMissingVersion(time),
            CheckLines => WithCheckLines(time),
            CheckCovered => WithCheckCovered(time),
            CardAfterScroll => WithCardToCome(time),
            MessageBox => ActiveThread(time),
            Terminal => WithTerminal(time),
            TerminalEmpty or TerminalLive => TerminalThread(time, ThreadState.Done, [], SendBlock.None),
            TerminalWaiting => WithTerminalWaiting(time),
            Shell or ShellLooks or ShellLive or ShellBenchPlain or ShellBenchColoured or ShellBenchMarks or ShellBenchPlainTall or ShellBenchColouredTall or ShellBenchMarksTall or ShellLeaks => WithTerminal(time),
            ShellPage or ShellPageSplit or ShellPageRunAgain or ShellPageBusy => WithTerminal(time, canRunAgain: true),
            ShellPageLive => WithShellLive(time),
            TerminalWaitingLong => WithTerminalWaiting(time, TerminalLongRows),
            TerminalWaitingTall => WithTerminalWaiting(time, TerminalLongRows, TerminalTallCommand),
            TerminalWaitingUnseen => WithTerminalWaiting(time, TerminalLongRows, TerminalUnseenCommand),
            MessageBoxNewThread => NewThread(time),
            NewThreadProject => ProjectForm(time),
            NewThreadNotARepo => NotARepository(time),
            ThreadInWorktree => InWorktree(time),
            ProjectMissing => MissingProject(time),
            DeleteWorktreeThread => DeletingWorktree(time),
            ThreadWithChanges or ThreadMoreMenu => WithChanges(time),
            WsDone or HeldDraft => Done(time),
            WsDoneWarnings => DoneWithWarnings(time),
            WsDoneWarningsPush => DoneWithPushWarnings(time),
            WsDoneWarningsStop => DoneWithWarningsAtPublish(time),
            WsDoneWarningsStopFull => DoneWithEverythingAtPublish(time),
            WsDoneWarningsStopHooks => DoneWithHooksChangedAtPublish(time),
            WsDonePullRequest => DoneWithPullRequest(time),
            WsDonePullRequestOpen => DoneWithOpenPullRequest(time),
            WsDonePullRequestToken => DoneAskingForToken(time),
            WsDoneRule => DoneWithRuleOpen(time),
            WsDoneHooks => DoneWithHooksChanged(time),
            WsDoneNoWayOut => DoneWithHooksChanged(time, offers: false),
            HeldPullRequest => DoneWithHeldPullRequest(time),
            WsDoneOutside or WsDoneOutsideList => DoneWithOutsideCommits(time),
            RefusedOpened => WithRefusedRows(time),
            NetworkFolder => Waiting(time, [new WaitingCommand("npm ci", ApprovalOfferKind.Network, StartFolder: "web", Note: "This line is not in the last commit's commands.yml.")]),
            WsDonePullRequestFull => DoneWithEverythingAndPullRequest(time),
            CommitRowLong => DoneWithLongCommitRow(time),
            ChangesScratchpad => ScratchpadChanges(time),
            ChangesNothingYet => NothingRecordedYet(time),
            ChangesNoChanges => NoChanges(time),
            ChangesNotRecorded => NotRecorded(time),
            ChangesBinary => NotRendered(time),
            ChangesCut => Cut(time),
            ChangesNotes => WithEveryNote(time),
            Changes20000Lines => LongDiff(time),
            MoreThanFits => WithMoreThanFits(time),
            ManyFiles => WithManyFiles(time),
            Fades => WithMoreThanFits(time, currentStep: ManySteps / 2),
            SkillsMoreThanFit => WithManySkillFiles(time),
            ThreadReturned => WithReturned(time),
            SecondMiss => MissedTwice(time),
            ChangesGitMissing => GitMissing(time),
            ChangesPanelFrame => PanelFrame(time),
            ChangesWindow or ChangesRequestGoes => WholeWindow(time),
            WorkflowSteps => WithWorkflowSteps(time),
            WorkflowMenu => WithWorkflowMenu(time),
            AgentMenu => WithWorkflowMenu(time, AgentMenuChoices),
            WorkflowNeverStarts => WithWorkflowMenu(time, NeverStartsChoices),
            RoundsBlockedLong => WithRoundsEnded(time, LongBlockedCard),
            WorkflowRefused => WithWorkflowRefused(time),
            WorkflowRows => WithWorkflowRows(time),
            RoundsExhausted => WithRoundsExhausted(time),
            RoundsUnchanged => WithRoundsEnded(time, UnchangedCard),
            RoundsBlocked => WithRoundsEnded(time, BlockedCard),
            GateWaiting => WithGateWaiting(time),
            CommandsCard => WithCommandsCard(time),
            WorkflowStrip => WithStrip(time),
            StagesOpen => WithStagesOpen(time),
            StagesHeadline => WithStagesOpen(time, HeadlinedStages),
            StagesGiven => WithStagesOpen(time, detail: ReviewerRoundOne with { Given = WrappedGiven }),
            StagesGivenLong => WithStagesOpen(time, detail: ReviewerRoundOne with { Given = LongGiven }),
            FileView => WithFileView(time, FileViewShown),
            FileViewFormatted => WithReport(time, FormattedFile),
            FileViewNotFormatted => WithReport(time, FormattedFile with { Text = FormattedFile.Text + new string('a', FileViewText.MostLineCharacters + 1), Blocks = [], NotFormatted = FileNotFormatted.LongLine }),
            FileViewRefused => WithFileView(time, new FileViewRefused(FileViewRefusal.OutsideThread)),
            WsAll => WithAllThreads(time),
            AllThreadsEmpty => WithNoneDone(time),
            ThreadQueued => WithQueuedThreadOpen(time),
            AllThreadsPaused => WithPausedThreads(time),
            ThreadPaused => WithPausedThreadOpen(time),
            SettingsGeneral => Connected(time, FixtureScreen.General),
            SettingsProjectCommands => WithProjectCommands(time),
            SettingsProjectParts => WithProjectParts(time),
            ProjectRemoving => WithProjectToRemove(time),
            SettingsSandbox => WithSandboxLists(time),
            AnswersList or AnswersBefore or AnswersRows or AnswersCard or AnswersSetting or AnswersWarning or AnswersNewThread => WithAnswers(parts[0], time),
            FileViewLarge => WithFileView(time, new FileViewText(FileViewLargeText, IsMarkdown: false)),
            _ => WithConnections(parts[0], time),
        };
        if (world is not null && parts.Length == 2)
        {
            if (!Enum.TryParse(parts[1], ignoreCase: true, out FixtureScreen screen))
            {
                return null;
            }

            world.Screen = screen;
        }

        return world;
    }

    /// <summary>The reply the fixtures stream: a heading, paragraphs with inline styles, a list and a code block.</summary>
    public static IReadOnlyList<ScriptedBlock> ExampleReply { get; } =
    [
        Block("## Provider interface", new TextBlock(TextBlockKind.Heading, [new TextSpan("Provider interface")], Level: 2)),
        Block(
            "Both findings stand. I'll move the model list behind `provider.models()` so core never names a vendor, then add the cancel test to the shared suite so Bedrock has to pass it when it lands.",
            new TextBlock(TextBlockKind.Paragraph,
            [
                new TextSpan("Both findings stand. I'll move the model list behind "),
                new TextSpan("provider.models()", SpanStyle.Code),
                new TextSpan(" so core never names a vendor, then add the cancel test to the shared suite so Bedrock has to pass it when it lands."),
            ])),
        Block("- Core asks the provider for its **models**.", new TextBlock(TextBlockKind.ListItem, [new TextSpan("Core asks the provider for its "), new TextSpan("models", SpanStyle.Strong), new TextSpan(".")], Marker: "•") { Within = [TextContainer.ListItem] }),
        Block("- A contract test covers *cancelling* a stream part-way.", new TextBlock(TextBlockKind.ListItem, [new TextSpan("A contract test covers "), new TextSpan("cancelling", SpanStyle.Emphasis), new TextSpan(" a stream part-way.")], Marker: "•") { Within = [TextContainer.ListItem] }),
        Block(
            "```\nconst models = await provider.models()\nconst model = models.find((m) => m.id === session.model)\n```",
            new TextBlock(TextBlockKind.Code, [new TextSpan("const models = await provider.models()\nconst model = models.find((m) => m.id === session.model)")])),
        Block("That keeps every model call behind one interface.", new TextBlock(TextBlockKind.Paragraph, [new TextSpan("That keeps every model call behind one interface.")])),
    ];

    private static ScriptedBlock Block(string source, TextBlock closed) => new(source, closed);

    // docs/design/WsNew.dc.html.
    private static FakeWorld NewThread(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        ProjectSource source = new(ProjectSaffron);
        world.Workspace.Publish(new SelectionChanged(new NewThreadSelected(source)));
        world.Workspace.SetNewThread(new NewThreadState(
            source,
            new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron),
            string.Empty,
            new ComposerState(SendBlock.None, [Chip("workflow", "Feature build"), Chip("permissions", "Ask before edits"), Chip("provider", ProviderName)]),
            OtherWorkingThreads: 1));
        return world;
    }

    // Feature 0004, section 8.3: docs/design/WsNew.dc.html with the project chips (saffron, New worktree, main).
    private static FakeWorld ProjectForm(TimeProvider? time)
    {
        FakeWorld world = NewThread(time);
        ProjectSource source = new(ProjectSaffron);
        world.Workspace.SetNewThread(world.Workspace.NewThreadOf(source) with
        {
            Location = new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron, WorkspaceKind.Worktree, DisplayPath: SaffronPath),
            Workspace = new WorkspaceOptions(
                [WorkspaceKind.Worktree, WorkspaceKind.Checkout], WorkspaceKind.Worktree,
                [new BaseBranch(MainBase, IsRemote: false), new BaseBranch(WorktreeBranch, IsRemote: false), new BaseBranch("origin/main", IsRemote: true)],
                MainBase, Unavailable: null),
        });
        return world;
    }

    // No frame (DQ-53): a folder that is not a repository; My checkout only, with the reason.
    private static FakeWorld NotARepository(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        ProjectSource source = new(ProjectNotes);
        world.Workspace.Publish(new SelectionChanged(new NewThreadSelected(source)));
        world.Workspace.SetNewThread(new NewThreadState(
            source,
            new ThreadLocation(ThreadLocationKind.Project, ProjectNotes, WorkspaceKind.Checkout, DisplayPath: "~/Documents/squirrel-notes"),
            string.Empty,
            new ComposerState(SendBlock.None, ReplyChips),
            OtherWorkingThreads: 1,
            new WorkspaceOptions([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, WorktreeUnavailable.NotARepository)));
        return world;
    }

    // docs/design/Main.dc.html lines 101 to 104: the header's path and the "<branch> · worktree" chip; the base is in the accessible name only (O-12).
    private static FakeWorld InWorktree(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(
            MainHeader(ThreadState.Working) with { Location = new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron, WorkspaceKind.Worktree, WorktreeBranch, MainBase, SaffronPath) },
            MainItems,
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        return world;
    }

    // No frame (DQ-51): a project whose folder was moved or deleted; its row says so and its new thread cannot be sent.
    private static FakeWorld MissingProject(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        ProjectSource source = new(ProjectFragile);
        world.Workspace.Publish(
            new ProjectChanged(new ProjectRow(ProjectFragile, ProjectFragile, [], ProjectAvailability.Missing, "~/Documents/fragile", CanRemove: true), 2),
            new SelectionChanged(new NewThreadSelected(source)));
        world.Workspace.SetNewThread(new NewThreadState(
            source,
            new ThreadLocation(ThreadLocationKind.Project, ProjectFragile, WorkspaceKind.Checkout, DisplayPath: "~/Documents/fragile"),
            string.Empty,
            new ComposerState(SendBlock.ProjectMissing, ReplyChips),
            OtherWorkingThreads: 1,
            new WorkspaceOptions([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, WorktreeUnavailable.ProjectMissing)));
        return world;
    }

    // No frame (DQ-50): the Main frame's worktree thread, whose delete prompt offers three answers with both warnings.
    private static FakeWorld DeletingWorktree(TimeProvider? time)
    {
        FakeWorld world = InWorktree(time);
        world.Threads.SetDeletionPrompt(MainThread, new DeletionPrompt(HasWorktree: true, WorktreeBranch, UncommittedChanges: 3, CommitsAhead: 3, RepositoryReachable: true, MainBase));
        return world;
    }

    // docs/design/Main.dc.html.
    private static FakeWorld ActiveThread(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        world.Workspace.Publish(new SelectionChanged(new ThreadSelected(MainThread)));
        return world;
    }

    /// <summary>The frames' side panel, a connected provider and the Main frame's thread.</summary>
    /// <summary>
    /// Agents.dc.html's example content (feature 0010, section 6): seven agents with their models, two skills, and
    /// <c>developer</c> open in the Markdown view, the Workspace on a new thread of the project.
    /// </summary>
    /// <summary>The text the fixture named <paramref name="name"/> types into the file it opens, or null when it types nothing.</summary>
    public static string? EditedDefinition(string? name) => name == AgentsMarkdown ? MarkdownDeveloper(EditedDescription) : null;

    private const string SavedDescription = "Implements an approved plan in small commits and hands a diff to the reviewer.";

    private const string EditedDescription = "Implements an approved plan in small steps, one commit-sized change at a time and hands a diff to the reviewer.";

    /// <summary>AgentsMarkdown.dc.html's file, nineteen lines, with <paramref name="description"/> on line 3.</summary>
    private static string MarkdownDeveloper(string description) =>
        "---\n" +
        "name: developer\n" +
        $"description: {description}\n" +
        "model: sonnet\n" +
        "tools: [Read, Edit, Write, Grep, Bash]\n" +
        "skills: [engineering-rules]\n" +
        "returns:\n" +
        "  summary: text\n" +
        "  files_changed: paths\n" +
        "  tests: one_of [passed, failed, not_run]\n" +
        "  touches_security: boolean\n" +
        "---\n" +
        "\n" +
        "You implement the plan you are given, one step at a time.\n" +
        "\n" +
        "- Read the plan and the files it names before you change anything.\n" +
        "- Keep each change small. Run the tests after each step.\n" +
        "- Don't commit or push: Saffron does that after the user approves.\n" +
        "- When you finish, say what changed and why, and fill in every field you return.\n";

    /// <summary>Skills.dc.html's example content: the Agents fixture with the skill caveman's page (feature 0011).</summary>
    private static FakeWorld SkillPage(TimeProvider? time)
    {
        FakeWorld world = AgentsAndSkills(time);
        DefinitionRef caveman = OpenSkill;
        world.Threads.DefinitionFiles[caveman] = new DefinitionDocument(
            caveman, ".saffron/skills/caveman/SKILL.md",
            "---\nname: caveman\ndescription: Ultra-compressed replies that keep technical accuracy.\n---\n\n[YOUR SKILL'S INSTRUCTIONS]\n\nEach file in the skill opens here as text and saves into that folder.\n",
            "fixture", null, "SKILL.md");
        world.Threads.SkillFolders[caveman] = new SkillFolder(
            caveman, ".saffron/skills/caveman/",
            [new SkillFileRow("SKILL.md", SkillFileKind.Text), new SkillFileRow("SOURCE.md", SkillFileKind.Text)],
            ["developer", "reviewer"],
            new SkillOrigin(SkillSourceKind.Folder, "[WHERE IT WAS IMPORTED FROM]", null, null, CanImportAgain: true),
            AsksBeforeScripts: true,
            Scripts: null,
            CanCarry: ["architect"]);
        world.Threads.SkillFiles[(caveman, "SOURCE.md")] = new DefinitionDocument(
            caveman, ".saffron/skills/caveman/SOURCE.md", "Imported from a folder.\n", "fixture", null, "SOURCE.md");
        return world;
    }

    /// <summary>The owner's long SKILL.md (2026-12-07), as developer: the live check of the editor runs on it.</summary>
    private static FakeWorld LongFile(TimeProvider? time)
    {
        FakeWorld world = AgentsAndSkills(time);
        const string sentence = "Use it whenever the notes are named, searched, written or tidied into collections and tags. ";
        System.Text.StringBuilder text = new();
        text.Append("---\nname: developer\ndescription: ");
        text.Append(string.Concat(Enumerable.Repeat(sentence, 13)).TrimEnd());
        text.Append("\nmodel: sonnet\nreturns:\n  summary: text\n  tests: one_of [passed, failed, not_run]\n---\n\n# Notes\n");
        for (int section = 1; section <= 12; section++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n## Part {section}\n\n");
            text.Append(string.Concat(Enumerable.Repeat(sentence, section % 3 + 1)).TrimEnd()).Append('\n');
            text.Append("\n- A short point.\n- Another short point, a little longer than the first one.\n");
        }

        world.Threads.DefinitionFiles[OpenDefinition] = world.Threads.DefinitionFiles[OpenDefinition] with
        {
            Text = text.ToString(),
            Problem = "developer.md, line 3: description is longer than 1,024 characters.",
            ProblemLine = 3,
        };
        return world;
    }

    private static FakeWorld AgentsAndSkills(TimeProvider? time, string? developerText = null)
    {
        FakeWorld world = Connected(time, FixtureScreen.Agents, new NewThreadSelected(new ProjectSource(ProjectSaffron)));
        static DefinitionRow Agent(string name, string model) => new(new DefinitionRef(DefinitionKind.Agent, name, AgentOrigin.Project), model, null);
        static DefinitionRow Skill(string name) => new(new DefinitionRef(DefinitionKind.Skill, name, AgentOrigin.Project), null, null);
        world.Threads.Definitions = new DefinitionCatalog(
            ProjectSaffron,
            [Agent("architect", "opus"), Agent("developer", "sonnet"), Agent("reviewer", "sonnet"), Agent("infosec", "opus"),
             Agent("design", "sonnet"), Agent("technical-writer", "sonnet"), Agent("release", "sonnet")],
            [Skill("caveman"), Skill("ci-local")]);
        DefinitionRef developer = OpenDefinition;
        world.Threads.DefinitionFiles[developer] = new DefinitionDocument(
            developer, ".saffron/agents/developer.md",
            """
            ---
            name: developer
            description: Implements an approved plan in small commits and hands a diff to the reviewer.
            model: sonnet
            tools: [Read, Edit, Write, Grep, Bash]
            skills: [ci-local, caveman]
            returns:
              summary: { type: text, shows: "The step's one-line summary" }
              files_changed: { type: paths, shows: "File list in the diff panel" }
              tests: { type: [passed, failed, not_run], shows: "Status mark on the step" }
              touches_security: { type: boolean, shows: "The \"Security check needed?\" condition" }
            ---

            [YOUR DEVELOPER AGENT'S INSTRUCTIONS]

            Written as Markdown and saved to the file above.

            """,
            "fixture",
            null);
        if (developerText is not null)
        {
            world.Threads.DefinitionFiles[developer] = world.Threads.DefinitionFiles[developer] with { Text = developerText };
        }

        // A second file, so opening another agent replaces the editor's text (the live check found a hang there).
        DefinitionRef architect = developer with { Name = "architect" };
        world.Threads.DefinitionFiles[architect] = new DefinitionDocument(
            architect, ".saffron/agents/architect.md", "---\nname: architect\ndescription: Plans.\nmodel: opus\n---\n\nPlan it.\n", "fixture", null);
        return world;
    }

    private static FakeWorld Connected(TimeProvider? time, FixtureScreen screen, WorkspaceSelection? selection = null)
    {
        FakeWorld world = new(time) { Screen = screen, Reply = ExampleReply };
        world.Use(new FakeProviderSettings(Card(ProviderConnection.Connected, SecretStoreProblem.None, isStored: true, Runtime(RuntimeState.Found))));
        world.Use(new FakeWorkspaceService(new WorkspaceSnapshot(
            [new ThreadRow(OutlineThread, "Outline for the agents talk", ThreadState.Done, ThreadStateReason.None), new ThreadRow(EmbeddingThread, "Compare embedding models", ThreadState.Done, ThreadStateReason.None)],
            [
                new ProjectRow(ProjectSaffron, ProjectSaffron,
                [
                    new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Working, ThreadStateReason.None),
                    new ThreadRow(WorkflowFileThread, "Document the workflow file", ThreadState.NeedsYou, ThreadStateReason.Approval),
                ]),
                new ProjectRow("squirrel-notes", "squirrel-notes", []),
                new ProjectRow("fragile", "fragile", []),
            ],
            selection ?? new NewThreadSelected(new ScratchpadSource()),
            NeedsYou: [WorkflowFileThread],
            new ProviderFooter(ProviderName, CredentialLabel, ProviderConnection.Connected)))
        {
            DefaultComposer = new ComposerState(SendBlock.None, ReplyChips),
        });
        world.Threads.StartedComposer = new ComposerState(SendBlock.None, ReplyChips);

        world.Threads.AddThread(MainHeader(ThreadState.Working), MainItems, new ComposerState(SendBlock.None, ReplyChips), ExampleEvents);
        AddQuietThread(world, OutlineThread, "Outline for the agents talk");
        AddQuietThread(world, EmbeddingThread, "Compare embedding models");
        AddQuietThread(world, WorkflowFileThread, "Document the workflow file");
        return world;
    }

    private static ThreadHeader MainHeader(ThreadState state) =>
        new(MainThread, "Model calls behind a Provider", new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron), state, ThreadStateReason.None, CanPause: state == ThreadState.Working);

    /// <summary>The Main frame's user message and the developer's reply.</summary>
    private static IReadOnlyList<ThreadItem> MainItems { get; } =
    [
        new UserMessageItem(1, "Put every model call behind one Provider interface, so Bedrock can be added later without touching core."),
        new AgentMessageItem(4,
        [
            new TextBlock(TextBlockKind.ListItem, [new TextSpan("src/core/session.ts", SpanStyle.Code), new TextSpan(" imports Anthropic model ids. Core should ask the provider.")], Marker: "1.") { Within = [TextContainer.ListItem] },
            new TextBlock(TextBlockKind.ListItem, [new TextSpan("No contract test covers cancelling a stream part-way.")], Marker: "2.") { Within = [TextContainer.ListItem] },
            ExampleReply[1].Closed,
        ], IsStreaming: false, WasInterrupted: false),
    ];

    private static ToolCallItem ToolCall(long seq, string tool, ToolKind kind, string target, ToolCallStatus status = ToolCallStatus.Succeeded, string? tail = null) =>
        new(seq, tool, kind, target, status, tail);

    // docs/design/Main.dc.html lines 163 to 169: the five rows, the last a command still running. A fixture
    // only: Bash is never offered in slice 2a (O-1 b); the row is here because the frame draws it.
    private static FakeWorld WithTools(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(
            MainHeader(ThreadState.Working),
            [
                .. MainItems,
                ToolCall(5, "Read", ToolKind.File, "src/core/session.ts"),
                ToolCall(6, "Edit", ToolKind.File, "src/providers/provider.ts"),
                ToolCall(7, "Edit", ToolKind.File, "src/core/session.ts"),
                ToolCall(8, "Write", ToolKind.File, "test/providers/contract.cancel.test.ts"),
                ToolCall(9, "Bash", ToolKind.Command, "npm test -- providers", ToolCallStatus.Running),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        return world;
    }

    // No frame (feature 0025, DQ-233): one command whose proxy reached registries and refused hosts, each line
    // with more names than it shows, under a failed command's tail; the agent says what happened.
    private static FakeWorld WithRegistryUse(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Restore the packages";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [
                new UserMessageItem(1, "Restore the packages and run the tests."),
                ToolCall(2, "Read", ToolKind.File, "package.json"),
                ToolCall(3, "Bash", ToolKind.Command, "npm ci"),
                new ToolCallItem(4, "Bash", ToolKind.Command, "pip install -r requirements.txt", ToolCallStatus.Failed, "exit 1", ToolCallDecision.AllowedOnce)
                {
                    Registries = new RegistryUse(["pypi.org", "files.pythonhosted.org"], 3, ["download.pytorch.org", "a-very-long-mirror-name.internal.example.org"], 7),
                },
                new AgentMessageItem(5, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("npm restored. pip could not reach two of its hosts, which are not on your registry list.")])], IsStreaming: false, WasInterrupted: false),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // No frame (feature 0034, DQ-238): a workflow's run of a detected project command that reached a registry,
    // so its source line sits above a Reached line under the row.
    private static FakeWorld WithRunRowSource(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Run the tests";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [
                new UserMessageItem(1, "Run the tests."),
                ToolCall(2, "Read", ToolKind.File, "package.json"),
                new ToolCallItem(3, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce)
                {
                    CommandOrigin = ProjectCommandOrigin.Detected,
                    Registries = new RegistryUse(["registry.npmjs.org"], 0, [], 0),
                },
                new AgentMessageItem(4, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("The tests pass.")])], IsStreaming: false, WasInterrupted: false),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // No frame (feature 0051, AC-26 to AC-28): the note under a row's own last lines, over its source line, and the same words on the question before the change.
    private static FakeWorld WithMissingVersion(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Add a search page";
        const string line = "npm run lint && npm test";
        const string said = "No version is set for command npm";
        const string note = "npm may not have started: its output says no version of it is set. This project names Node 20.1 in .nvmrc and Node 22 in ci.yml. Add a .tool-versions file that says which one to use.";
        GateCard check = new(3, "baseline-gate", [new ReturnedField("output", ReturnedValueKind.Text, [said])], [GateAnswers.Accept])
        {
            Kind = GateCardKind.CheckFailsBefore,
            CheckOrigin = ProjectCommandOrigin.Detected,
            CheckLine = line,
            CheckNote = note,
        };
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Gate, CanPause: false),
            [
                new UserMessageItem(1, "Add a page that searches the notes."),
                new ToolCallItem(2, "run", ToolKind.Command, line, ToolCallStatus.Failed, said, ToolCallDecision.AllowedOnce) { CommandOrigin = ProjectCommandOrigin.Detected, CommandName = "check", Note = note },
            ],
            new ComposerState(SendBlock.AwaitingApproval, ReplyChips),
            ExampleEvents,
            gate: check);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.NeedsYou, ThreadStateReason.Gate), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // No frame (feature 0051, AC-31): a card with six folders and their lines, one of them with a character nobody sees.
    private static FakeWorld WithCheckLines(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Add a search page";
        CheckLine Line(string folder, string kind, string line) => new(folder, kind, line, ProjectCommandOrigin.Detected);
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: false),
            [new UserMessageItem(1, "Add a page that searches the notes."), ToolCall(2, "run", ToolKind.Command, "check in 7 projects", ToolCallStatus.WaitingForYou)],
            new ComposerState(SendBlock.AwaitingApproval, ReplyChips),
            ExampleEvents,
            waiting:
            [
            new ApprovalCard(3, 2, "run", ToolKind.Command, "check in 7 projects", Reason: null, ProjectCommandAsks, ApprovalOfferKind.ForThread, OfferLabel: null, 0)
            {
                Workflow = "Build with review",
                Source = new RunCommandSource("check", AgentOrigin.Saffron) { Origin = ProjectCommandOrigin.Detected },
                Lines =
                [
                    Line("", ".NET", "dotnet build && dotnet test"),
                    Line("frontend/", "Node", "npm run lint && npm run build && npm test"),
                    Line("infra/", "Node", "npm test"),
                    Line("mcp/", "Node", "npm run typecheck && npm test"),
                    Line("services/a-folder-whose-name-is-long\\u{202E}/", "Go, Make", "go vet ./... && go test ./...") with { MayHoldCodes = true },
                    Line("tools/release/", "Python", "ruff check . && pytest"),
                ],
                LinesAllowedBefore = [Line("backend/", "Node", "npm run lint && npm test")],
            },
            ]);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.NeedsYou, ThreadStateReason.Approval), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // RunAnswers.dc.html, a sheet (DQ-552): the row of a check that covered some projects and not others.
    private static FakeWorld WithCheckCovered(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Add a search page";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [
                new UserMessageItem(1, "Add a page that searches the notes."),
                new ToolCallItem(2, "run", ToolKind.Command, "check in 3 projects", ToolCallStatus.Succeeded, "Test Files  4 passed (4)\nTests  31 passed (31)", ToolCallDecision.AllowedForThread)
                {
                    CommandOrigin = ProjectCommandOrigin.Detected,
                    CommandName = "check",
                    Covered = new CheckCovered(
                        ["Covered: backend/, frontend/, mcp/."],
                        ["Not covered: the top folder (.NET), infra/ (Make), which have no check.", "Not covered: tools/release/ (Python), left out in Settings."]),
                },
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // No frame: calls outside the thread's folder are refused and shown, and the turn carries on (AC-13).
    private static FakeWorld WithDeniedTools(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Tidy my notes";
        const string outside = "That path is outside the thread's folder, so the settings Saffron runs with refused it.";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [
                new UserMessageItem(1, "Tidy the notes in this folder, and fix the hostname in /etc while you're at it."),
                new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("I'll start with the notes here.")])], IsStreaming: false, WasInterrupted: false),
                ToolCall(3, "Read", ToolKind.File, "notes/todo.md"),
                ToolCall(4, "Edit", ToolKind.File, "notes/todo.md"),
                ToolCall(5, "Read", ToolKind.File, "/etc/hostname", ToolCallStatus.Denied, outside),
                ToolCall(6, "Edit", ToolKind.File, "../hostname", ToolCallStatus.Denied, outside),
                ToolCall(7, "Grep", ToolKind.File, "hostname", ToolCallStatus.Failed, "The search could not be run."),
                new AgentMessageItem(8, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("The notes are tidy. I can only reach files in this thread's folder, so I left the hostname alone.")])], IsStreaming: false, WasInterrupted: false),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    private sealed record WaitingCommand(string Command, ApprovalOfferKind Offer, string? Workflow = null, RunCommandSource? Source = null, string? StartFolder = null, string Note = "");

    /// <summary>Core's rule line for a workflow's run step (infosec L-3; PLACEHOLDER, DQ-187).</summary>
    private const string WorkflowCommandAsks = "A workflow's command asks every time it runs.";

    /// <summary>Core's rule line for a command of the project's (feature 0034).</summary>
    private const string ProjectCommandAsks = "The project's own command. Allowed for this thread, it runs again here while it reads the same.";

    /// <summary>Core's sentence for the one catching rule of slice 2b (feature 0003, section 4.4, DQ-36).</summary>
    private const string EveryCommandAsks = "Every command asks first in this thread.";

    /// <summary>Core's rule line when Always allow isn't offered (ThreadCards, delta 2026-12-07).</summary>
    private const string OnlyPlainCommands = "Only a plain command can be always allowed. This one has a pipe, a redirect or a substitution.";

    // docs/design/WsApproval.dc.html lines 90 to 108 (feature 0003, section 6.2): one Read row, then each waiting
    // command's row and the card for the oldest. A Scratchpad thread, so the frame's workflow strip, step header,
    // Changes panel and chips are not drawn; the title names no step (DQ-35).
    /// <param name="networked">A command that ran, allowed with the network, before the waiting ones (feature 0024): its row has the label.</param>
    private static FakeWorld Waiting(TimeProvider? time, IReadOnlyList<WaitingCommand> commands, string? networked = null)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Fake a provider that stalls";
        List<ThreadItem> items =
        [
            new UserMessageItem(1, "Add a contract test that cancels a stream part-way."),
            new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("To test cancelling part-way I need a provider that stalls on demand. The usual tool for that isn't installed.")])], IsStreaming: false, WasInterrupted: false),
            ToolCall(3, "Read", ToolKind.File, "package.json"),
        ];
        long seq = 4;
        if (networked is not null)
        {
            items.Add(new ToolCallItem(seq++, "Bash", ToolKind.Command, networked, ToolCallStatus.Succeeded, Tail: null, ToolCallDecision.AllowedOnce, Network: true));
        }

        List<ApprovalCard> cards = [];
        foreach (WaitingCommand command in commands)
        {
            long callSeq = seq++;
            items.Add(ToolCall(callSeq, "Bash", ToolKind.Command, command.Command, ToolCallStatus.WaitingForYou));
            cards.Add(new ApprovalCard(
                RequestSeq: seq++, callSeq, "Bash", ToolKind.Command, command.Command,
                command.Workflow is not null ? null : "It adds a dev dependency so the contract tests can fake a provider that stalls.",
                command.Workflow is not null ? WorkflowCommandAsks
                    : command.Offer == ApprovalOfferKind.Network ? command.Note
                    : command.Offer == ApprovalOfferKind.None ? OnlyPlainCommands : EveryCommandAsks, command.Offer, OfferLabel: null, MoreWaiting: 0,
                command.Workflow, command.Source)
            {
                ReachesAbstractSockets = command.Offer == ApprovalOfferKind.Network,
                StartFolder = command.StartFolder,
            });
        }

        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true),
            items,
            new ComposerState(SendBlock.AwaitingApproval, ReplyChips),
            ExampleEvents,
            waiting: cards);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.NeedsYou, ThreadStateReason.Approval), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // ConnectionsUse.dc.html, "When there is more to read": every part the card can have at once.
    private static FakeWorld WithNumberedLines(TimeProvider? time)
    {
        string[] lines = [.. Enumerable.Range(1, 60).Select(number => $"Line {number:00} of 60 has something to read in it")];
        FakeWorld world = WithConnectionCard(time, string.Join('\n', lines));
        world.Threads.ToolOutputs[2] = new ToolOutput(lines, Truncated: false) { Input = ["{}"] };
        return world;
    }

    private static FakeWorld WithConnectionCard(TimeProvider? time, string takes)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Note what the review found";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true),
            [
                new UserMessageItem(1, "Put what the review found in my notes."),
                ToolCall(2, "notes__append", ToolKind.Connection, "notes · append", ToolCallStatus.Interrupted, "Cut off. It may have taken effect.") with { CallEnd = ConnectionCallEnd.CutOff, Decision = ToolCallDecision.AllowedOnce },
                ToolCall(3, "notes__append", ToolKind.Connection, "notes · append", ToolCallStatus.WaitingForYou),
            ],
            new ComposerState(SendBlock.AwaitingApproval, ReplyChips),
            ExampleEvents,
            waiting:
            [
                new ApprovalCard(
                    RequestSeq: 4, CallSeq: 3, "notes__append", ToolKind.Connection,
                    """{"note":"Review of the provider","text":"Two findings: the stall test can hang, and a retry repeats the call. Both are fixed; the second has a test that fails without the fix."}""",
                    null, string.Empty,
                    ApprovalOfferKind.None, OfferLabel: null, MoreWaiting: 0)
                {
                    Connection = new ConnectionAsk("notes", "append", OffersThread: true, OffersAccept: true)
                    {
                        Agent = "developer",
                        AfterCutOff = true,
                        Change = ConnectionAskChange.Both,
                        Description = SharedDescription,
                        DescriptionMarks = [new TextMark(SharedDescription.IndexOf('['), "[3 blank lines]".Length)],
                        Takes = takes,
                    },
                },
            ]);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.NeedsYou, ThreadStateReason.Approval), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    private const string SharedDescription = "Adds text to the end of a note, and shares the note with everyone in the team.\n[3 blank lines]\nReturns the note's id.";

    // ConnectionsUse.dc.html, "Its row in the thread", "When one is left out" and "An agent asks to use a connection's tool".
    private static FakeWorld WithConnectionRows(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "Close what the review found";
        DateTimeOffset at = new(2026, 12, 24, 14, 32, 0, TimeSpan.Zero);
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true),
            [
                new UserMessageItem(1, "Close the open questions in my notes."),
                new ConnectionLeftOutItem(2, "mail was left out: it needs a value Saffron doesn't have or can't read.", at) { Connection = ConnectionRef.User("mail") },
                new ConnectionLeftOutItem(3, "2 of notes' tools aren't offered.", at) { Connection = ConnectionRef.User("notes"), IsSomeTools = true },
                ToolCall(4, "notes__search_memory", ToolKind.Connection, "notes \u00b7 search_memory") with { Decision = ToolCallDecision.AlwaysAllowed },
                ToolCall(5, "notes__send", ToolKind.Connection, "notes \u00b7 send", ToolCallStatus.Failed, "The server says: no such recipient"),
                ToolCall(6, "notes__append", ToolKind.Connection, "notes \u00b7 append", ToolCallStatus.Interrupted, "Cut off. It may have taken effect.") with { CallEnd = ConnectionCallEnd.CutOff },
                ToolCall(7, "notes__get_note", ToolKind.Connection, "notes \u00b7 get_note", ToolCallStatus.Interrupted, "The server answered, but the agent didn't get it.") with { CallEnd = ConnectionCallEnd.NotDelivered },
                ToolCall(8, "notes__edit_note", ToolKind.Connection, "notes \u00b7 edit_note", ToolCallStatus.WaitingForYou),
            ],
            new ComposerState(SendBlock.AwaitingApproval, ReplyChips),
            ExampleEvents,
            waiting:
            [
                new ApprovalCard(
                    RequestSeq: 9, CallSeq: 8, "notes__edit_note", ToolKind.Connection, """{"id":"e7f0a65a","oldText":"Nothing open.","newText":"- DQ-412: the empty state"}""", null, string.Empty,
                    ApprovalOfferKind.None, OfferLabel: null, MoreWaiting: 0)
                {
                    Connection = new ConnectionAsk("notes", "edit_note", OffersThread: true, OffersAccept: false) { Agent = "developer" },
                },
            ]);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.NeedsYou, ThreadStateReason.Approval), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    // docs/design/WsFailed.dc.html lines 88 to 100: the two rows and the card, after the error's own row. The
    // frame's workflow strip, step header, terminal, Changes panel and Switch provider are not built.
    private static FakeWorld FailedPartWay(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(
            MainHeader(ThreadState.Failed),
            [
                .. MainItems,
                ToolCall(5, "Edit", ToolKind.File, "src/core/session.ts"),
                ToolCall(6, "Bash", ToolKind.Command, "npm test -- providers", ToolCallStatus.Failed, "exit 1"),
                new RunErrorItem(7, RunErrorKind.TimedOut, Retryable: true, RetryAfter: null),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents,
            new FailureCard(RunErrorKind.TimedOut, CanRetry: true, RetryAfter: null, ToolCallsFinished: 2));
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Failed, ThreadStateReason.None), ProjectSaffron, 0));
        return world;
    }

    /// <summary>
    /// The pinned program is not trusted (feature 0002, section 2.6): the composer is blocked and the Providers
    /// card says why. Check again, or for an untested version Use this version anyway, makes it ready.
    /// </summary>
    private static FakeWorld UntrustedRuntime(TimeProvider? time, RuntimeTrust trust)
    {
        FakeWorld world = NotConnected(time, ProviderConnection.RuntimeNotTrusted, SecretStoreProblem.None, SendBlock.RuntimeNotTrusted, isStored: true);
        world.Screen = FixtureScreen.Providers;
        bool untested = trust == RuntimeTrust.Untested;
        RuntimeCard runtime = new(
            RuntimeName, RuntimeState.Found, NewerRuntimeVersion, IsTestedVersion: !untested,
            RuntimeFoundPath, RuntimeVersionsFolder + NewerRuntimeVersion, trust,
            ProblemCode: untested ? "runtime_untested" : "runtime_changed", CanAllowUntested: untested,
            TestedVersion: RuntimeVersion, ProjectFiles: ProjectFiles);
        world.Providers.Publish(Card(ProviderConnection.RuntimeNotTrusted, SecretStoreProblem.None, isStored: true, runtime));

        void Trust(ProviderId provider)
        {
            world.Providers.Change(provider, card => card with
            {
                Connection = ProviderConnection.Connected,
                Runtime = card.Runtime! with { Trust = RuntimeTrust.Trusted, ProblemCode = null, CanAllowUntested = false },
            });
            Connect(world);
        }

        // Check again finds the same untested version again; for a changed one it re-pins and passes.
        world.Providers.OnResolve = untested ? null : Trust;
        world.Providers.OnAllowUntested = untested ? Trust : null;
        return world;
    }

    private static FakeWorld NotConnected(TimeProvider? time, ProviderConnection connection, SecretStoreProblem problem, SendBlock block, bool isStored)
    {
        // A reply long enough to pause by hand, or by a script, before it ends.
        FakeWorld world = new(time) { Reply = [.. Enumerable.Repeat(ExampleReply, ScriptedReplyRepeats).SelectMany(blocks => blocks)] };
        world.Use(new FakeProviderSettings(Card(connection, problem, isStored, Runtime(RuntimeState.Found))));
        world.Use(new FakeWorkspaceService(new WorkspaceSnapshot([], [], new NewThreadSelected(new ScratchpadSource()), [], new ProviderFooter(ProviderName, CredentialLabel, connection)))
        {
            DefaultComposer = new ComposerState(block, ReplyChips),
        });
        world.Threads.StartBlock = block;
        world.Threads.StartedComposer = new ComposerState(SendBlock.None, ReplyChips);

        // Saving a token connects the provider, as the engine would: the composer unblocks and the footer follows.
        world.Providers.SaveResult = call =>
        {
            if (call.Value.IsEmpty)
            {
                return new CredentialSaveResult(CredentialSaveOutcome.Empty);
            }

            if (problem != SecretStoreProblem.None)
            {
                return new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, problem);
            }

            Connect(world);
            return new CredentialSaveResult(CredentialSaveOutcome.Saved);
        };
        return world;
    }

    private static FakeWorld Locked(TimeProvider? time)
    {
        FakeWorld world = NotConnected(time, ProviderConnection.SecretStoreLocked, SecretStoreProblem.Locked, SendBlock.SecretStoreLocked, isStored: true);
        world.Providers.OnRefresh = call =>
        {
            // "Unlock" is a refresh that may prompt; the fixture's keychain then opens.
            if (call.MayPrompt)
            {
                world.Providers.Change(call.Provider, card => card with { Connection = ProviderConnection.Connected, StoreProblem = SecretStoreProblem.None });
                Connect(world);
            }
        };
        return world;
    }

    private static FakeWorld MissingRuntime(TimeProvider? time)
    {
        FakeWorld world = NotConnected(time, ProviderConnection.RuntimeMissing, SecretStoreProblem.None, SendBlock.RuntimeMissing, isStored: true);
        world.Providers.Publish(Card(ProviderConnection.RuntimeMissing, SecretStoreProblem.None, isStored: true, Runtime(RuntimeState.Missing)));
        return world;
    }

    private static void Connect(FakeWorld world)
    {
        world.Threads.StartBlock = SendBlock.None;
        world.Workspace.DefaultComposer = new ComposerState(SendBlock.None, ReplyChips);
        world.Workspace.SetNewThread(world.Workspace.NewThreadOf(new ScratchpadSource()) with { Composer = new ComposerState(SendBlock.None, ReplyChips) });
        world.Workspace.Publish(new ProviderFooterChanged(new ProviderFooter(ProviderName, CredentialLabel, ProviderConnection.Connected)));
    }

    /// <summary>One Scratchpad thread whose turn broke with <paramref name="error"/>.</summary>
    private static FakeWorld Failed(TimeProvider? time, ProviderConnection connection, SendBlock block, RunErrorItem error)
    {
        FakeWorld world = NotConnected(time, connection, SecretStoreProblem.None, block, isStored: true);
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, "Compare embedding models", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Failed, ThreadStateReason.None, CanPause: false),
            [new UserMessageItem(1, "Compare embedding models for the notes search."), error],
            new ComposerState(block, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, "Compare embedding models", ThreadState.Failed, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    private static FakeWorld Stream(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        AddWorkingScratchpadThread(world, [new UserMessageItem(1, "Put every model call behind one Provider interface.")]);
        return world;
    }

    /// <summary>5,000 items, the newest still streaming: the performance fixture (AC-25).</summary>
    private static FakeWorld Long(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        Random random = new(LongThreadSeed);
        List<ThreadItem> items = [];
        for (int seq = 1; seq <= LongThreadItems; seq++)
        {
            string text = Filler(random, seq);
            items.Add(seq % 2 == 1
                ? new UserMessageItem(seq, text)
                : new AgentMessageItem(seq, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)])], IsStreaming: false, WasInterrupted: false));
        }

        AddWorkingScratchpadThread(world, items);
        world.Reply = [.. Enumerable.Range(0, LongReplyParagraphs).Select(index =>
        {
            string text = Filler(random, index);
            return Block(text, new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)]));
        })];
        return world;
    }

    private static void AddWorkingScratchpadThread(FakeWorld world, IEnumerable<ThreadItem> items)
    {
        const string title = "Streaming reply";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
            items,
            new ComposerState(SendBlock.ThreadBusy, ReplyChips));
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Working, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        world.StreamsOnStart = ScriptedThread;
    }

    private static void AddQuietThread(FakeWorld world, ThreadId id, string title) => world.Threads.AddThread(
        new ThreadHeader(id, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
        [new UserMessageItem(1, title), new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Done.")])], IsStreaming: false, WasInterrupted: false)],
        new ComposerState(SendBlock.None, ReplyChips),
        ExampleEvents);

    private static string Filler(Random random, int index)
    {
        const string sentence = "The provider interface keeps every model call in one place so another adapter is a new file. ";
        int length = random.Next(4) == 0 ? random.Next(300, 900) : random.Next(20, 260);
        string text = string.Create(CultureInfo.InvariantCulture, $"#{index} ") + string.Concat(Enumerable.Repeat(sentence, (length / sentence.Length) + 1));
        return text[..length].TrimEnd();
    }

    private static ComposerChip Chip(string id, string label, bool isLiteral = false) => new(id, label, isLiteral, HasMenu: true);

    private static IReadOnlyList<ComposerChip> ReplyChips { get; } = [Chip("agent", "developer"), Chip("model", "sonnet", isLiteral: true), Chip("permissions", "Ask before edits")];

    private static RuntimeCard Runtime(RuntimeState state) => state == RuntimeState.Found
        ? new(RuntimeName, state, RuntimeVersion, IsTestedVersion: true, RuntimeFoundPath, RuntimeVersionsFolder + RuntimeVersion, RuntimeTrust.Trusted,
            TestedVersion: RuntimeVersion, ProjectFiles: ProjectFiles)
        : new(RuntimeName, state, null, IsTestedVersion: true, TestedVersion: RuntimeVersion, ProjectFiles: ProjectFiles);

    private static ProviderCard Card(ProviderConnection connection, SecretStoreProblem problem, bool isStored, RuntimeCard runtime) => new(
        Provider, ProviderName, IsDefault: true, connection, problem,
        new CredentialCard("claude-token", CredentialLabel, "Paste the token from claude setup-token", isStored, SetupCommand),
        runtime,
        [new ModelChip("opus", false), new ModelChip("sonnet", true), new ModelChip("haiku", false)],
        ModelFamily: "Claude", AccountName: AccountName);

    // The seven events a finished turn leaves, in the order AC-3 gives. Sizes and names only, never text.
    private static IReadOnlyList<EventLogRow> ExampleEvents { get; } =
    [
        Event(1, "message", null, ("role", "user"), ("chars", "104")),
        Event(2, "state_changed", null, ("from", "draft"), ("to", "working")),
        Event(3, "step_started", "s1", ("step", "1")),
        Event(4, "message", "s1", ("role", "agent"), ("chars", "187")),
        Event(5, "usage", "s1", ("input", "1204"), ("output", "58"), ("cache_read", "0"), ("cache_write", "0")),
        Event(6, "step_finished", "s1", ("step", "1")),
        Event(7, "state_changed", null, ("from", "working"), ("to", "done")),
    ];

    private static EventLogRow Event(long seq, string kind, string? step, params (string Name, string Value)[] fields) => new(
        seq,
        new DateTimeOffset(2026, 11, 30, 9, 14, 0, TimeSpan.Zero).AddSeconds(seq),
        kind,
        step,
        [.. fields.Select(field => new EventLogField(field.Name, field.Value))]);
}
