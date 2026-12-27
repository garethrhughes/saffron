using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// One selection across a thread (docs/design/DELTA-2026-12-27-text-selection.md): a thread of numbered rows, so that <c>scripts/fidelity/drive_text_selection.py</c>
/// can say of what is copied that nothing is missing and nothing is twice, then one of each kind of row. The script knows the texts by heart.
/// </summary>
public static partial class Fixtures
{
    public const string TextSelection = "text-selection";

    /// <summary>The same with 5,000 items (AC-9).</summary>
    public const string TextSelectionLong = "text-selection-long";

    private const string TextSelectionTitle = "Select what is said";
    private const int TextSelectionGroup = 4;
    private const int TextSelectionItems = 320;
    private const int TextSelectionLongItems = 4_992;
    private const int TextSelectionOutputLines = 60;

    /// <summary>What the thread's kinds of rows are after its numbered ones: their first number is one more than the numbered rows have.</summary>
    private static ThreadItem[] TextSelectionKinds(long after) =>
    [
        new UserMessageItem(after + 1, "Two lines\nof a message."),
        new AgentMessageItem(after + 2,
        [
            Heading(2, "Kinds of text"),
            Text([], T("Before "), Link("the provider guide", "https://docs.example.com/guide", "docs.example.com"), T(" and "), Code("npm test"), T(" after.")),
            Text([], T("An emoji 👩‍👩‍👧 joined, e\u0301 combined, שלום עולם to the left, 日本語 wide.")),
            Item(InItem, "•", T("a first item")),
            Item([.. InItem, .. InItem], "•", T("an inner one")),
            Item(InItem, "2.", T("a numbered one")),
            CodeBlock([], "ts", "const one = 1;\nconst two = 2;"),
            Table([ColumnAlignment.Left, ColumnAlignment.Right], ["Suite", "Tests"], [[Code("core"), T("214")], [T("ui"), T("91")]]),
        ], IsStreaming: false, WasInterrupted: false),
        ToolCall(after + 3, "Bash", ToolKind.Command, "seq 60 | sed s/^/line-/", tail: "line-60") with { Run = TextSelectionRun("seq 60 | sed s/^/line-/", CommandState.Exited) },
        ToolCall(after + 4, "Read", ToolKind.File, "src/core/session.ts"),
        ToolCall(after + 5, "Bash", ToolKind.Command, "printf canary", tail: "canary-7f3a") with { Run = TextSelectionRun("printf canary\nprintf '\\u{202E}'", CommandState.Exited) with { HoldsCodes = true } },
        new AgentMessageItem(after + 6, [Text([], T("The last words of it."))], IsStreaming: false, WasInterrupted: false),
    ];

    private static CommandRun TextSelectionRun(string command, CommandState state) =>
        new(command, state, state == CommandState.Exited ? 0 : null, CommandActor.Assistant, ActorName: null) { IsWhole = true };

    /// <summary>More of the thread while it is looked at: a reply that goes on, one piece for each <paramref name="step"/> from 0.</summary>
    public static IReadOnlyList<ThreadDelta> TextSelectionGrows(int step)
    {
        const long seq = TextSelectionItems + 100;
        TailTextAppended more = new(seq, 0, string.Create(CultureInfo.InvariantCulture, $"piece-{step:000} "));
        return step == 0
            ? [new ItemsAppended([new AgentMessageItem(seq, [], IsStreaming: true, WasInterrupted: false)]), new BlockOpened(seq, 0, TextBlockKind.Paragraph), more]
            : [more];
    }

    /// <summary>A command waits for the user at the thread's end.</summary>
    public static IReadOnlyList<ThreadDelta> TextSelectionWaits =>
    [
        new ItemsAppended([ToolCall(TextSelectionItems + 200, "Bash", ToolKind.Command, CardAfterScrollCommand, ToolCallStatus.WaitingForYou) with { Run = TextSelectionRun(CardAfterScrollCommand, CommandState.NotStarted) }]),
        new ApprovalChanged(new ApprovalCard(
            RequestSeq: TextSelectionItems + 201, CallSeq: TextSelectionItems + 200, "Bash", ToolKind.Command, CardAfterScrollCommand,
            Reason: null, EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0)),
        new HeaderChanged(TextSelectionHeader with { State = ThreadState.NeedsYou, Reason = ThreadStateReason.Approval }),
        new ComposerChanged(new ComposerState(SendBlock.AwaitingApproval, ReplyChips)),
    ];

    private static ThreadHeader TextSelectionHeader { get; } =
        new(ScriptedThread, TextSelectionTitle, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);

    private static FakeWorld WithTextToSelect(TimeProvider? time, bool isLong)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        int count = isLong ? TextSelectionLongItems : TextSelectionItems;
        List<ThreadItem> items = [];
        for (int seq = 1; seq <= count; seq += TextSelectionGroup)
        {
            string number = string.Create(CultureInfo.InvariantCulture, $"{(seq / TextSelectionGroup) + 1:0000}");
            items.Add(new UserMessageItem(seq, $"Question {number}?"));
            items.Add(new AgentMessageItem(seq + 1, [Text([], T($"Answer {number} is "), Code("one line"), T("."))], IsStreaming: false, WasInterrupted: false));
            items.Add(ToolCall(seq + 2, "Grep", ToolKind.File, $"look-{number}"));
            items.Add(ToolCall(seq + 3, "Bash", ToolKind.Command, $"list-{number}", tail: $"found-{number}"));
        }

        items.AddRange(TextSelectionKinds(count));
        world.Threads.ToolOutputs[count + 3] = new ToolOutput([.. Enumerable.Range(1, TextSelectionOutputLines).Select(line => string.Create(CultureInfo.InvariantCulture, $"line-{line}"))], Truncated: false);
        world.Threads.AddThread(TextSelectionHeader, items, new ComposerState(SendBlock.ThreadBusy, ReplyChips), ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, TextSelectionTitle, ThreadState.Working, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }
}
