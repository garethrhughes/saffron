using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

// ThreadState is written with its namespace here: implicit usings also bring in System.Threading.ThreadState.
public sealed record ThreadRow(ThreadId Id, string Title, Threads.ThreadState State, ThreadStateReason Reason);

/// <summary>Always empty from the engine in slice 1; the side panel still draws it for the fixtures.</summary>
public sealed record ProjectRow(string Id, string Name, IReadOnlyList<ThreadRow> Threads);

public abstract record WorkspaceSelection;

public sealed record NewThreadSelected(ThreadSource Source) : WorkspaceSelection;

public sealed record ThreadSelected(ThreadId Id) : WorkspaceSelection;

/// <summary>The side panel's footer line: the default provider and how it is signed in.</summary>
public sealed record ProviderFooter(string ProviderName, string CredentialLabel, ProviderConnection Connection);

public sealed record WorkspaceSnapshot(
    IReadOnlyList<ThreadRow> Scratchpad, IReadOnlyList<ProjectRow> Projects,
    WorkspaceSelection Selection, int NeedsYouCount, ProviderFooter? Footer);

public abstract record WorkspaceDelta;

public sealed record WorkspaceReset(WorkspaceSnapshot Snapshot) : WorkspaceDelta;

/// <param name="ProjectId">Null for a Scratchpad thread.</param>
/// <param name="Index">Where the row sits in its list after the change.</param>
public sealed record ThreadRowChanged(ThreadRow Row, string? ProjectId, int Index) : WorkspaceDelta;

public sealed record ThreadRowRemoved(ThreadId Id) : WorkspaceDelta;

public sealed record SelectionChanged(WorkspaceSelection Selection) : WorkspaceDelta;

public sealed record NeedsYouCountChanged(int Count) : WorkspaceDelta;

public sealed record ProviderFooterChanged(ProviderFooter? Footer) : WorkspaceDelta;

public sealed record WorkspaceDeltaBatch(IReadOnlyList<WorkspaceDelta> Deltas);

/// <param name="OtherWorkingThreads">For the line under the composer ("Runs now. One other thread is working.").</param>
public sealed record NewThreadState(ThreadSource Source, ThreadLocation Location, string DraftText, ComposerState Composer, int OtherWorkingThreads);
