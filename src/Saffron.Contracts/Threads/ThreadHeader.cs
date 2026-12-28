namespace Saffron.Contracts.Threads;

/// <param name="IsLiteral">True for a literal thing (a model name, a branch): drawn in Geist Mono.</param>
/// <param name="HasMenu">Draws the chevron. No menu opens in slice 1.</param>
public sealed record ComposerChip(string Id, string Label, bool IsLiteral, bool HasMenu);

/// <summary>The ids of the chips the engine sends, so the UI can word them (DQ-20).</summary>
public static class ComposerChipIds
{
    /// <summary>The agent, or the workflow: with no workflow to choose it reads "Single agent".</summary>
    public const string Agent = "agent";

    public const string Model = "model";

    /// <summary>What the agent asks before; its label is a <see cref="PermissionModes"/> code.</summary>
    public const string Permissions = "permissions";
}

/// <summary>The permission modes a thread can run in, as codes; the UI writes the words.</summary>
public static class PermissionModes
{
    /// <summary>Every command asks first (feature 0003, section 6).</summary>
    public const string AskBeforeCommands = "ask-before-commands";
}

/// <param name="QueueBlock">
/// For a queued thread: what holds it besides a slot, as its <see cref="Workspace.AllThreadsRow.QueueBlock"/> says (feature 0037,
/// AC-13); <see cref="SendBlock.None"/> while it only waits for a slot, and for every other thread.
/// </param>
public sealed record ComposerState(SendBlock Block, IReadOnlyList<ComposerChip> Chips, SendBlock QueueBlock = SendBlock.None)
{
    public bool CanSend => Block == SendBlock.None;

    /// <summary>
    /// Feature 0044, AC-15: a Retry runs a step again that Saffron runs itself (<c>run</c>, <c>report</c> or <c>publish</c>), so it takes no attachments, also while
    /// <see cref="Block"/> says something else, such as that the project's folder is gone. False where it runs another round, whose first agent is given them.
    /// </summary>
    public bool RetriesOwnStep { get; init; }

    /// <summary>
    /// Feature 0031, AC-6: the thread allowances the thread holds, in a fixed order (Reading, then Builds and tests); empty for
    /// none. Shown under the permission chip's list, each with a way to withdraw it.
    /// </summary>
    public IReadOnlyList<ThreadAllowance> Allowances { get; init; } = [];

    /// <summary>
    /// Feature 0031, round 2 (infosec L-6): allowances withdrawn from the thread whose withdrawal could not be saved. They no
    /// longer cover any command, but would come back after a restart; the list says so and offers to try again.
    /// </summary>
    public IReadOnlyList<ThreadAllowance> AllowancesNotSaved { get; init; } = [];

    /// <summary>Feature 0039, AC-8: the connections' tools allowed in the thread, by connection and tool.</summary>
    public IReadOnlyList<ConnectionAllowance> ConnectionAllowances { get; init; } = [];

    /// <summary>As <see cref="AllowancesNotSaved"/>, for a connection's tool.</summary>
    public IReadOnlyList<ConnectionAllowance> ConnectionAllowancesNotSaved { get; init; } = [];

    /// <summary>Feature 0046, AC-1: whether a model answers commands' approvals for the user; null where the thread's provider can't.</summary>
    public CheckerSwitch? Checker { get; init; }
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

public sealed record ThreadHeader(ThreadId Id, string Title, ThreadLocation Location, ThreadState State, ThreadStateReason Reason, bool CanPause)
{
    /// <summary>
    /// Feature 0035, AC-1: the id of the workflow's <c>publish</c> step the thread is held at, while <see cref="State"/> is
    /// <see cref="ThreadState.NeedsYou"/> with <see cref="ThreadStateReason.HeldPublish"/>; null anywhere else. The Commit panel
    /// opens with the stop's answers (<see cref="Commits.ICommitService"/>) while it is set.
    /// </summary>
    public string? PublishStep { get; init; }

    /// <summary>Stopped by the user's own Stop, not paused and not by Saffron (feature 0047, DQ-433).</summary>
    public bool StoppedByUser { get; init; }
}
