using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

// ThreadState is written with its namespace here: implicit usings also bring in System.Threading.ThreadState.
public sealed record ThreadRow(ThreadId Id, string Title, Threads.ThreadState State, ThreadStateReason Reason)
{
    /// <summary>Stopped by the user's own Stop, not paused and not by Saffron (feature 0047, DQ-433).</summary>
    public bool StoppedByUser { get; init; }
}

/// <summary>Whether a project's folder is still where it was added (feature 0004, section 2.5).</summary>
public enum ProjectAvailability { Available, Missing }

/// <summary>A project in the side panel, its threads newest first (feature 0004, section 2.3).</summary>
/// <param name="DisplayPath">The project's path with the home folder as <c>~</c>.</param>
/// <param name="CanRemove">True when Remove from list is offered: the project has no threads (O-8).</param>
public sealed record ProjectRow(
    string Id, string Name, IReadOnlyList<ThreadRow> Threads,
    ProjectAvailability Availability = ProjectAvailability.Available, string DisplayPath = "", bool CanRemove = false);

public abstract record WorkspaceSelection;

public sealed record NewThreadSelected(ThreadSource Source) : WorkspaceSelection;

public sealed record ThreadSelected(ThreadId Id) : WorkspaceSelection;

/// <summary>All threads, by what each needs (feature 0037, ADR 0077 point 11).</summary>
public sealed record AllThreadsSelected : WorkspaceSelection;

/// <summary>The side panel's footer line: the default provider and how it is signed in.</summary>
public sealed record ProviderFooter(string ProviderName, string CredentialLabel, ProviderConnection Connection);

/// <summary>Something about this computer the user is told once, in a dialog (R-056, ADR 0046).</summary>
public enum MachineNoticeKind
{
    /// <summary>
    /// AppArmor stops bubblewrap from using a user namespace (Ubuntu 24.04), so Saffron's sandbox can run no command.
    /// The fix is a system change only the user can make: Saffron's AppArmor profile for bwrap, or Ubuntu 24.10 or later.
    /// </summary>
    UserNamespacesRestricted,
}

/// <param name="ProfileFile">
/// For <see cref="MachineNoticeKind.UserNamespacesRestricted"/>: Saffron's AppArmor profile as this build ships it, for the
/// commands the dialog shows; null when this build has none.
/// </param>
public sealed record MachineNotice(MachineNoticeKind Kind, string? ProfileFile = null);

/// <param name="Scratchpad">The Scratchpad's threads, the one with the latest activity first (DQ-19).</param>
/// <param name="NeedsYou">The threads waiting on the user, the one that has waited longest first: the top bar's pill (items 18, 19).</param>
/// <param name="Notice">A notice about this computer not yet dismissed (R-056); null when there is none.</param>
public sealed record WorkspaceSnapshot(
    IReadOnlyList<ThreadRow> Scratchpad, IReadOnlyList<ProjectRow> Projects,
    WorkspaceSelection Selection, IReadOnlyList<ThreadId> NeedsYou, ProviderFooter? Footer, MachineNotice? Notice = null)
{
    public int NeedsYouCount => NeedsYou.Count;
}

public abstract record WorkspaceDelta;

public sealed record WorkspaceReset(WorkspaceSnapshot Snapshot) : WorkspaceDelta;

/// <param name="ProjectId">Null for a Scratchpad thread.</param>
/// <param name="Index">Where the row sits in its list after the change.</param>
public sealed record ThreadRowChanged(ThreadRow Row, string? ProjectId, int Index) : WorkspaceDelta;

public sealed record ThreadRowRemoved(ThreadId Id) : WorkspaceDelta;

public sealed record SelectionChanged(WorkspaceSelection Selection) : WorkspaceDelta;

/// <summary>The threads waiting on the user changed: all of them, the one that has waited longest first.</summary>
public sealed record NeedsYouChanged(IReadOnlyList<ThreadId> OldestFirst) : WorkspaceDelta;

public sealed record ProviderFooterChanged(ProviderFooter? Footer) : WorkspaceDelta;

/// <summary>A notice about this computer appeared, or was dismissed (null).</summary>
public sealed record MachineNoticeChanged(MachineNotice? Notice) : WorkspaceDelta;

/// <summary>A project was added or changed (its availability, its threads). <paramref name="Index"/> is its place in the list.</summary>
public sealed record ProjectChanged(ProjectRow Project, int Index) : WorkspaceDelta;

public sealed record ProjectRemoved(string ProjectId) : WorkspaceDelta;

public sealed record WorkspaceDeltaBatch(IReadOnlyList<WorkspaceDelta> Deltas);

/// <param name="OtherWorkingThreads">For the line under the composer ("Runs now. One other thread is working.").</param>
/// <param name="Workspace">The location and base chips' choices for a project; null for the Scratchpad (feature 0004, section 9.2).</param>
/// <param name="WouldQueue">A thread started now would wait in the queue instead of running at once (feature 0037, AC-9).</param>
public sealed record NewThreadState(ThreadSource Source, ThreadLocation Location, string DraftText, ComposerState Composer, int OtherWorkingThreads, WorkspaceOptions? Workspace = null, bool WouldQueue = false);
