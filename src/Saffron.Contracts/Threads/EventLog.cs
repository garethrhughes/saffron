namespace Saffron.Contracts.Threads;

/// <summary>One row of the event log panel. Carries sizes and names, never message text.</summary>
public sealed record EventLogField(string Name, string Value);

public sealed record EventLogRow(long Seq, DateTimeOffset At, string Kind, string? StepExecutionId, IReadOnlyList<EventLogField> Fields);

public sealed record EventLogPage(IReadOnlyList<EventLogRow> Rows, bool HasOlder);

/// <param name="IsReset">True for the first batch: replace what is shown.</param>
public sealed record EventLogBatch(bool IsReset, IReadOnlyList<EventLogRow> Rows, bool HasOlder);
