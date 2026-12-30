using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Projects;

/// <summary>
/// The projects in the side panel (feature 0004, sections 2.2 to 2.5; AC-1, AC-7): adding a folder with the refusals of
/// section 2.2, removing one that has no threads (O-8), and whether each is still where it was added (O-9). A project
/// is a resolved folder; nothing here reads its files beyond its identity. Paths and names are never logged.
/// </summary>
internal sealed partial class ProjectService(
    IThreadStore store, IAppPaths paths, IFileIdentityReader files, IGitTool git, ThreadCatalog catalog, string? homeDirectory, IReadOnlyList<string> runtimeFolders, TimeProvider time,
    IProjectCommandDetector detector, ILogger<ProjectService> logger)
{
    private readonly List<ProjectRecord> _projects = [];

    /// <summary>Each project's stored commands as last read (feature 0034), for the definition roots; under the catalog's lock.</summary>
    private readonly Dictionary<string, StoredProjectCommands> _commands = new(StringComparer.Ordinal);

    /// <summary>The detections adding a project began and that have not ended (feature 0034, AC-1); under the catalog's lock.</summary>
    private readonly HashSet<Task> _detections = [];

    /// <summary>Where a detection says it has ended, for tests (feature 0014).</summary>
    public Hosting.EngineSignals Signals { get; init; } = new();

    /// <summary>A folder has become a project, before any thread can run in it (feature 0039, infosec F-1).</summary>
    internal event Action? ProjectListed;

    /// <summary>Opens a regular file without following a link or waiting (the file view, M-2); null where identities cannot be read.</summary>
    internal Func<string, string, FileOpening>? RegularFileOpener => files.IsSupported ? files.OpenRegularFile : null;

    /// <summary>
    /// Whether a path is a regular file, not followed through a link; null where identities cannot be read, so the caller
    /// falls back to its other checks.
    /// </summary>
    internal Func<string, bool>? RegularFileCheck => files.IsSupported ? path => files.Read(path) is { IsRegularFile: true } : null;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ProjectRecord> stored = await store.ReadProjectsAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, StoredProjectCommands> commands = new(StringComparer.Ordinal);
        foreach (ProjectRecord project in stored)
        {
            commands[project.Id] = await store.ReadProjectCommandsAsync(project.Id, cancellationToken).ConfigureAwait(false);
        }

        lock (catalog.Gate)
        {
            _projects.Clear();
            _projects.AddRange(stored);
            _commands.Clear();
            foreach ((string id, StoredProjectCommands held) in commands)
            {
                _commands[id] = held;
            }
        }

        int missing = stored.Count(project => !IsAvailable(project));
        if (missing > 0)
        {
            MissingAtStart(logger, missing);
        }
    }

    public IReadOnlyList<ProjectRecord> All()
    {
        lock (catalog.Gate)
        {
            return [.. _projects];
        }
    }

    public ProjectRecord? Find(string? projectId)
    {
        lock (catalog.Gate)
        {
            return _projects.Find(project => project.Id == projectId);
        }
    }

    /// <summary>The folder is still there, a folder, with the identity it had when it was added (section 2.5).</summary>
    public bool IsAvailable(ProjectRecord project)
    {
        ArgumentNullException.ThrowIfNull(project);
        FileIdentity? identity = files.Read(project.Path);
        return identity is { IsDirectory: true, IsLink: false } && identity.Device == project.Device && identity.Inode == project.Inode;
    }

    /// <summary>Every project, in order, with its threads newest first; called under the catalog's lock by the snapshot.</summary>
    public IReadOnlyList<ProjectRow> Rows()
    {
        lock (catalog.Gate)
        {
            return [.. _projects.Select(Row)];
        }
    }

    /// <summary>Tells the side panel a project changed (a thread added or removed, its availability).</summary>
    public void Publish(string? projectId)
    {
        lock (catalog.Gate)
        {
            int index = _projects.FindIndex(project => project.Id == projectId);
            if (index >= 0)
            {
                catalog.Deltas.Publish(new WorkspaceDeltaBatch([new ProjectChanged(Row(_projects[index]), index)]));
            }
        }
    }

    public string DisplayPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return path;
        }

        string home = Path.TrimEndingDirectorySeparator(homeDirectory);
        return path == home ? "~" : path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    public async Task<AddProjectResult> AddAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        (AddProjectResult? refused, string? resolved, FileIdentity? identity) = Check(folder);
        if (refused is not null)
        {
            string outcome = Outcome(refused);
            Added(logger, outcome, isRepository: false);
            return refused;
        }

        ProjectRecord project;
        lock (catalog.Gate)
        {
            ProjectRecord? existing = _projects.Find(listed => listed.Path == resolved || (listed.Device == identity!.Device && listed.Inode == identity.Inode));
            if (existing is not null)
            {
                ProjectNotAdded open = new(ProjectRefusal.AlreadyOpen, existing.Id);
                Added(logger, nameof(ProjectRefusal.AlreadyOpen), isRepository: false);
                return open;
            }

            DateTimeOffset now = time.GetUtcNow();
            int position = _projects.Count == 0 ? 0 : _projects.Max(listed => listed.Position) + 1;
            project = new ProjectRecord(Guid.CreateVersion7(now).ToString("N"), resolved!, Path.GetFileName(resolved!) is { Length: > 0 } name ? name : resolved!, identity!.Device, identity.Inode, position, now);
            _projects.Add(project);
        }

        ProjectListed?.Invoke();

        try
        {
            await store.WriteAsync(new WriteCommand([new InsertProject(project)], Flush: true), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            lock (catalog.Gate)
            {
                _projects.Remove(project);
            }

            throw;
        }

        bool repository = await git.ProbeAsync(project.Path, cancellationToken).ConfigureAwait(false) is Repository;
        Added(logger, "added", repository);
        Publish(project.Id);

        // Feature 0034, AC-1: off the caller's thread, and nothing waits for it.
        DetectInBackground(project);
        return new ProjectAdded(project.Id);
    }

    /// <summary>Why the project can't be removed now, logged; null when it can.</summary>
    public RemoveProjectResult? WhyNotRemove(string projectId)
    {
        RemoveProjectResult? refused = Find(projectId) is null ? RemoveProjectResult.NotFound : catalog.HasProjectThreads(projectId) ? RemoveProjectResult.HasThreads : null;
        if (refused is RemoveProjectResult why)
        {
            Removed(logger, why);
        }

        return refused;
    }

    /// <summary>The user's choices for a project, each kept by its id: "Its choices for new threads, git hooks, pushes and pull requests" in the dialog that removes it.</summary>
    internal static readonly string[] ChoicesOfProject =
    [
        Commits.PushSwitches.MyCheckoutPrefix, Commits.PushSwitches.SettingPrefix, Commits.PushSwitches.PullRequestPrefix, Commits.PushSwitches.DraftPrefix, Commits.HooksAnswers.SettingPrefix,
    ];

    /// <summary>The settings kept by a project's id: nothing of them is the project's once it is gone (DQ-503).</summary>
    private static readonly string[] SettingsOfProject = [.. ChoicesOfProject, Commits.ReviewRuleService.SettingPrefix];

    /// <summary>Deletes the row, the project's draft and its settings; no file, no git (O-8). Refused while it has threads.</summary>
    public async Task<RemoveProjectResult> RemoveAsync(string projectId, CancellationToken cancellationToken)
    {
        if (WhyNotRemove(projectId) is RemoveProjectResult refused)
        {
            return refused;
        }

        if (Find(projectId) is not ProjectRecord project)
        {
            return RemoveProjectResult.NotFound;
        }

        DateTimeOffset now = time.GetUtcNow();
        await store.WriteAsync(new WriteCommand([new DeleteProject(project.Id), new SetDraft("project:" + project.Id, string.Empty, now), .. SettingsOfProject.Select(prefix => new SetSetting(prefix + project.Id, ValueJson: null, now))], Flush: true), cancellationToken).ConfigureAwait(false);
        lock (catalog.Gate)
        {
            _projects.Remove(project);
            _commands.Remove(project.Id);
            catalog.Deltas.Publish(new WorkspaceDeltaBatch([new ProjectRemoved(project.Id)]));
        }

        Removed(logger, RemoveProjectResult.Removed);
        return RemoveProjectResult.Removed;
    }

    /// <summary>The project's stored commands as last read (feature 0034); none for a project not read yet.</summary>
    public StoredProjectCommands StoredCommands(string projectId)
    {
        lock (catalog.Gate)
        {
            return _commands.GetValueOrDefault(projectId) ?? StoredProjectCommands.None;
        }
    }

    /// <summary>Whether a read of the project's commands is held (feature 0034): none is once the project is removed.</summary>
    public bool HoldsCommands(string projectId)
    {
        lock (catalog.Gate)
        {
            return _commands.ContainsKey(projectId);
        }
    }

    /// <summary>The project's stored commands read again from the store (feature 0034): what another writer stored is seen.</summary>
    public async Task<StoredProjectCommands> ReadCommandsAsync(string projectId, CancellationToken cancellationToken)
    {
        StoredProjectCommands read = await store.ReadProjectCommandsAsync(projectId, cancellationToken).ConfigureAwait(false);
        lock (catalog.Gate)
        {
            if (_projects.Exists(project => project.Id == projectId))
            {
                _commands[projectId] = read;
            }
        }

        return read;
    }

    /// <summary>
    /// Feature 0034, AC-2 (ADR 0074 point 4): at a thread's start, the marker files' fingerprint is compared with the stored
    /// one, and the project is detected again only when it differs. A fingerprint that cannot be taken keeps what is stored.
    /// </summary>
    public async Task<StoredProjectCommands> RefreshCommandsAsync(ProjectRecord project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        StoredProjectCommands stored = await ReadCommandsAsync(project.Id, cancellationToken).ConfigureAwait(false);
        using CancellationTokenSource look = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            // Infosec over feature 0034 (round 2, item 4): a reader stuck on the disk cannot hold a cancelled start; nor, since feature 0051, any start.
            await RefreshAsync(project, stored, look.Token).WaitAsync(StartLimit, time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Feature 0051, AC-5: the thread starts with the parts it had, and that is said.
            await look.CancelAsync().ConfigureAwait(false);
            DetectionFailed(logger, "start_limit", nameof(TimeoutException));
            await StoreKeptFromBeforeAsync(project, stored, cancellationToken).ConfigureAwait(false);
        }

        return await ReadCommandsAsync(project.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How long the look at a project's files may hold a thread's start (feature 0051, AC-5): longer than the listing of its last commit may take.</summary>
    internal static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(10);

    private async Task RefreshAsync(ProjectRecord project, StoredProjectCommands stored, CancellationToken cancellationToken)
    {
        ProjectFingerprint found;
        try
        {
            found = await detector.FingerprintAsync(project.Path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            DetectionFailed(logger, "fingerprint", failure.GetType().Name);
            await StoreKeptFromBeforeAsync(project, stored, cancellationToken).ConfigureAwait(false);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(found.Value, stored.State.Fingerprint, StringComparison.Ordinal))
        {
            if (!await DetectAndStoreAsync(project, found.DetectAsync, cancellationToken).ConfigureAwait(false))
            {
                await StoreKeptFromBeforeAsync(project, stored, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (!string.Equals(found.Look.Write(), (stored.State.Look ?? ProjectPartsLook.Whole).Write(), StringComparison.Ordinal))
        {
            // Feature 0051, AC-5: a project of one part isn't detected again for a folder that was only skipped or counted.
            await StoreLookAsync(project, found.Look, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The look failed or took too long: what was found before stands, and Settings says so.</summary>
    private Task StoreKeptFromBeforeAsync(ProjectRecord project, StoredProjectCommands stored, CancellationToken cancellationToken) =>
        StoreLookAsync(project, (stored.State.Look ?? ProjectPartsLook.Whole) with { KeptFromBefore = true }, cancellationToken);

    private async Task StoreLookAsync(ProjectRecord project, ProjectPartsLook look, CancellationToken cancellationToken)
    {
        try
        {
            await store.WriteAsync(new WriteCommand([new SetProjectPartsLook(project.Id, look)], Flush: true), cancellationToken).ConfigureAwait(false);
        }
        catch (StoreWriteException failure)
        {
            DetectionFailed(logger, "store", failure.GetType().Name);
        }
    }

    /// <summary>Completes when every detection that adding a project began has ended (feature 0034): the engine stops after them.</summary>
    public Task EndDetectionsAsync()
    {
        lock (catalog.Gate)
        {
            return Task.WhenAll([.. _detections]);
        }
    }

    private void DetectInBackground(ProjectRecord project)
    {
        Task detection = Task.Run(async () =>
        {
            try
            {
                await DetectAndStoreAsync(project, stop => detector.DetectAsync(project.Path, stop), CancellationToken.None).ConfigureAwait(false);
                await ReadCommandsAsync(project.Id, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Nothing waits on this task: whatever ended it is logged, and the project keeps no commands.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                DetectionFailed(logger, "store", failure.GetType().Name);
            }
            finally
            {
                Signals.CommandsDetected?.Invoke();
            }
        });
        lock (catalog.Gate)
        {
            _detections.Add(detection);
        }

        _ = detection.ContinueWith(
            ended =>
            {
                lock (catalog.Gate)
                {
                    _detections.Remove(ended);
                }
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>
    /// Detects the project's commands and stores them in place of its detected ones (AC-1, AC-2); agent and user rows are kept.
    /// A line that breaks <c>commands.yml</c>'s rules is dropped. A detection that fails stores nothing and is logged by its
    /// event id and the failure's type only (AC-12): never a line, a path or a file's content.
    /// </summary>
    /// <summary>False when nothing new is stored.</summary>
    private async Task<bool> DetectAndStoreAsync(ProjectRecord project, Func<CancellationToken, Task<ProjectCommandDetection>> detect, CancellationToken cancellationToken) =>
        await DetectAsync(detect, cancellationToken).ConfigureAwait(false) is { } found
        && await StoreDetectedAsync(project, found, namesInLog: true, cancellationToken).ConfigureAwait(false);

    /// <summary>What the detector finds in the project's folder; null when it failed. Stores nothing.</summary>
    internal Task<ProjectCommandDetection?> DetectAsync(ProjectRecord project, CancellationToken cancellationToken) =>
        DetectAsync(stop => detector.DetectAsync(project.Path, stop), cancellationToken);

    private async Task<ProjectCommandDetection?> DetectAsync(Func<CancellationToken, Task<ProjectCommandDetection>> detect, CancellationToken cancellationToken)
    {
        try
        {
            return await detect(cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            DetectionFailed(logger, "detect", failure.GetType().Name);
            return null;
        }
    }

    /// <summary>Puts what was found in place of what was detected before, whatever the fingerprint; false when it could not be written, and what was stored is then as it was.</summary>
    /// <param name="namesInLog">False when Settings asked: no name is logged then (D-S9).</param>
    internal async Task<bool> StoreDetectedAsync(ProjectRecord project, ProjectCommandDetection detection, bool namesInLog, CancellationToken cancellationToken)
    {
        List<ProjectCommandLine> usable = [];
        foreach (ProjectCommandLine command in detection.Commands)
        {
            if (ProjectCommandSets.IsUsable(command.Name, command.Line) && !usable.Exists(kept => kept.Name == command.Name && kept.Folder == command.Folder))
            {
                usable.Add(command);
            }
        }

        try
        {
            await store.WriteAsync(new WriteCommand([new ReplaceDetectedProjectCommands(project.Id, usable, detection.Fingerprint, time.GetUtcNow()) { Parts = detection.Parts, Look = detection.Look }], Flush: true), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (StoreWriteException failure)
        {
            DetectionFailed(logger, "store", failure.GetType().Name);
            return false;
        }

        string toolchain = ToolchainForLog(detection.Toolchain);
        string names = namesInLog ? string.Join(',', usable.Select(command => command.Name).Distinct(StringComparer.Ordinal)) : "found again";
        Detected(logger, usable.Count == 0 ? "none" : "detected", toolchain, names, detection.Commands.Count - usable.Count);
        ProjectPartsLook look = detection.Look;
        int parts = detection.Parts.Count(part => !part.PastCap);
        PartsFound(logger, parts, look.State, look.Over, look.TooDeep, look.Skipped, look.NotText, look.Members.Count + look.MoreMembers);
        return true;
    }

    /// <summary>The toolchain as the log names it: a short plain word, or "other" for anything else a detector gave.</summary>
    private static string ToolchainForLog(string? toolchain) =>
        string.IsNullOrEmpty(toolchain) ? "none"
        : toolchain.Length <= 32 && toolchain.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-' or '.' or '+') ? toolchain
        : "other";

    private static string Outcome(AddProjectResult result) => result switch
    {
        ProjectNotAdded refused => refused.Reason.ToString(),
        _ => "added",
    };

    private ProjectRow Row(ProjectRecord project)
    {
        IReadOnlyList<ThreadRow> threads = catalog.ProjectRows(project.Id);
        return new ProjectRow(
            project.Id, ThreadTitles.Shown(project.Name), threads, IsAvailable(project) ? ProjectAvailability.Available : ProjectAvailability.Missing, DisplayPath(project.Path), CanRemove: threads.Count == 0);
    }

    /// <summary>Section 2.2, steps 3 and 4: resolved, a folder, the user's, not too broad, not Saffron's data.</summary>
    private (AddProjectResult? Refused, string? Resolved, FileIdentity? Identity) Check(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || !files.IsSupported || FolderPaths.Resolved(folder) is not string resolved)
        {
            return (new ProjectNotAdded(ProjectRefusal.NotAFolder, null), null, null);
        }

        resolved = Path.TrimEndingDirectorySeparator(resolved);
        FileIdentity? identity = files.Read(resolved);
        if (identity is not { IsDirectory: true } || !Readable(resolved))
        {
            return (new ProjectNotAdded(ProjectRefusal.NotAFolder, null), null, null);
        }

        if (identity.OwnerId != files.CurrentUserId)
        {
            return (new ProjectNotAdded(ProjectRefusal.NotYours, null), null, null);
        }

        if (TooBroad(resolved))
        {
            return (new ProjectNotAdded(ProjectRefusal.TooBroad, null), null, null);
        }

        if (FolderPaths.IsInside(resolved, paths.DataDirectory) || FolderPaths.IsInside(paths.DataDirectory, resolved) || IsSaffronsInHome(resolved))
        {
            return (new ProjectNotAdded(ProjectRefusal.SaffronData, null), null, null);
        }

        return (null, resolved, identity);
    }

    /// <summary>
    /// Saffron's folder in the home folder, for any channel, or a folder in it (feature 0039, infosec F-1): agents write in a project with no
    /// approval, and what is there says which programs Saffron starts as the user, and what agents are told.
    /// </summary>
    private bool IsSaffronsInHome(string resolved) =>
        !string.IsNullOrEmpty(homeDirectory)
        && Contracts.Hosting.AppIdentity.KnownChannels.Any(channel => FolderPaths.IsInside(resolved, Path.Combine(homeDirectory, "." + channel)));

    private bool TooBroad(string resolved)
    {
        if (resolved == Path.GetPathRoot(resolved) || runtimeFolders.Any(folder => FolderPaths.IsInside(resolved, folder)))
        {
            return true;
        }

        return !string.IsNullOrEmpty(homeDirectory) && FolderPaths.Resolved(homeDirectory) is string home && resolved == Path.TrimEndingDirectorySeparator(home);
    }

    private static bool Readable(string folder)
    {
        try
        {
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 1060, Level = LogLevel.Information, Message = "Project add: {Outcome}; a repository {IsRepository}")]
    private static partial void Added(ILogger logger, string outcome, bool isRepository);

    [LoggerMessage(EventId = 1061, Level = LogLevel.Information, Message = "Project remove: {Outcome}")]
    private static partial void Removed(ILogger logger, RemoveProjectResult outcome);

    [LoggerMessage(EventId = 1062, Level = LogLevel.Warning, Message = "{Count} projects missing at start")]
    private static partial void MissingAtStart(ILogger logger, int count);

    [LoggerMessage(EventId = 1135, Level = LogLevel.Information, Message = "Project commands detection: {Outcome}; toolchain {Toolchain}; commands {Names}; {Dropped} dropped")]
    private static partial void Detected(ILogger logger, string outcome, string toolchain, string names, int dropped);

    [LoggerMessage(EventId = 1136, Level = LogLevel.Warning, Message = "Project commands detection failed at {Stage} ({Code}); the project keeps what it had")]
    private static partial void DetectionFailed(ILogger logger, string stage, string code);

    // Feature 0051, AC-25: counts and one of a closed set of words, never a folder.
    [LoggerMessage(EventId = 1142, Level = LogLevel.Information, Message = "Project parts: {Parts} (list {State}); {Over} past a cap, {TooDeep} too deep, {Skipped} skipped, {NotText} not text, {Members} not known to be covered")]
    private static partial void PartsFound(ILogger logger, int parts, PartsLookState state, int over, int tooDeep, int skipped, int notText, int members);
}
