using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Feature 0044: WsTerminal's thread with the commands its agent ran, for the drawer. The frame's shell, workflow strip and step header aren't in
/// these; the head opens the drawer, selects the frame's three lines and attaches them, as a user would.
/// </summary>
public static partial class Fixtures
{
    /// <summary>One command that failed, shown, and one that still runs.</summary>
    public const string Terminal = "terminal";

    /// <summary>A thread that ran no command.</summary>
    public const string TerminalEmpty = "terminal-empty";

    /// <summary>The drawer maximised while the thread waits for the user (DQ-393).</summary>
    public const string TerminalWaiting = "terminal-waiting";

    /// <summary>The same in a long thread, whose card is far under the view until it is asked for.</summary>
    public const string TerminalWaitingLong = "terminal-waiting-long";

    /// <summary>As <see cref="TerminalWaitingLong"/>, with a command of so many lines that the card is 435 px high in the smallest window: higher than the thread can be there.</summary>
    public const string TerminalWaitingTall = "terminal-waiting-tall";

    /// <summary>As <see cref="TerminalWaitingLong"/>, with a command higher than the thread can be in any window: nothing allows it before all of it was in view (infosec M-4).</summary>
    public const string TerminalWaitingUnseen = "terminal-waiting-unseen";

    /// <summary>How many rows <see cref="TerminalWaitingLong"/> has more, of different heights.</summary>
    public const int TerminalLongRows = 300;

    private static readonly string TerminalTallCommand = Steps(14);
    private static readonly string TerminalUnseenCommand = Steps(90);

    /// <summary>A command that begins, prints and ends when the drive asks (<see cref="TerminalStartWord"/>, <see cref="TerminalEndWord"/>).</summary>
    public const string TerminalLive = "terminal-live";

    /// <summary>Typed in the message, starts <see cref="TerminalLive"/>'s command.</summary>
    public const string TerminalStartWord = "go";

    /// <summary>Typed in the message, ends it.</summary>
    public const string TerminalEndWord = "end";

    /// <summary>The failed command's lines the frame has selected.</summary>
    public const int TerminalFirstSelected = 2;

    public const int TerminalLastSelected = 4;

    public const int TerminalLiveLines = 120;

    private const long TerminalDevSeq = 6;
    private const long TerminalTestSeq = 7;
    private const long TerminalLiveSeq = 5;
    private const string TerminalDevCommand = "npm run dev";
    private const string TerminalTestCommand = "npm test -- providers";
    private const string TerminalAgent = "developer";

    private static readonly IReadOnlyList<StyledLine> TerminalTestLines =
    [
        Coloured("PASS", OutputColor.Green, "  test/providers/contract.models.test.ts"),
        Coloured("PASS", OutputColor.Green, "  test/providers/contract.stream.test.ts"),
        Coloured("FAIL", OutputColor.Red, "  test/providers/contract.cancel.test.ts"),
        new("      cancelling a stream stops further events", []),
        new("      expected no events after cancel, received 2", []),
    ];

    /// <summary>The live command as it begins: its row, with no output yet.</summary>
    public static IReadOnlyList<ThreadDelta> TerminalCommandStarts =>
        [new ItemsAppended([Command(TerminalLiveSeq, TerminalTestCommand, ToolCallStatus.Running, CommandState.Running)])];

    /// <summary>Its output after <paramref name="lines"/> lines: the whole window, as the engine sends it.</summary>
    public static ThreadDelta TerminalOutput(int lines)
    {
        // Every tenth goes on past the view, its end behind blanks.
        StyledLine[] shown = [.. Enumerable.Range(1, lines).Select(number => Coloured(
            "PASS", OutputColor.Green, FormattableString.Invariant($"  test/case-{number:000}.test.ts") + (number % 10 == 0 ? new string(' ', 200) + "the end" : string.Empty)))];
        return new ToolOutputChanged(TerminalLiveSeq, string.Join('\n', shown.Select(line => line.Text)), shown[^1].Text) { Lines = shown };
    }

    /// <summary>It ends with exit code 1; what was printed is kept first, for the read that follows.</summary>
    public static IReadOnlyList<ThreadDelta> TerminalCommandEnds(FakeWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        ToolOutputChanged last = (ToolOutputChanged)TerminalOutput(TerminalLiveLines);
        world.Threads.ToolOutputs[TerminalLiveSeq] = Kept(last.Lines);
        return [new ItemReplaced(Command(TerminalLiveSeq, TerminalTestCommand, ToolCallStatus.Failed, CommandState.Exited, exit: 1))];
    }

    private static ToolOutput Kept(IReadOnlyList<StyledLine> lines) => new([.. lines.Select(line => line.Text)], Truncated: false) { Styled = lines };

    private static StyledLine Coloured(string word, OutputColor colour, string rest) => new(word + rest, [new StyledRun(0, word.Length, colour, Bold: false)]);

    private static ToolCallItem Command(long seq, string command, ToolCallStatus status, CommandState state, int? exit = null) =>
        new(seq, "run", ToolKind.Command, command, status, exit is { } code ? FormattableString.Invariant($"exit {code}") : null)
        {
            Run = new CommandRun(command, state, exit, CommandActor.Agent, TerminalAgent) { IsWhole = true },
        };

    private static FakeWorld WithTerminal(TimeProvider? time, bool canRunAgain = false)
    {
        FakeWorld world = TerminalThread(
            time,
            ThreadState.Done,
            [
                ToolCall(5, "Edit", ToolKind.File, "src/core/session.ts"),
                Command(TerminalDevSeq, TerminalDevCommand, ToolCallStatus.Running, CommandState.Running),
                Command(TerminalTestSeq, TerminalTestCommand, ToolCallStatus.Failed, CommandState.Exited, exit: 1) with { CanRunAgain = canRunAgain },
            ],
            SendBlock.None);
        world.Threads.ToolOutputs[TerminalTestSeq] = Kept(TerminalTestLines);
        return world;
    }

    /// <summary>A command that asks while the user types in a shell.</summary>
    public static ApprovalCard ShellsCard { get; } = new(
        RequestSeq: 12, CallSeq: 11, "run", ToolKind.Command, "npm install", "It adds a dependency.", EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0);

    /// <summary>The same, stopped at its rounds card (AC-17).</summary>
    private static FakeWorld WithShellLive(TimeProvider? time)
    {
        FakeWorld world = TerminalThread(
            time,
            ThreadState.NeedsYou,
            [Command(TerminalTestSeq, TerminalTestCommand, ToolCallStatus.Failed, CommandState.Exited, exit: 1) with { CanRunAgain = true }],
            SendBlock.None);
        world.Threads.ToolOutputs[TerminalTestSeq] = Kept(TerminalTestLines);
        world.Threads.Publish(MainThread, new RoundsCardChanged(new RoundsCard(9, 3, "reviewer")));
        return world;
    }

    private static string Steps(int count) => string.Join('\n', Enumerable.Range(1, count).Select(line => FormattableString.Invariant($"echo step {line}")));

    private static FakeWorld WithTerminalWaiting(TimeProvider? time, int more = 0, string command = "npm install --save-dev msw")
    {
        FakeWorld world = TerminalThread(
            time,
            ThreadState.NeedsYou,
            [
                Command(TerminalTestSeq, TerminalTestCommand, ToolCallStatus.Failed, CommandState.Exited, exit: 1),
                ToolCall(8, "run", ToolKind.Command, "npm install --save-dev msw", ToolCallStatus.WaitingForYou),
                .. Enumerable.Range(0, more).Select(row => new UserMessageItem(100 + row, string.Join('\n', Enumerable.Repeat(FormattableString.Invariant($"Note {row}"), 1 + (row % 7))))),
            ],
            SendBlock.AwaitingApproval,
            new ApprovalCard(
                RequestSeq: 9, CallSeq: 8, "run", ToolKind.Command, command,
                "It adds a dev dependency so the contract tests can fake a provider that stalls.", EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0));
        world.Threads.ToolOutputs[TerminalTestSeq] = Kept(TerminalTestLines);
        return world;
    }

    private static FakeWorld TerminalThread(TimeProvider? time, ThreadState state, IReadOnlyList<ThreadItem> items, SendBlock block, ApprovalCard? card = null)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(
            MainHeader(state) with
            {
                Location = new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron, WorkspaceKind.Worktree, WorktreeBranch, MainBase, SaffronPath),
                Reason = card is null ? ThreadStateReason.None : ThreadStateReason.Approval,
                CanPause = state != ThreadState.Done,
            },
            [.. MainItems, .. items],
            new ComposerState(block, ReplyChips),
            ExampleEvents);
        if (card is not null)
        {
            world.Threads.Publish(MainThread, new ApprovalChanged(card));
        }

        return world;
    }
}
