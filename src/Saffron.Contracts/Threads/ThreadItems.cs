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

public sealed record UserMessageItem(long Seq, string Text) : ThreadItem(Seq);

public sealed record AgentMessageItem(long Seq, IReadOnlyList<TextBlock> Blocks, bool IsStreaming, bool WasInterrupted) : ThreadItem(Seq);

public sealed record RunErrorItem(long Seq, RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter) : ThreadItem(Seq);

/// <param name="OldestLoadedSeq">The lowest Seq in <paramref name="Items"/>; pass it to ReadOlderAsync.</param>
public sealed record ThreadSnapshot(ThreadHeader Header, IReadOnlyList<ThreadItem> Items, long OldestLoadedSeq, bool HasOlder, ComposerState Composer);

public sealed record ThreadPage(IReadOnlyList<ThreadItem> Items, bool HasOlder);
