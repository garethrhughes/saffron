using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Every row that says something and is neither a message nor a call, in each shape it is drawn in (feature 0048, part 3).</summary>
internal static class SaidRows
{
    public const string Long = "a_very_long_name/of_a_folder/";

    private static readonly DateTimeOffset At = new(2026, 12, 28, 14, 41, 0, TimeSpan.Zero);

    public static ReturnedField[] Fields { get; } =
    [
        new("summary", ReturnedValueKind.Text, ["Done."]),
        new("a_name_that_is_longer_than_its_column", ReturnedValueKind.Value, ["42"], Note: "Set by the reviewer."),
        new("tail", ReturnedValueKind.List, ["one", "", "three"], Note: "And 5 earlier lines."),
        new("status", ReturnedValueKind.Status, ["changes_requested"], ReturnedMeaning.Danger),
        new("paths", ReturnedValueKind.Paths, ["src/a.cs", string.Concat(Enumerable.Repeat(Long, 8)) + "end.cs", "And 10 more."], PathLines: 2),
        new("findings", ReturnedValueKind.Objects, ["x"], Objects: [[new("severity", "high", false), new("file", "src/a.ts", true)], [new("", "alone", false)]]),
        new("none", ReturnedValueKind.List, []),
        new("missing", ReturnedValueKind.Text, [], IsReturned: false),
    ];

    public static Dictionary<string, Func<TranscriptRow>> Makers { get; } = new()
    {
        ["command"] = () => Approval(Command(50)),
        ["command of a workflow"] = () => Approval(Command(50) with
        {
            Workflow = "Build with review",
            Source = new RunCommandSource("test", AgentOrigin.Project),
            StartFolder = "src/app",
            Reason = "  Because it\nneeds it. ",
            Allowance = ThreadAllowance.BuildsAndTests,
            MoreWaiting = 2,
        }),
        ["command that was left to the user"] = () => Approval(Command(50) with { Checker = new CheckerCardNote(CheckerCardReason.LeftToYou, "It deletes a folder \\u{202E} nobody named.", []) }),
        ["command after several were refused"] = () => Approval(Command(50) with
        {
            Checker = new CheckerCardNote(CheckerCardReason.RefusedOften, null, [.. Enumerable.Range(1, 5).Select(number => new CheckerRefusal($"rm -rf {Long}{number} \\u{{202E}}", "It removes files git ignores. " + number))]),
        }),
        ["network that can't be limited"] = () => Approval(Command(50) with { Offer = ApprovalOfferKind.Network, Reason = "I need the list.", Checker = new CheckerCardNote(CheckerCardReason.NoProxy, null, []) }),
        ["network"] = () => Approval(Command(50) with { Offer = ApprovalOfferKind.Network, Reason = "I need the list." }),
        ["network with nothing to say"] = () => Approval(Command(50) with { Offer = ApprovalOfferKind.Network }),
        ["network of a workflow that reaches sockets"] = () => Approval(Command(50) with
        {
            Offer = ApprovalOfferKind.Network,
            ReachesAbstractSockets = true,
            Reason = "I need\nthe list.",
            Source = new RunCommandSource("test", AgentOrigin.Project),
            StartFolder = "src/app",
        }),
        ["connection"] = () => Approval(Connection(50)),
        ["connection with much to read"] = () => Approval(MuchToRead(50)),
        ["connection that describes nothing"] = () => Approval(MuchToRead(50) with { Connection = MuchToRead(50).Connection! with { Description = "", DescriptionMarks = [], Takes = null } }),
        ["gate"] = () => Question(Gate(50)),
        ["gate that opens files"] = () => Question(Gate(50), opens: true),
        ["gate of commands"] = () => Question(Commands(50)),
        ["gate of a check"] = () => Question(Gate(50) with { Kind = GateCardKind.CheckFailsBefore, CheckOrigin = ProjectCommandOrigin.Detected }),
        ["gate of a check with its line"] = () => Question(Check(50)),
        ["gate of a check that said nothing"] = () => Question(Check(50) with { Shown = [] }),
        ["rounds"] = () => Question(new RoundsCard(50, 3, "reviewer")),
        ["blocked"] = () => Blocked(),
        ["failure"] = () => new FailureCardRow(new FailureCard(RunErrorKind.OutputInvalid, CanRetry: true, null, 3), "The reply didn't match.\nThree calls finished.", () => Task.CompletedTask, () => Task.CompletedTask, new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })),
        ["error"] = () => new RunErrorRow(1, RunErrorKind.OutputInvalid, null, "Something went wrong.", new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })),
        ["interrupted"] = () => new InterruptedRow(1),
        ["retried"] = () => new RetriedRow(1, string.Empty, "14:32"),
        ["retried with a note"] = () => new RetriedRow(1, "Try the\nother one", "14:32"),
        ["asked again"] = () => new AskedAgainRow(1, "14:41"),
        ["left out"] = () => new ConnectionLeftOutRow(1, "The notes connection couldn't start: " + Long + Long + Long, "14:41", open: () => { }),
        ["not recorded"] = () => new ChangesNotRecordedRow(1, "14:41", new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })),
        ["commit"] = () => new CommitRow(new CommitItem(1, "a1b2c3d", "Fix it", "main", WithoutReview: false, ChangedByHooks: false, At), "14:41"),
        ["long commit"] = () => new CommitRow(
            new CommitItem(1, "a1b2c3d", string.Concat(Enumerable.Repeat("WWW mmm ", 20)), "saffron/" + Long + Long, WithoutReview: true, ChangedByHooks: true, At) { WithoutHooks = true, Steps = [.. Enumerable.Range(1, 12).Select(step => new StepRan("a step with a name " + step, StepRanStatus.Ran))] }, "14:41"),
        ["push"] = () => new PushRow(new PushItem(1, "origin", "main", "main", "a1b2c3d", HooksRan: false, SetUpstream: false, At), "14:41"),
        ["long push"] = () => new PushRow(new PushItem(1, "origin", "main", "saffron/" + Long + Long + Long + Long + Long, "a1b2c3d", HooksRan: false, SetUpstream: false, At) { WithoutHooks = true }, "14:41"),
        ["pull request"] = () => new PullRequestRow(new PullRequestItem(1, 12, "github.com", Draft: true, AlreadyOpen: false, At), "14:41"),
        ["open pull request"] = () => new PullRequestRow(new PullRequestItem(1, 12, "github.com", Draft: true, AlreadyOpen: true, At), "14:41"),
        ["merge"] = () => new MergeOutcomeRow(new MergeOutcomeItem(1, MergeWatchStatus.Removed, BranchDeleted: true, At), "14:41"),
        ["step"] = () => new StepHeaderRow(new StepHeaderItem(1, 2, "build", "developer", "opus", StepOutcome.Done, Round: 2) { LoopEnd = LoopEndReason.Unchanged }),
        ["long step"] = () => new StepHeaderRow(new StepHeaderItem(1, 12, "build", "agent-" + string.Concat(Enumerable.Repeat("wmw", 20)), "claude-" + Long, StepOutcome.HandedOff, Round: 3) { LoopEnd = LoopEndReason.Rounds }),
        ["long running step"] = () => new StepHeaderRow(new StepHeaderItem(1, 1, "build", "agent-" + string.Concat(Enumerable.Repeat("wmw", 20)), string.Empty)) { IsRunning = true },
        ["failed step"] = () => new StepHeaderRow(new StepHeaderItem(1, 2, "build", "developer", string.Empty, StepOutcome.Failed)),
        ["running step"] = () => new StepHeaderRow(new StepHeaderItem(1, 1, "build", "developer", "opus")) { IsRunning = true },
        ["search"] = () => new StepHeaderRow(Search(null)) { IsRunning = true },
        ["search that found some"] = () => new StepHeaderRow(Search(2)),
        ["search that found none"] = () => new StepHeaderRow(Search(0)),
        ["search that found no check"] = () => new StepHeaderRow(Search(1) with { Outcome = StepOutcome.Failed }),
        ["returned"] = () => new ReturnedRow(new ReturnedItem(1, Fields, "{\n  \"a\": 1\n}")),
        ["returned that opens files"] = () => new ReturnedRow(new ReturnedItem(1, Fields, "{}"), openPath: (_, _) => { }),
        ["returned as JSON"] = () =>
        {
            ReturnedRow row = new(new ReturnedItem(1, Fields, "{\n  \"a\": \"" + Long + Long + Long + Long + Long + Long + "\"\n}"));
            row.ToggleJsonCommand.Execute(null);
            return row;
        },
    };

    public static ApprovalCard Command(long seq, string command = "npm install") =>
        new(seq, CallSeq: seq - 1, "Bash", ToolKind.Command, command, null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    public static ApprovalCard Connection(long seq, string input = "{\"q\": 1}") => new(seq, seq - 1, "mcp__notes__find", ToolKind.Connection, input, null, "Asks.", ApprovalOfferKind.None, null, 0)
    {
        Connection = new ConnectionAsk("notes", "find", OffersThread: true, OffersAccept: false) { Agent = "developer", Project = new string('p', 80), Origin = ConnectionAskOrigin.None },
    };

    public static ApprovalCard MuchToRead(long seq) => Connection(seq, string.Join('\n', Enumerable.Range(1, 60).Select(line => "input " + line))) with
    {
        Connection = new ConnectionAsk("notes", "find", OffersThread: true, OffersAccept: true)
        {
            AfterCutOff = true,
            Change = ConnectionAskChange.Description,
            Description = "Finds [3 blank lines] notes.",
            DescriptionMarks = [new TextMark(6, 15)],
            DescriptionIsCut = true,
            Takes = "{\n  \"q\": \"string\"\n}",
        },
    };

    public static GateCard Gate(long seq) => new(seq, "brief_ok", Fields, [GateAnswers.Accept, GateAnswers.Revise], Agent: "architect", Round: 1, MaxRounds: 3);

    public static GateCard Commands(long seq) => new(seq, "commands", [], [GateAnswers.Accept])
    {
        Kind = GateCardKind.ProjectCommands,
        Commands = [new CommandToAccept("build", "dotnet build", ProjectCommandOrigin.Repository), new CommandToAccept("test", "npm test\n--all", ProjectCommandOrigin.Agent) { ShadowedBy = ProjectCommandOrigin.Repository }],
    };

    public static GateCard Check(long seq) => new(seq, "test", [new ReturnedField("tail", ReturnedValueKind.List, ["one failed", "", "2 passed"], Note: "And 5 earlier lines.")], [GateAnswers.Accept])
    {
        Kind = GateCardKind.CheckFailsBefore,
        CheckOrigin = ProjectCommandOrigin.Detected,
        CheckLine = "npm test \\u{202E}",
    };

    private static StepHeaderItem Search(int? found) => new(1, 0, "commands", "command-finder", "haiku", found is null ? StepOutcome.None : StepOutcome.Done) { Search = new CommandSearch(found) };

    public static ApprovalCardRow Approval(ApprovalCard card) => new(card, (_, _) => Task.CompletedTask, new TestKeyboard());

    public static GateCardRow Question(GateCard card, bool opens = false) => new(card, (_, _) => Task.CompletedTask, new TestKeyboard(), opens ? (_, _) => { } : null);

    public static RoundsCardRow Question(RoundsCard card) => new(card, (_, _) => Task.CompletedTask, new TestKeyboard(), takeOver: () => { });

    private static RoundsCardRow Blocked()
    {
        RoundsCardRow row = Question(new RoundsCard(50, 2, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("I can't [3 blank lines] go on.", [new TextMark(8, 15)]) });
        row.TakenOver = "You have the terminal.";
        row.GiveBack("The answer couldn't be saved.");
        return row;
    }
}
