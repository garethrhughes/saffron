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
    ILogger<ProjectService> logger)
{
    private readonly List<ProjectRecord> _projects = [];

    /// <summary>
    /// Whether a path is a regular file, not followed through a link; null where identities cannot be read, so the caller
    /// falls back to its other checks.
    /// </summary>
    /// <summary>Opens a regular file without following a link or waiting (the file view, M-2); null where identities cannot be read.</summary>
    internal Func<string, Microsoft.Win32.SafeHandles.SafeFileHandle?>? RegularFileOpener => files.IsSupported ? files.OpenRegularFile : null;

    internal Func<string, bool>? RegularFileCheck => files.IsSupported ? path => files.Read(path) is { IsRegularFile: true } : null;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ProjectRecord> stored = await store.ReadProjectsAsync(cancellationToken).ConfigureAwait(false);
        lock (catalog.Gate)
        {
            _projects.Clear();
            _projects.AddRange(stored);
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
        return new ProjectAdded(project.Id);
    }

    /// <summary>Deletes the row and the project's draft; no file, no git (O-8). Refused while it has threads.</summary>
    public async Task<RemoveProjectResult> RemoveAsync(string projectId, CancellationToken cancellationToken)
    {
        ProjectRecord? project = Find(projectId);
        if (project is null)
        {
            Removed(logger, nameof(RemoveProjectResult.NotFound));
            return RemoveProjectResult.NotFound;
        }

        if (catalog.HasProjectThreads(project.Id))
        {
            Removed(logger, nameof(RemoveProjectResult.HasThreads));
            return RemoveProjectResult.HasThreads;
        }

        DateTimeOffset now = time.GetUtcNow();
        await store.WriteAsync(new WriteCommand([new DeleteProject(project.Id), new SetDraft("project:" + project.Id, string.Empty, now)], Flush: true), cancellationToken).ConfigureAwait(false);
        lock (catalog.Gate)
        {
            _projects.Remove(project);
            catalog.Deltas.Publish(new WorkspaceDeltaBatch([new ProjectRemoved(project.Id)]));
        }

        Removed(logger, nameof(RemoveProjectResult.Removed));
        return RemoveProjectResult.Removed;
    }

    private static string Outcome(AddProjectResult result) => result switch
    {
        ProjectNotAdded refused => refused.Reason.ToString(),
        _ => "added",
    };

    private ProjectRow Row(ProjectRecord project)
    {
        IReadOnlyList<ThreadRow> threads = catalog.ProjectRows(project.Id);
        return new ProjectRow(
            project.Id, project.Name, threads, IsAvailable(project) ? ProjectAvailability.Available : ProjectAvailability.Missing, DisplayPath(project.Path), CanRemove: threads.Count == 0);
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

        if (FolderPaths.IsInside(resolved, paths.DataDirectory) || FolderPaths.IsInside(paths.DataDirectory, resolved))
        {
            return (new ProjectNotAdded(ProjectRefusal.SaffronData, null), null, null);
        }

        return (null, resolved, identity);
    }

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
    private static partial void Removed(ILogger logger, string outcome);

    [LoggerMessage(EventId = 1062, Level = LogLevel.Warning, Message = "{Count} projects missing at start")]
    private static partial void MissingAtStart(ILogger logger, int count);
}
