using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Projects;
using Saffron.Core.Shells;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>What the user's shells need of a thread (feature 0045): where one starts, a command that ran, and the merge watch that waited for them.</summary>
internal sealed partial class ThreadEngine : IShellThreads
{
    /// <summary>The user's shells: ended before anything of a thread is removed (AC-5a).</summary>
    public required UserShells Shells { get; init; }

    public required IShellHost ShellHost { private get; init; }

    bool IShellThreads.Exists(ThreadId thread) => catalog.Find(thread) is not null;

    string IShellThreads.Shown(string folder) => HiddenCharacters.Replace(projects.DisplayPath(folder));

    ShellPlace IShellThreads.FindPlace(ThreadId thread, string? below)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return ShellPlace.Refused(ShellRefusal.ThreadNotFound);
        }

        WorkspaceRecord? workspace;
        lock (entry.Gate)
        {
            if (entry.Deleted)
            {
                return ShellPlace.Refused(ShellRefusal.ThreadEnding);
            }

            if (entry.PullRequest is { State: PullRequestStates.Removed })
            {
                return ShellPlace.Refused(ShellRefusal.FolderGone);
            }

            workspace = entry.Workspace;
        }

        if (workspace is null)
        {
            return ShellFolders.Look(paths.ScratchDirectory(entry.Id), recorded: null, below, _ => false, Files);
        }

        if (workspace.Kind == WorkspaceKind.Worktree)
        {
            string own = Path.Combine(WorktreeRoot(workspace), ".git");
            ShellPlace place = ShellFolders.Look(workspace.WorkingDirectory, recorded: null, below, path => path == own, Files);
            return place.Refusal is not null || WorktreeIntact(workspace) ? place : ShellPlace.Refused(ShellRefusal.FolderChanged);
        }

        return projects.Find(entry.ProjectId) is not ProjectRecord project ? ShellPlace.Refused(ShellRefusal.FolderGone)
            : ShellFolders.Look(
                project.Path, new FolderId(project.Device, project.Inode), below,
                path => path == Path.Combine(project.Path, ".git") && ShellFolders.Leads(path, workspace.GitDirectory, Files), Files);
    }

    async Task<RanCommand?> IShellThreads.ReadRanCommandAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return null;
        }

        // Its row says that it ended a moment before that is committed.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> calls = await store.ReadEventsAfterAsync(entry.Id, callSeq - 1, 1, [EventKinds.ToolCall], cancellationToken).ConfigureAwait(false);
        if (calls.Count == 0 || calls[0].Seq != callSeq || ReadPayload(calls[0].PayloadJson, EventJson.Default.ToolCallPayload) is not ToolCallPayload call
            || EventProjection.KindOf(call) != ToolKind.Command)
        {
            return null;
        }

        IReadOnlyList<StoredEvent> results = await store.ReadByRefAsync(entry.Id, callSeq, callSeq, EventKinds.ToolResult, cancellationToken).ConfigureAwait(false);
        if (results.Count == 0 || ReadPayload(results[^1].PayloadJson, EventJson.Default.ToolResultPayload) is not ToolResultPayload result || CommandRuns.RanIn(result) is not string below)
        {
            return null;
        }

        string? input = call.Input ?? (calls[0].BlobRef is string hash ? await blobs.ReadAsync(entry.Id, hash, cancellationToken).ConfigureAwait(false) : null);
        return new RanCommand(call.InputTruncated ? null : CommandRuns.CommandIn(input), below);
    }

    /// <summary>AC-5a: a merged pull request's worktree that was kept for a shell is looked at again.</summary>
    void IShellThreads.ShellsClosed(ThreadId thread)
    {
        if (catalog.Find(thread) is ThreadEntry entry && SetWaitsFor(entry, null))
        {
            // Waits for a round that is under way, which may have passed this thread by.
            CheckMergeSoon(entry, waitForRound: true);
        }
    }

    /// <summary>What keeps a merged pull request's worktree that can't be held: a shell of the user's while there is one, or else what a closed one left.</summary>
    private MergeWatchStatus WhatWorksIn(ThreadEntry entry) =>
        Shells.HasShell(new ThreadId(entry.Id)) ? MergeWatchStatus.WaitsForShell : MergeWatchStatus.WaitsForProgram;

    /// <summary>Shows what a merged pull request's worktree is kept for, or no longer that it is. True when that changed.</summary>
    private static bool SetWaitsFor(ThreadEntry entry, MergeWatchStatus? waits)
    {
        using (entry.Enter())
        {
            if (entry.WaitsFor == waits)
            {
                return false;
            }

            entry.WaitsFor = waits;
            if (!entry.Deleted && entry.PullRequest is not null)
            {
                Post(entry, new PullRequestChanged(ViewOf(entry)!));
            }

            return true;
        }
    }
}
