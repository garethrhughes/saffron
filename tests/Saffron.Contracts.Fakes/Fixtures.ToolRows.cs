using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>One thing that happens to the tool-rows thread, after which it is looked at.</summary>
/// <param name="Name">The picture's name.</param>
/// <param name="Deltas">What the engine sends.</param>
/// <param name="Rows">How many rows each box has, from the top: what the picture must show, no more and no less.</param>
public sealed record ToolRowsStep(string Name, IReadOnlyList<ThreadDelta> Deltas, IReadOnlyList<int> Rows)
{
    /// <summary>The call whose row is pressed after the deltas, or null.</summary>
    public long? Press { get; init; }

    /// <summary>The thread is scrolled to its start and back to its end.</summary>
    public bool ScrollsAway { get; init; }
}

/// <summary>
/// Consecutive tool calls are one box (docs/design/DELTA-2026-12-27-tool-rows.md): the delta's "To check" list as steps that
/// <c>scripts/fidelity/check-tool-rows.sh</c> takes a picture after each of.
/// </summary>
public static partial class Fixtures
{
    public const string ToolRows = "tool-rows";

    private const string ToolRowsTitle = "Find the check command";
    private const int ToolRowsAbove = 60;

    /// <summary>What a command of the thread wrote, for the row that is opened.</summary>
    private static readonly string[] ToolRowsOutput = ["e2e:", "cd e2e && npm test", "lint:", "eslint ."];

    private static readonly ToolCallItem[] EightCalls =
    [
        ToolCall(3, "Grep", ToolKind.File, @"make check|npm run check|\bcheck\b.*(command|target|script)|scripts/check"),
        ToolCall(4, "Glob", ToolKind.File, "scripts/**"),
        ToolCall(5, "Grep", ToolKind.File, "make (check|ci|lint|test|verify)|ci-local"),
        ToolCall(6, "Read", ToolKind.File, "CLAUDE.md"),
        ToolCall(7, "Read", ToolKind.File, "AGENTS.md"),
        ToolCall(8, "Grep", ToolKind.File, "`check`|check command|\"check\"|\\bcheck\\b script"),
        ToolCall(9, "Glob", ToolKind.File, ".claude/{commands,skills}/*"),
        ToolCall(10, "Grep", ToolKind.File, @"/check\b"),
    ];

    /// <summary>The steps, in order; each goes on from the one before.</summary>
    public static IReadOnlyList<ToolRowsStep> ToolRowsSteps()
    {
        UserMessageItem asked = new(1, "Is there a check command?");
        AgentMessageItem words = Words(2, "Those matches are too broad. I'll search for references to a ", "check", " command that doesn't exist.");
        ToolCallItem[] tails =
        [
            ToolCall(3, "Bash", ToolKind.Command, "ls -la; cat package.json Makefile justfile 2>/dev/null | head -60", tail: "cd e2e && npm test"),
            ToolCall(4, "Grep", ToolKind.File, "check"),
            ToolCall(5, "Bash", ToolKind.Command, "ls -la; cat package.json Makefile justfile 2>/dev/null | head -60", tail: "e2e:\ncd e2e && npm test") with { Decision = ToolCallDecision.AllowedOnce },
            ToolCall(6, "Grep", ToolKind.File, "check"),
        ];
        AgentMessageItem blank = new(5, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("\n ")])], IsStreaming: false, WasInterrupted: false);
        AgentMessageItem empty = new(6, [], IsStreaming: false, WasInterrupted: false, Model: "sonnet");

        return
        [
            new("grow-1", [Loaded(asked, words, EightCalls[0])], [1]),
            new("grow-2", [new ItemsAppended([EightCalls[1]])], [2]),
            new("grow-3", [new ItemsAppended([EightCalls[2]])], [3]),
            new("grow-5", [new ItemsAppended([EightCalls[3]]), new ItemsAppended([EightCalls[4]])], [5]),

            // The owner's screenshot: five calls that came one by one, then three together.
            new("eight", [new ItemsAppended(EightCalls[5..])], [8]),
            new("eight-loaded", [Loaded([asked, words, .. EightCalls])], [8]),
            new("tails", [Loaded([asked, .. tails])], [4]),
            new("tails-grown", [Loaded(asked, tails[0]), .. tails[1..].Select(call => new ItemsAppended([call]))], [4]),
            new("blank-waits", [Loaded(asked, words, EightCalls[0], EightCalls[1]), new ItemsAppended([new AgentMessageItem(5, [], IsStreaming: true, WasInterrupted: false)])], [2]),
            new("blank-opens", [new BlockOpened(5, 0, TextBlockKind.Paragraph), new TailTextAppended(5, 0, "\n ")], [2]),
            new("blank-streamed", [new MessageClosed(5, WasInterrupted: false), new ItemsAppended([ToolCall(6, "Read", ToolKind.File, "AGENTS.md")])], [3]),
            new("blank-loaded", [Loaded(asked, words, EightCalls[0], EightCalls[1], blank, empty, ToolCall(7, "Read", ToolKind.File, "AGENTS.md"))], [3]),
            new("words", [new ItemsAppended([new AgentMessageItem(8, [], IsStreaming: true, WasInterrupted: false)]), new BlockOpened(8, 0, TextBlockKind.Paragraph), new TailTextAppended(8, 0, "Nothing here.")], [3]),
            new("after-words", [new MessageClosed(8, WasInterrupted: false), new ItemsAppended([ToolCall(9, "Read", ToolKind.File, "README.md"), ToolCall(10, "Read", ToolKind.File, "Makefile")])], [3, 2]),
            new("opened", [Loaded([asked, .. tails])], [4]) { Press = 5 },
            new("closed", [], [4]) { Press = 5 },
            new("hidden", [Loaded(asked, words, EightCalls[0], ToolCall(4, "Grep", ToolKind.File, @"first line\u{A}second line\u{A}third line"), ToolCall(5, "Read", ToolKind.File, @"notes/\u{202E}fdp.exe"), EightCalls[3])], [4]),
            new("names", [Loaded(asked, words, ToolCall(3, "Read", ToolKind.File, "AGENTS.md"), ToolCall(4, "WebFetch", ToolKind.Other, "https://example.org/a"), ToolCall(5, @"no_such\u{A}tool\u{202E}" + new string('x', 39) + "…", ToolKind.Other, "notes.md", ToolCallStatus.Denied), ToolCall(6, "一二三四五六七八九十一二", ToolKind.Other, "README.md", ToolCallStatus.Denied), ToolCall(7, "Read", ToolKind.File, "README.md"))], [5]),
            new("scrolled", [Loaded([.. Enumerable.Range(0, ToolRowsAbove).Select(index => new UserMessageItem(index - ToolRowsAbove, "Look again.")), asked, words, .. EightCalls])], [8]) { ScrollsAway = true },
        ];
    }

    private static FakeWorld WithToolRows(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        world.Threads.ToolOutputs[5] = new ToolOutput(ToolRowsOutput, Truncated: false);
        world.Threads.AddThread(ToolRowsHeader, [new UserMessageItem(1, "Is there a check command?")], ToolRowsComposer, ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, ToolRowsTitle, ThreadState.Working, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    private static ThreadHeader ToolRowsHeader { get; } =
        new(ScriptedThread, ToolRowsTitle, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);

    private static ComposerState ToolRowsComposer => new(SendBlock.ThreadBusy, ReplyChips);

    private static ThreadReset Loaded(params ThreadItem[] items) => new(new ThreadSnapshot(ToolRowsHeader, items, items[0].Seq, HasOlder: false, ToolRowsComposer));

    private static AgentMessageItem Words(long seq, string before, string code, string after) =>
        new(seq, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(before), new TextSpan(code, SpanStyle.Code), new TextSpan(after)])], IsStreaming: false, WasInterrupted: false);
}
