using Saffron.Contracts.Threads;

namespace Saffron.Core.Storage;

/// <summary>The names thread states, reasons and title sources have in the store, and the states' and reasons' in event payloads (ADR 0011).</summary>
public static class ThreadStateNames
{
    public static string Of(ThreadState state) => state switch
    {
        ThreadState.Draft => "draft",
        ThreadState.Queued => "queued",
        ThreadState.Working => "working",
        ThreadState.NeedsYou => "needs_you",
        ThreadState.Failed => "failed",
        ThreadState.Done => "done",
        ThreadState.Stopped => "stopped",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a thread state."),
    };

    public static ThreadState State(string name) => name switch
    {
        "draft" => ThreadState.Draft,
        "queued" => ThreadState.Queued,
        "working" => ThreadState.Working,
        "needs_you" => ThreadState.NeedsYou,
        "failed" => ThreadState.Failed,
        "done" => ThreadState.Done,
        "stopped" => ThreadState.Stopped,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a thread state."),
    };

    public static string Of(ThreadTitleSource source) => source switch
    {
        ThreadTitleSource.FirstLine => "first_line",
        ThreadTitleSource.Named => "named",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Not a title source."),
    };

    public static ThreadTitleSource TitleSource(string name) => name switch
    {
        "first_line" => ThreadTitleSource.FirstLine,
        "named" => ThreadTitleSource.Named,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a title source."),
    };

    /// <summary>Null for no reason: the column is empty then.</summary>
    public static string? Of(ThreadStateReason reason) => reason switch
    {
        ThreadStateReason.None => null,
        ThreadStateReason.Paused => "paused",
        ThreadStateReason.Approval => "approval",
        ThreadStateReason.Gate => "gate",
        ThreadStateReason.Question => "question",
        ThreadStateReason.RoundsExhausted => "rounds_exhausted",
        ThreadStateReason.HeldSend => "held_send",
        ThreadStateReason.HeldPublish => "held_publish",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Not a thread state reason."),
    };

    public static ThreadStateReason Reason(string? name) => name switch
    {
        null or "" => ThreadStateReason.None,
        "paused" => ThreadStateReason.Paused,
        "approval" => ThreadStateReason.Approval,
        "gate" => ThreadStateReason.Gate,
        "question" => ThreadStateReason.Question,
        "rounds_exhausted" => ThreadStateReason.RoundsExhausted,
        "held_send" => ThreadStateReason.HeldSend,
        "held_publish" => ThreadStateReason.HeldPublish,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a thread state reason."),
    };
}
