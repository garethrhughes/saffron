using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

// ThreadState is written with its namespace here: implicit usings also bring in System.Threading.ThreadState.
public sealed record ThreadRow(ThreadId Id, string Title, Threads.ThreadState State, ThreadStateReason Reason);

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

/// <summary>The side panel's footer line: the default provider and how it is signed in.</summary>
public sealed record ProviderFooter(string ProviderName, string CredentialLabel, ProviderConnection Connection);

/// <param name="Scratchpad">The Scratchpad's threads, the one with the latest activity first (DQ-19).</param>
/// <param name="NeedsYou">The threads waiting on the user, the one that has waited longest first: the top bar's pill (items 18, 19).</param>
public sealed record WorkspaceSnapshot(
    IReadOnlyList<ThreadRow> Scratchpad, IReadOnlyList<ProjectRow> Projects,
    WorkspaceSelection Selection, IReadOnlyList<ThreadId> NeedsYou, ProviderFooter? Footer)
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

/// <summary>A project was added or changed (its availability, its threads). <paramref name="Index"/> is its place in the list.</summary>
public sealed record ProjectChanged(ProjectRow Project, int Index) : WorkspaceDelta;

public sealed record ProjectRemoved(string ProjectId) : WorkspaceDelta;

public sealed record WorkspaceDeltaBatch(IReadOnlyList<WorkspaceDelta> Deltas);

/// <param name="OtherWorkingThreads">For the line under the composer ("Runs now. One other thread is working.").</param>
/// <param name="Workspace">The location and base chips' choices for a project; null for the Scratchpad (feature 0004, section 9.2).</param>
public sealed record NewThreadState(ThreadSource Source, ThreadLocation Location, string DraftText, ComposerState Composer, int OtherWorkingThreads, WorkspaceOptions? Workspace = null);
