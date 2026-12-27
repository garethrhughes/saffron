using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

/// <summary>The step a workflow thread is at, for All threads (feature 0037, AC-11).</summary>
/// <param name="Number">Its place among the workflow's agent, gate and run steps, as the strip counts.</param>
/// <param name="Name">What the strip calls it: the agent's name for an agent step, the step's id otherwise.</param>
public sealed record AllThreadsStep(int Number, string Name);

/// <summary>What a thread that needs the user asks for (feature 0037, AC-11): a closed code, never a tool's name, target or input.</summary>
public enum WaitingFor
{
    /// <summary>The thread asks for nothing, or its <see cref="ThreadStateReason"/> says all there is to say.</summary>
    None,

    /// <summary>To run a command.</summary>
    Command,

    /// <summary>To write or change a file.</summary>
    Edit,

    /// <summary>To use any other tool.</summary>
    OtherTool,

    /// <summary>To accept its project's commands, before its first step.</summary>
    ProjectCommands,
}

/// <summary>
/// One thread as All threads shows it (feature 0037, AC-11): codes and names, from which the UI writes the sentence. No
/// message, command, path or tool input is ever in it.
/// </summary>
/// <param name="ProjectId">Null for a Scratchpad thread.</param>
/// <param name="LatestActivity">
/// What a group sorted by activity orders by; for a queued thread it is when it was started, which is its place in the queue
/// (then by id). Threads that need the user are in the order of <see cref="WorkspaceSnapshot.NeedsYou"/>, as the pill has them.
/// </param>
/// <param name="Step">Null for an agent thread, or a workflow thread at no step.</param>
/// <param name="Failure">Why it failed, while it is Failed; null otherwise.</param>
/// <param name="CanRetry">The failure can be retried: the row offers Retry.</param>
/// <param name="QueueBlock">
/// For a queued thread: what holds the whole queue, such as a locked keychain, or that it is paused
/// (<see cref="SendBlock.PausedSinceReopened"/>); <see cref="SendBlock.None"/> while it only
/// waits for a slot, and for every other thread.
/// </param>
/// <param name="Asks">For a thread that needs the user: what its oldest waiting card asks for.</param>
/// <param name="StoppedByUser">
/// The thread is Stopped by the user's own Stop: at a sign-off, at a loop's question, at a publish step or after a failure. False for one
/// that was paused and for one Saffron stopped (DQ-261).
/// </param>
public sealed record AllThreadsRow(
    ThreadId Id, string Title, string? ProjectId, Threads.ThreadState State, ThreadStateReason Reason, DateTimeOffset LatestActivity,
    AllThreadsStep? Step = null, RunErrorKind? Failure = null, bool CanRetry = false, SendBlock QueueBlock = SendBlock.None,
    WaitingFor Asks = WaitingFor.None, bool StoppedByUser = false);

/// <summary>A change to what All threads shows. A closed set; the view model ignores a kind it does not know.</summary>
public abstract record AllThreadsDelta;

/// <summary>Always the first delta of a subscription.</summary>
/// <param name="Rows">Every thread, in no particular order: the UI groups and sorts them.</param>
/// <param name="RunningCap">How many threads may work at once, for the footer.</param>
public sealed record AllThreadsReset(IReadOnlyList<AllThreadsRow> Rows, int RunningCap) : AllThreadsDelta;

/// <summary>A thread is new or changed: an upsert by its id.</summary>
public sealed record AllThreadsRowChanged(AllThreadsRow Row) : AllThreadsDelta;

public sealed record AllThreadsRowRemoved(ThreadId Id) : AllThreadsDelta;

public sealed record RunningCapChanged(int RunningCap) : AllThreadsDelta;

/// <summary>Everything to apply in one dispatcher post.</summary>
public sealed record AllThreadsDeltaBatch(IReadOnlyList<AllThreadsDelta> Deltas);
