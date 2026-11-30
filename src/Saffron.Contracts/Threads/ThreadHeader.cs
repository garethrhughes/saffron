namespace Saffron.Contracts.Threads;

/// <param name="IsLiteral">True for a literal thing (a model name, a branch): drawn in Geist Mono.</param>
/// <param name="HasMenu">Draws the chevron. No menu opens in slice 1.</param>
public sealed record ComposerChip(string Id, string Label, bool IsLiteral, bool HasMenu);

public sealed record ComposerState(SendBlock Block, IReadOnlyList<ComposerChip> Chips)
{
    public bool CanSend => Block == SendBlock.None;
}

public enum ThreadLocationKind { Scratchpad, Project }

/// <param name="Label">"Scratchpad", or a project name.</param>
public sealed record ThreadLocation(ThreadLocationKind Kind, string Label);

public sealed record ThreadHeader(ThreadId Id, string Title, ThreadLocation Location, ThreadState State, ThreadStateReason Reason, bool CanPause);
