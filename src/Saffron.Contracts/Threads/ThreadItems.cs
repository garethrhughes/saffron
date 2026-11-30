namespace Saffron.Contracts.Threads;

public enum TextBlockKind { Paragraph, Heading, ListItem, Code }

[Flags]
public enum SpanStyle { None = 0, Strong = 1, Emphasis = 2, Code = 4 }

public sealed record TextSpan(string Text, SpanStyle Style = SpanStyle.None);

/// <param name="Level">Heading level 1 to 6, or list nesting depth from 0.</param>
/// <param name="Marker">For a list item, what is drawn before it: a bullet or "3.".</param>
/// <param name="IsClosed">False only for the tail block of a streaming message, whose one span is the plain source text.</param>
public sealed record TextBlock(TextBlockKind Kind, IReadOnlyList<TextSpan> Spans, int Level = 0, string? Marker = null, bool IsClosed = true);

/// <summary>One thing the thread view draws. <paramref name="Seq"/> is the event sequence number it is keyed and ordered by.</summary>
public abstract record ThreadItem(long Seq);

/// <param name="IsRetry">True for the message a Retry sent (feature 0002, section 5.3): drawn as a compact "Retried" row, not a bubble.</param>
public sealed record UserMessageItem(long Seq, string Text, bool IsRetry = false) : ThreadItem(Seq);

public sealed record AgentMessageItem(long Seq, IReadOnlyList<TextBlock> Blocks, bool IsStreaming, bool WasInterrupted) : ThreadItem(Seq);

public sealed record RunErrorItem(long Seq, RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter) : ThreadItem(Seq);

/// <summary>Where a tool call has got to (feature 0002, section 6.1).</summary>
public enum ToolCallStatus { Running, Succeeded, Failed, Denied, Interrupted }

/// <summary>Decides the name's colour: the frames draw reads and writes in ok, commands in warn. The UI never matches a tool name (D-15).</summary>
public enum ToolKind { File, Command, Other }

/// <summary>One tool call, keyed by the seq of its <c>tool_call</c> event. Its result is not an item: it sets <paramref name="Status"/>.</summary>
/// <param name="Tool">The tool's name as the runtime gives it; drawn in Geist Mono.</param>
/// <param name="Target">A relative path, a pattern or a first line; drawn in Geist Mono. At most 200 characters.</param>
/// <param name="Tail">Only for Failed and Denied: up to two lines that say why.</param>
public sealed record ToolCallItem(long Seq, string Tool, ToolKind Kind, string Target, ToolCallStatus Status, string? Tail) : ThreadItem(Seq);

/// <summary>What the WsFailed card shows while a thread is Failed. A projection of the last error, not an item (D-11).</summary>
/// <param name="CanRetry">False for a kind that cannot be retried; the card then offers Open Providers instead.</param>
/// <param name="RetryAfter">For a usage limit: Retry stays disabled until then.</param>
/// <param name="ToolCallsFinished">Calls that finished in the step that broke; the card's sentence counts them.</param>
public sealed record FailureCard(RunErrorKind Kind, bool CanRetry, DateTimeOffset? RetryAfter, int ToolCallsFinished);

/// <param name="OldestLoadedSeq">The lowest Seq in <paramref name="Items"/>; pass it to ReadOlderAsync.</param>
/// <param name="Failure">The failure card while the thread is Failed; null otherwise.</param>
public sealed record ThreadSnapshot(ThreadHeader Header, IReadOnlyList<ThreadItem> Items, long OldestLoadedSeq, bool HasOlder, ComposerState Composer, FailureCard? Failure = null);

public sealed record ThreadPage(IReadOnlyList<ThreadItem> Items, bool HasOlder);
