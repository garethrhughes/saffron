using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Feature 0027: a working thread far longer than the window, which the head scrolls to its top, as a user reading back
/// would, before <see cref="CardArrives"/> is published: the approval card must then be wholly in view at the bottom.
/// </summary>
public static partial class Fixtures
{
    /// <summary>A long working thread, scrolled up, then a command waits for the user (feature 0027).</summary>
    public const string CardAfterScroll = "card-after-scroll";

    private const int CardAfterScrollMessages = 40;
    private const int CardAfterScrollSeed = 20261215;
    private const string CardAfterScrollTitle = "Read back while it works";
    private const string CardAfterScrollCommand = "npm install --save-dev msw";

    private static readonly ThreadLocation CardAfterScrollLocation = new(ThreadLocationKind.Scratchpad, "Scratchpad");

    /// <summary>
    /// What the engine publishes as the thread stops for the user: the waiting call, its card, and Needs you. Built when asked
    /// for, after every static field of this class (the chips) has its value.
    /// </summary>
    public static IReadOnlyList<ThreadDelta> CardArrives =>
    [
        new ItemsAppended([ToolCall(CardAfterScrollMessages + 1, "Bash", ToolKind.Command, CardAfterScrollCommand, ToolCallStatus.WaitingForYou)]),
        new ApprovalChanged(new ApprovalCard(
            RequestSeq: CardAfterScrollMessages + 2, CallSeq: CardAfterScrollMessages + 1, "Bash", ToolKind.Command, CardAfterScrollCommand,
            "It adds a dev dependency so the contract tests can fake a provider that stalls.", EveryCommandAsks, ApprovalOfferKind.Exact,
            OfferLabel: null, MoreWaiting: 0)),
        new HeaderChanged(new ThreadHeader(ScriptedThread, CardAfterScrollTitle, CardAfterScrollLocation, ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true)),
        new ComposerChanged(new ComposerState(SendBlock.AwaitingApproval, ReplyChips)),
    ];

    private static FakeWorld WithCardToCome(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        Random random = new(CardAfterScrollSeed);
        List<ThreadItem> items = [];
        for (int seq = 1; seq <= CardAfterScrollMessages; seq++)
        {
            string text = Filler(random, seq);
            items.Add(seq % 2 == 1
                ? new UserMessageItem(seq, text)
                : new AgentMessageItem(seq, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)])], IsStreaming: false, WasInterrupted: false));
        }

        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, CardAfterScrollTitle, CardAfterScrollLocation, ThreadState.Working, ThreadStateReason.None, CanPause: true),
            items,
            new ComposerState(SendBlock.ThreadBusy, ReplyChips));
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, CardAfterScrollTitle, ThreadState.Working, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }
}
