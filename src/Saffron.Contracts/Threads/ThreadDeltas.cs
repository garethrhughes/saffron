namespace Saffron.Contracts.Threads;

/// <summary>A change to one subscription's view state. A closed set; the view model ignores a kind it does not know.</summary>
public abstract record ThreadDelta;

/// <summary>Always the first delta of a subscription, and sent again if the service has to resynchronise.</summary>
public sealed record ThreadReset(ThreadSnapshot Snapshot) : ThreadDelta;

public sealed record HeaderChanged(ThreadHeader Header) : ThreadDelta;

public sealed record ComposerChanged(ComposerState Composer) : ThreadDelta;

public sealed record ItemsAppended(IReadOnlyList<ThreadItem> Items) : ThreadDelta;

public sealed record ItemReplaced(ThreadItem Item) : ThreadDelta;

/// <summary>A new tail block on a streaming message; the previous tail was closed by a BlockClosed in the same or an earlier batch.</summary>
public sealed record BlockOpened(long Seq, int BlockIndex, TextBlockKind Kind) : ThreadDelta;

/// <summary>Text to append to the tail block. At most one per message per batch.</summary>
public sealed record TailTextAppended(long Seq, int BlockIndex, string Text) : ThreadDelta;

/// <summary>
/// The parsed block that replaces the tail's plain text, once. It never changes again. Its kind is the one the block opened
/// with, except that a <see cref="TextBlockKind.Paragraph"/> may close as a table, a heading (it was underlined) or code (a
/// table shown as its source), and a <see cref="TextBlockKind.Table"/> as code. It may hold less than the tail showed: when the
/// last line of a longer block turns out to be a table's header, that line is in the next block, which opens at once.
/// </summary>
public sealed record BlockClosed(long Seq, int BlockIndex, TextBlock Block) : ThreadDelta;

public sealed record MessageClosed(long Seq, bool WasInterrupted) : ThreadDelta;

/// <summary>
/// A running command's output so far (feature 0022, AC-1): cleaned, at most its last 64 Ki characters, sent at most every
/// 100 ms while the call runs. Held in memory only: never an event. A view opened while the command runs gets what is held now in the
/// same batch as its <see cref="ThreadReset"/> (feature 0044). Its text is the user's (confidential).
/// </summary>
/// <param name="Tail">Its last two non-empty lines, at most 200 characters, worked out once by the engine for the row's tail.</param>
/// <param name="Appended">
/// How many characters the command has written in all; the difference from the last one seen bounds how many lines can have
/// left the top of the window (re-check of 476eff0, n3). Null when not known.
/// </param>
public sealed record ToolOutputChanged(long Seq, string Text, string? Tail = null, long? Appended = null) : ThreadDelta
{
    /// <summary>
    /// Feature 0044: the lines held now, with their colours; <c>Lines[i]</c> is line <c>FirstLine + i</c> of the output. A line's number never
    /// changes, and only the newest line can still get other text (it grows, or is written over): every line before it is final. The newest can also go
    /// away: a program that writes over it with nothing leaves one line fewer than before. So a view that had an earlier one of these drops its lines before
    /// <see cref="FirstLine"/> and any past the end of these, looks again at the last line it had, and adds those after it.
    /// </summary>
    public IReadOnlyList<StyledLine> Lines { get; init; } = [];

    /// <summary>The number of the first of <see cref="Lines"/>, from 0: how many lines have been let go at the start. Over 0, the output shown is cut.</summary>
    public long FirstLine { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(ToolOutputChanged);
}

/// <summary>The failure card appeared, changed, or went (null) because the thread left Failed.</summary>
public sealed record FailureChanged(FailureCard? Card) : ThreadDelta;

/// <summary>The approval card appeared, moved to the next waiting request, or went (null) because none waits (feature 0003, section 6.2).</summary>
public sealed record ApprovalChanged(ApprovalCard? Card) : ThreadDelta;

/// <summary>The rounds card appeared or went (null) (feature 0016, section 4).</summary>
public sealed record RoundsCardChanged(RoundsCard? Card) : ThreadDelta;

/// <summary>The sign-off card appeared, moved to another gate, or went (null) (feature 0016, section 5).</summary>
public sealed record GateCardChanged(GateCard? Card) : ThreadDelta;

/// <summary>The thread's last snapshot could not be written, or the next one was (feature 0005, section 6.3).</summary>
public sealed record ChangesRecordingChanged(bool NotRecorded) : ThreadDelta;

/// <summary>The thread was deleted; the subscription then completes.</summary>
public sealed record ThreadRemoved : ThreadDelta;

/// <summary>The thread's pull request changed (feature 0036): opened, its checks line, its merge watch's line, or its worktree removed.</summary>
public sealed record PullRequestChanged(Commits.PullRequestView PullRequest) : ThreadDelta;

/// <summary>Everything to apply in one dispatcher post. The service sends at most 30 a second per subscription.</summary>
public sealed record ThreadDeltaBatch(IReadOnlyList<ThreadDelta> Deltas);
