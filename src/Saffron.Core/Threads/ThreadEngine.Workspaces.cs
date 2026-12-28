using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// Project threads (feature 0004, section 4): a New worktree thread's worktree made before its thread, with a pending
/// record so a crash leaves no orphan (D-12); a My checkout thread in the project folder; the folder a turn runs in
/// and what it may not write; and the start-up tidy-up of a worktree whose thread was never written.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary><c>workspace.pending.&lt;threadId&gt;</c>: a worktree being made for a thread not yet written (section 4.1).</summary>
    public const string PendingWorkspacePrefix = "workspace.pending.";

    private const string ProjectMissingCode = "project_missing";
    private const string WorkspaceMissingCode = "workspace_missing";

    /// <summary>A worktree's <c>.git</c> file is one line with one path; anything longer is not git's.</summary>
    private const long MostLinkBytes = 8 * 1024;
    private const string WorktreesFolder = "worktrees";

    /// <summary>The worktree a workspace row names, for git.</summary>
    private static WorktreeRecord WorktreeOf(WorkspaceRecord workspace) =>
        new(workspace.ThreadId, workspace.CommonDirectory!, WorktreeRoot(workspace), workspace.Branch!, workspace.BaseCommit!) { Checkout = workspace.RepositoryRoot };

    /// <summary>The worktree's root: the working folder less the project's folder under the top level (D-14).</summary>
    internal static string WorktreeRoot(WorkspaceRecord workspace)
    {
        string root = workspace.WorkingDirectory;
        while (Path.GetFileName(root) != workspace.ThreadId && Path.GetDirectoryName(root) is string parent)
        {
            root = parent;
        }

        return Path.GetFileName(root) == workspace.ThreadId ? root : workspace.WorkingDirectory;
    }

    private ThreadLocation Location(ThreadEntry entry)
    {
        if (entry.ProjectId is null || projects.Find(entry.ProjectId) is not ProjectRecord project)
        {
            return new ThreadLocation(ThreadLocationKind.Scratchpad, ScratchpadLabel);
        }

        // The project's name, the base a repository named and the folder's path are shown in the header and the chip's tooltip: a character that draws as
        // nothing or turns the text around is drawn as U+FFFD (infosec review of the third round, L-3).
        WorkspaceRecord? workspace = entry.Workspace;
        string? baseRef = workspace?.BaseRef is { } named ? HiddenCharacters.Replace(named) : null;
        return new ThreadLocation(
            ThreadLocationKind.Project, ThreadTitles.Shown(project.Name), workspace?.Kind ?? WorkspaceKind.Checkout, workspace?.Branch, baseRef,
            HiddenCharacters.Replace(projects.DisplayPath(project.Path)));
    }

    /// <summary>Section 2.5: a My checkout thread of a project that moved or vanished cannot be sent to.</summary>
    /// <remarks>Feature 0036, AC-12: a thread whose worktree was removed after its pull request merged can be read, not sent to.</remarks>
    private SendBlock WorkspaceBlock(ThreadEntry entry) =>
        entry.PullRequest is { State: PullRequestStates.Removed } ? SendBlock.WorktreeRemoved
        : entry.Workspace is { Kind: WorkspaceKind.Checkout } && (projects.Find(entry.ProjectId) is not ProjectRecord project || !projects.IsAvailable(project))
            ? SendBlock.ProjectMissing
            : SendBlock.None;

    /// <summary>Where a turn runs, the folder policy's kind, what it may not write, and why it cannot run, if it cannot.</summary>
    /// <param name="GitDirectory">The thread's own git folder, and <paramref name="GitWorkTree"/> its root: the agent's git is pinned to them (review round 3).</param>
    /// <param name="CommonDirectory">The repository's common git folder (a worktree's main repository's), whose config commands see only in part (R-054 b, ADR 0081).</param>
    /// <param name="ReferencesElsewhere">The checkout's repository keeps its references outside its git folder: no command runs (ADR 0081, point 11).</param>
    private sealed record TurnFolder(
        string WorkingDirectory, FolderKind Kind, IReadOnlyList<string> WriteProtected, string? Problem, string? GitDirectory = null, string? GitWorkTree = null, string? CommonDirectory = null,
        bool ReferencesElsewhere = false);

    private static IEnumerable<string> GitFolders(WorkspaceRecord workspace) =>
        new[] { workspace.GitDirectory, workspace.CommonDirectory }.OfType<string>().Distinct(StringComparer.Ordinal);

    /// <summary>
    /// The worktree is the folder Saffron made, as the adapter checks it before an agent's step (infosec over feature 0037, L-1): no link
    /// on the way to it or in its place, and its <c>.git</c> names the thread's own git folder.
    /// </summary>
    private bool WorktreeIntact(WorkspaceRecord workspace) =>
        Projects.WorkspaceFolderChecks.IsFolderWithNoLinkOnTheWay(workspace.WorkingDirectory, Files)
        && Projects.WorkspaceFolderChecks.WorktreeLinkIntact(
            workspace.WorkingDirectory, [.. GitFolders(workspace)], Files,
            path => Files.ReadSmallRegularFile(path, MostLinkBytes) is byte[] text ? System.Text.Encoding.UTF8.GetString(text) : null);

    private async Task<TurnFolder> TurnFolderAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        WorkspaceRecord? workspace = entry.Workspace;
        if (workspace is null)
        {
            return new TurnFolder(paths.ScratchDirectory(entry.Id), FolderKind.Scratchpad, [], null);
        }

        List<string> protectedFolders = [.. GitFolders(workspace)];
        if (workspace.Kind == WorkspaceKind.Worktree)
        {
            string? problem = WorktreeIntact(workspace) ? null : WorkspaceMissingCode;
            return new TurnFolder(workspace.WorkingDirectory, FolderKind.Worktree, protectedFolders, problem, workspace.GitDirectory, WorktreeRoot(workspace), workspace.CommonDirectory);
        }

        if (projects.Find(entry.ProjectId) is not ProjectRecord project || !projects.IsAvailable(project))
        {
            return new TurnFolder(workspace.WorkingDirectory, FolderKind.Checkout, protectedFolders, ProjectMissingCode);
        }

        // Asked for a folder that was no usable repository too: the project may be a subfolder of one whose settings no look at the folder itself finds.
        ProbeResult probe = await git.ProbeAsync(workspace.WorkingDirectory, cancellationToken).ConfigureAwait(false);

        // Section 5.4: a hooks folder inside the tree is read again each turn, so one the user adds later is protected too.
        if (workspace.GitDirectory is not null && probe is Repository { Facts.HooksInsideTree: string hooks } repository)
        {
            // A hooks path of "." is the whole tree (review of slice 5a stream A, item 5): all of it is protected.
            protectedFolders.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(repository.Facts.TopLevel, hooks))));
        }

        return new TurnFolder(
            workspace.WorkingDirectory, FolderKind.Checkout, protectedFolders, null, workspace.GitDirectory, workspace.GitDirectory is null ? null : workspace.RepositoryRoot,
            workspace.GitDirectory is null ? null : workspace.CommonDirectory, probe is NotUsable { Code: ReferenceStorage.ElsewhereCode });
    }

    /// <summary>
    /// DQ-54: a start cancelled before its thread is written returns <see cref="ThreadStartCancelled"/>, with nothing
    /// made: a worktree git finished making is removed again.
    /// </summary>
    private async Task<StartThreadResult> StartProjectOrCancelAsync(
        ProjectSource source, string text, Placement? placement, Definitions.LoadedAgent? agent, CancellationToken cancellationToken, Definitions.LoadedWorkflow? workflow = null, CheckerChoice? checker = null)
    {
        try
        {
            return await StartProjectAsync(source, text, placement, agent, workflow, checker, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StartCancelled(logger);
            return new ThreadStartCancelled();
        }
    }

    private async Task<StartThreadResult> StartProjectAsync(
        ProjectSource source, string text, Placement? placement, Definitions.LoadedAgent? agent, Definitions.LoadedWorkflow? workflow, CheckerChoice? checker, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (projects.Find(source.ProjectId) is not ProjectRecord project || !projects.IsAvailable(project))
        {
            return new ThreadRefused(SendBlock.ProjectMissing);
        }

        if (workflow is null)
        {
            // Feature 0034, AC-2: a workflow's start did this before it was loaded.
            await projects.RefreshCommandsAsync(project, cancellationToken).ConfigureAwait(false);
        }

        RuntimeApproval approval = await settings.RecheckAsync(cancellationToken).ConfigureAwait(false);
        if (approval.Block != SendBlock.None)
        {
            return new ThreadRefused(approval.Block);
        }

        ProbeResult probe = await git.ProbeAsync(project.Path, cancellationToken).ConfigureAwait(false);
        WorkspaceKind kind = placement?.Kind ?? (probe is Repository ? WorkspaceKind.Worktree : WorkspaceKind.Checkout);
        DateTimeOffset now = time.GetUtcNow();
        string id = Guid.CreateVersion7(now).ToString("N");
        Stopwatch watch = Stopwatch.StartNew();
        if (kind == WorkspaceKind.Checkout)
        {
            RepositoryFacts? facts = (probe as Repository)?.Facts;
            WorkspaceRecord checkout = new(id, WorkspaceKind.Checkout, project.Path, facts?.TopLevel, facts?.GitDirectory, facts?.CommonDirectory, null, null, null, now);
            cancellationToken.ThrowIfCancellationRequested();
            StartThreadResult started = await CreateThreadAsync(new NewThread(source, text, approval, id, now, project.Id, checkout, [], agent, workflow, checker), () => Task.CompletedTask).ConfigureAwait(false);
            WorkspaceMade(logger, WorkspaceKind.Checkout, watch.ElapsedMilliseconds);
            return started;
        }

        if (probe is not Repository { Facts: RepositoryFacts repository })
        {
            return new ThreadRefused(SendBlock.WorktreeFailed);
        }

        SendBlock isolation = await settings.WorktreeIsolationBlockAsync(approval, cancellationToken).ConfigureAwait(false);
        if (isolation != SendBlock.None)
        {
            return new ThreadRefused(isolation);
        }

        IReadOnlyList<BaseBranch> bases = await git.ListBasesAsync(repository, cancellationToken).ConfigureAwait(false);

        // Review C: the base as listed, local or remote-tracking as chosen; git is given its full ref, never a short name.
        BaseBranch? chosen = placement?.BaseBranch is string name
            ? bases.FirstOrDefault(listed => listed.Name == name && listed.IsRemote == placement.BaseIsRemote)
            : WorktreeBranches.DefaultBase(repository, bases) is string fallback ? bases.FirstOrDefault(listed => listed.Name == fallback) : null;
        if (chosen is null)
        {
            return new ThreadRefused(SendBlock.BaseBranchGone);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await StartWorktreeAsync(new NewThread(source, text, approval, id, now, project.Id, null, [], agent, workflow, checker), project, repository, chosen, watch, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Section 4.1's order of writes: the pending record, the worktree, then the thread with its workspace and the record cleared.</summary>
    private async Task<StartThreadResult> StartWorktreeAsync(NewThread made, ProjectRecord project, RepositoryFacts repository, BaseBranch chosen, Stopwatch watch, CancellationToken cancellationToken)
    {
        string baseRef = chosen.Name;
        string fullRef = (chosen.IsRemote ? "refs/remotes/" : "refs/heads/") + chosen.Name;
        string id = made.Id;
        string path = paths.WorktreeDirectory(project.Id, id);
        string branch = WorktreeBranches.Name(TitleOf(made.Text), id);
        PrivateFiles.CreateDirectory(paths.WorktreeRoot);
        PrivateFiles.CreateDirectory(Path.GetDirectoryName(path)!);
        string pendingKey = PendingWorkspacePrefix + id;
        PendingWorkspace pending = new(project.Id, repository.CommonDirectory, path, branch);
        await store.WriteAsync(
            new WriteCommand([new SetSetting(pendingKey, JsonSerializer.Serialize(pending, EventJson.Default.PendingWorkspace), made.At)], Flush: true), CancellationToken.None).ConfigureAwait(false);

        WorktreeRecord worktree;
        try
        {
            // Not cancellable once begun: a worktree half made is worse than one made a moment too late.
            worktree = await git.AddWorktreeAsync(repository, id, path, branch, fullRef, CancellationToken.None).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            // A hook that came after the first look refuses the clean-up too: what is left is removed at a later start, by this record.
            if (!Directory.Exists(path))
            {
                await ForgetPendingWorkspaceAsync(pendingKey).ConfigureAwait(false);
            }

            WorkspaceNotMade(logger, failure.Code);
            return new ThreadRefused(failure.Code switch
            {
                "base_gone" => SendBlock.BaseBranchGone,
                WorktreeCodes.HooksReachTree => SendBlock.WorktreeHooks,
                WorktreeCodes.FiltersReachTree => SendBlock.WorktreeFilters,
                WorktreeCodes.SettingsInProject => SendBlock.WorktreeSettings,
                WorktreeCodes.ProgramLeftOut => SendBlock.WorktreeProgramLeftOut,
                _ => SendBlock.WorktreeFailed,
            })
            {
                Setting = failure.Setting,
            };
        }

        if (cancellationToken.IsCancellationRequested)
        {
            // DQ-54: cancelled while git worked. The worktree and its branch go, then the record, as when the thread could not be written.
            GitOutcome removed = await git.RemoveAsync(worktree, deleteBranch: true, CancellationToken.None).ConfigureAwait(false);
            if (removed.WorktreeRemoved)
            {
                await ForgetPendingWorkspaceAsync(pendingKey).ConfigureAwait(false);
            }

            StartCancelled(logger);
            return new ThreadStartCancelled();
        }

        string folder = repository.RelativeFolder.Length == 0 ? path : Path.Combine(path, repository.RelativeFolder);

        // D-14: the opened subfolder holds no tracked file when it is empty or ignored, so git did not make it.
        Directory.CreateDirectory(folder);
        WorkspaceRecord workspace = new(
            id, WorkspaceKind.Worktree, folder, repository.TopLevel, Path.Combine(repository.CommonDirectory, WorktreesFolder, Path.GetFileName(path)), repository.CommonDirectory,
            branch, baseRef, worktree.BaseCommit, made.At);
        StartThreadResult started = await CreateThreadAsync(
            made with { Workspace = workspace, ExtraOps = [new SetSetting(pendingKey, ValueJson: null, made.At)] },
            async () =>
            {
                // Section 4.1, step 4: the thread could not be written, so the worktree and branch made for it go, then the record.
                GitOutcome outcome = await git.RemoveAsync(worktree, deleteBranch: true, CancellationToken.None).ConfigureAwait(false);
                if (outcome.WorktreeRemoved)
                {
                    await ForgetPendingWorkspaceAsync(pendingKey).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        WorkspaceMade(logger, WorkspaceKind.Worktree, watch.ElapsedMilliseconds);
        return started;
    }

    /// <summary>
    /// Section 4.1, step 5: a pending record with no thread is a worktree and branch Saffron made a moment before the app
    /// died; both are removed, then the record. Returns how many were finished and how many failed.
    /// </summary>
    private async Task<(int Finished, int Failed)> SweepPendingWorkspacesAsync(HashSet<string> live, CancellationToken cancellationToken)
    {
        int finished = 0;
        int failed = 0;
        IReadOnlyDictionary<string, string> pending = await store.ReadSettingsAsync(PendingWorkspacePrefix, cancellationToken).ConfigureAwait(false);
        foreach ((string key, string value) in pending)
        {
            string threadId = key[PendingWorkspacePrefix.Length..];
            PendingWorkspace? record = ReadPendingWorkspace(value);
            bool done = live.Contains(threadId) || record is null
                || (await RemoveQuietlyAsync(new WorktreeRecord(threadId, record.CommonDirectory, record.Path, record.Branch, string.Empty), CancellationToken.None).ConfigureAwait(false)).WorktreeRemoved;
            if (done)
            {
                await ForgetPendingWorkspaceAsync(key).ConfigureAwait(false);
                finished++;
            }
            else
            {
                failed++;
            }
        }

        return (finished, failed);
    }

    /// <summary>Scrubbed: the record names the branch, and so words of the first message, and no thread is left whose own deletion would scrub them.</summary>
    private async Task ForgetPendingWorkspaceAsync(string key) =>
        await store.WriteAsync(new WriteCommand([new SetSetting(key, ValueJson: null, time.GetUtcNow())], Flush: true) { Scrub = true }, CancellationToken.None).ConfigureAwait(false);

    private static PendingWorkspace? ReadPendingWorkspace(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, EventJson.Default.PendingWorkspace);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Section 4.5, step 2: Remove takes the worktree and its branch; Keep only unlocks. True when nothing is left to do.</summary>
    private async Task<bool> SettleWorktreeAsync(string threadId, WorktreeRecord worktree, bool remove)
    {
        GitOutcome outcome;
        try
        {
            outcome = remove
                ? await git.RemoveAsync(worktree, deleteBranch: true, CancellationToken.None).ConfigureAwait(false)
                : await git.UnlockAsync(worktree, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is GitOperationException or IOException or UnauthorizedAccessException)
        {
            // Reviewer 4: counted as failed; a Remove stays pending for the next start, which never fails for it.
            outcome = new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, failure is GitOperationException git ? git.Code : "io_failed");
        }

        WorkspaceRemoved(logger, threadId, outcome.Code ?? "ok", outcome.WorktreeRemoved, outcome.BranchDeleted);

        // Keep is best effort: the folder stays whatever git said. Remove is done when the folder is gone.
        return !remove || outcome.WorktreeRemoved;
    }

    /// <summary>A removal for the start-up sweep: a throw is a failure, kept for the next start (reviewer 4).</summary>
    private async Task<GitOutcome> RemoveQuietlyAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        try
        {
            return await git.RemoveAsync(worktree, deleteBranch: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is GitOperationException or IOException or UnauthorizedAccessException)
        {
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, failure is GitOperationException git ? git.Code : "io_failed");
        }
    }

    [LoggerMessage(EventId = 1063, Level = LogLevel.Information, Message = "Workspace made: {Kind} in {ElapsedMilliseconds} ms")]
    private static partial void WorkspaceMade(ILogger logger, WorkspaceKind kind, long elapsedMilliseconds);

    [LoggerMessage(EventId = 1080, Level = LogLevel.Information, Message = "Thread start cancelled before the thread was written")]
    private static partial void StartCancelled(ILogger logger);

    [LoggerMessage(EventId = 1067, Level = LogLevel.Warning, Message = "Worktree not made: {Code}")]
    private static partial void WorkspaceNotMade(ILogger logger, string code);

    [LoggerMessage(EventId = 1064, Level = LogLevel.Information, Message = "Workspace removal for {DeletedThreadId}: {Code}; worktree removed {WorktreeRemoved}, branch deleted {BranchDeleted}")]
    private static partial void WorkspaceRemoved(ILogger logger, string deletedThreadId, string code, bool worktreeRemoved, bool branchDeleted);

    [LoggerMessage(EventId = 1065, Level = LogLevel.Information, Message = "Pending workspaces and deletions finished at start: {Count}, failures {Failures}")]
    private static partial void PendingFinished(ILogger logger, int count, int failures);
}
