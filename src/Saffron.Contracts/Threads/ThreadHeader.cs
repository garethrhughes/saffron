namespace Saffron.Contracts.Threads;

/// <param name="IsLiteral">True for a literal thing (a model name, a branch): drawn in Geist Mono.</param>
/// <param name="HasMenu">Draws the chevron. No menu opens in slice 1.</param>
public sealed record ComposerChip(string Id, string Label, bool IsLiteral, bool HasMenu);

public sealed record ComposerState(SendBlock Block, IReadOnlyList<ComposerChip> Chips)
{
    public bool CanSend => Block == SendBlock.None;
}

public enum ThreadLocationKind { Scratchpad, Project }

/// <summary>Where a thread runs (feature 0004, section 4.4).</summary>
public enum WorkspaceKind { Scratchpad, Worktree, Checkout }

/// <param name="Label">"Scratchpad", or a project name.</param>
/// <param name="Workspace">Where the thread runs; Scratchpad for a Scratchpad thread.</param>
/// <param name="Branch">A worktree thread's branch, drawn on the header chip. Null otherwise.</param>
/// <param name="BaseBranch">A worktree thread's base as listed (main, origin/main), for the chip's accessible name only (O-12). Null otherwise.</param>
/// <param name="DisplayPath">The project's path with the home folder as <c>~</c>. Null for a Scratchpad thread.</param>
public sealed record ThreadLocation(
    ThreadLocationKind Kind, string Label,
    WorkspaceKind Workspace = WorkspaceKind.Scratchpad, string? Branch = null, string? BaseBranch = null, string? DisplayPath = null);

/// <summary>Where a new thread is to run (feature 0004, section 8.1).</summary>
/// <param name="BaseBranch">For Worktree: the base as listed (main, origin/main). Null otherwise.</param>
/// <param name="BaseIsRemote">The base chosen is the remote-tracking branch of that name, not a local one (review C, X2c-I11).</param>
public sealed record Placement(WorkspaceKind Kind, string? BaseBranch, bool BaseIsRemote = false);

public sealed record ThreadHeader(ThreadId Id, string Title, ThreadLocation Location, ThreadState State, ThreadStateReason Reason, bool CanPause);
