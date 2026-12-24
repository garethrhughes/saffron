using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Projects;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>How a project's file is, from one read of it.</summary>
internal enum ProjectFileStatus
{
    /// <summary>There is none, it lists nothing, or the project can have no connections.</summary>
    None,

    /// <summary>It can't be read, or something in it is wrong, so it is neither used nor offered for an answer.</summary>
    HasProblem,

    /// <summary>The user has not accepted this content.</summary>
    Waiting,
    Accepted,
}

/// <summary>A project's file as one read found it. All of it, the digest too, is of the same bytes. The text is a repository's: never logged.</summary>
/// <param name="Digest">Of <paramref name="Content"/>; empty when it could not be read.</param>
/// <param name="Proposed">What the file says, with none of the user's settings; its problems have the project's id.</param>
/// <param name="Usable">The connections that count: none unless it is <see cref="ProjectFileStatus.Accepted"/>, and then with what the user set for each.</param>
internal sealed record ProjectFileRead(ProjectFileStatus Status, string Digest, ReadOnlyMemory<byte> Content, ConnectionsRead Proposed, ConnectionsRead Usable)
{
    public static ProjectFileRead None { get; } = new(ProjectFileStatus.None, string.Empty, default, ConnectionsRead.Nothing, ConnectionsRead.Nothing);

    public override string ToString() => $"{nameof(ProjectFileRead)} {Status}";
}

/// <summary>
/// The connections file a project's repository brings, <c>.saffron/connections.yml</c>, and what the user answered about it (feature 0040, AC-18 to
/// AC-25; ADR 0083, amendment 3). The file proposes a command and nothing else: which content counts, and every switch, agent and folder, is in
/// Saffron's store. It is never written, and nothing in it is looked at here but its own text. Each read is the file as it is now, once, into
/// memory. Never logs anything of it.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed class ProjectConnections(IYamlReader yaml, IThreadStore store, ProjectService projects, string? homeDirectory, TimeProvider time) : IProjectConnectionFiles
{
    // One write at a time, so that what is remembered is what the last of them left.
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Projects whose file counts for nothing from now on, whatever the store still says: their servers are being ended.</summary>
    private readonly ConcurrentDictionary<string, bool> _closed = new(StringComparer.Ordinal);
    private volatile KeptProjectConnections _kept = KeptProjectConnections.None;

    /// <summary>For tests: done after the folder was found to be right, before the file is opened, as another program could.</summary>
    internal Action? BeforeOpen { get; set; }

    public event Action? Changed;

    /// <summary>To write that the user accepted these very bytes. What the file holds by then is compared with them at each use.</summary>
    /// <param name="standing">Each connection of the content, with how it is run.</param>
    public AcceptProjectConnections Accepting(string projectId, ProjectFileRead file, IReadOnlyList<(string Id, string RunsAs)> standing) =>
        new(new AcceptedConnectionsFile(projectId, file.Digest, file.Content), standing, time.GetUtcNow());

    /// <summary>What was last accepted for the project, whatever its file holds now; null for nothing.</summary>
    public AcceptedConnectionsFile? AcceptedOf(string projectId) => _kept.Files.FirstOrDefault(file => file.ProjectId == projectId);

    /// <summary>
    /// Reads what is kept, at the engine's start: until then nothing is accepted. A connection the user took out of their own file is no projects'
    /// agent's any more, as the agents the file named went with it, and neither is one that is run in another way: that is another program.
    /// </summary>
    /// <param name="users">The user's own file. One with a mistake says nothing of what is gone.</param>
    public async Task LoadAsync(ConnectionsRead users, CancellationToken cancellationToken)
    {
        KeptProjectConnections kept = await store.ReadProjectConnectionsAsync(cancellationToken).ConfigureAwait(false);
        KeptConnectionAgent[] gone = users.Problems.Count > 0 ? [] : [.. kept.Agents.Where(given => given.Connection.IsUsers && users.Find(given.Connection)?.RunsAsDigest() != given.RunsAs)];
        _kept = kept with { Agents = [.. kept.Agents.Except(gone)] };
        if (gone.Length > 0)
        {
            try
            {
                await store.WriteAsync(new WriteCommand([.. gone.Select(given => new SetConnectionAgent(given, Given: false))], Flush: true), CancellationToken.None).ConfigureAwait(false);
            }
            catch (StoreWriteException)
            {
                // They count for nothing here, and the next start tries again.
            }
        }
    }

    public IReadOnlyList<ConnectionAgent> AgentsOf(ConnectionDefinition usersConnection)
    {
        ArgumentNullException.ThrowIfNull(usersConnection);
        string runsAs = usersConnection.RunsAsDigest();
        return [.. _kept.Agents.Where(given => given.Connection == usersConnection.Ref && given.RunsAs == runsAs).Select(given => given.Agent)];
    }

    public string? FolderOf(string projectId) => projects.Find(projectId) is ProjectRecord project ? Path.Combine(project.Path, AppIdentity.ProjectFolderName) : null;

    public bool IsThere(string projectId) => projects.Find(projectId) is ProjectRecord project && projects.IsAvailable(project);

    public async Task<ConnectionsRead> ReadAsync(string projectId, CancellationToken cancellationToken) => (await ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false)).Usable;

    /// <summary>The project's file, read once. Never throws but for <paramref name="cancellationToken"/>.</summary>
    public async Task<ProjectFileRead> ReadFileAsync(string projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);

        // The folder that was added, still where it was: not one put in its place, nor a link to another (AC-18).
        if (_closed.ContainsKey(projectId) || projects.Find(projectId) is not ProjectRecord project || !projects.IsAvailable(project))
        {
            return ProjectFileRead.None;
        }

        string folder = Path.Combine(project.Path, AppIdentity.ProjectFolderName);
        try
        {
            if (IsTheUsers(folder))
            {
                return ProjectFileRead.None;
            }

            // The folder itself, wherever the project's own is reached: one swapped for a link since is another path (AC-18).
            if (DefinitionStore.IsLink(folder) || FolderPaths.Resolved(project.Path) is not string root || Path.Combine(root, AppIdentity.ProjectFolderName) is not string real || FolderPaths.Resolved(folder) != real)
            {
                throw new DefinitionFormatException(null, $"The folder {AppIdentity.ProjectFolderName} is a symlink.");
            }

            BeforeOpen?.Invoke();
            byte[] bytes = await DefinitionStore.ReadFileAsync(Path.Combine(folder, ConnectionsFile.FileName), ConnectionsFile.MaxBytes, cancellationToken, projects.RegularFileOpener, inside: real, onlyName: true).ConfigureAwait(false);
            return projects.IsAvailable(project) && !_closed.ContainsKey(projectId) ? Read(projectId, bytes) : ProjectFileRead.None;
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return ProjectFileRead.None;
        }
        catch (DefinitionFormatException refused)
        {
            return WithProblems(projectId, string.Empty, default, ConnectionsFile.Refused(refused));
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // Whatever it was: the file is not to be used, and what reads it at each change goes on.
            return WithProblems(projectId, string.Empty, default, new ConnectionsRead([], [new ConnectionProblem(null, null, "The file could not be read.")]));
        }
    }

    /// <summary>What a content that was accepted says, for what has changed since; null when this Saffron can't read it.</summary>
    public ConnectionsRead? Parse(AcceptedConnectionsFile accepted)
    {
        try
        {
            ConnectionsRead read = ConnectionsFile.ParseProjects(yaml, DefinitionStore.Decode(accepted.Content.ToArray()));
            return read.Problems.Count == 0 ? read : null;
        }
        catch (DefinitionFormatException)
        {
            return null;
        }
    }

    private ProjectFileRead Read(string projectId, byte[] bytes)
    {
        string digest = DefinitionStore.Hash(bytes);
        ConnectionsRead read;
        try
        {
            read = ConnectionsFile.ParseProjects(yaml, DefinitionStore.Decode(bytes));
        }
        catch (DefinitionFormatException refused)
        {
            read = ConnectionsFile.Refused(refused);
        }

        if (read.Problems.Count > 0)
        {
            return WithProblems(projectId, digest, bytes, read);
        }

        ConnectionsRead proposed = read with { Version = digest, Connections = [.. read.Connections.Select(each => each with { ProjectId = projectId })] };
        KeptProjectConnections kept = _kept;
        return proposed.Connections.Count == 0 ? ProjectFileRead.None
            : kept.Files.Any(file => file.ProjectId == projectId && string.Equals(file.Digest, digest, StringComparison.Ordinal))
                ? new ProjectFileRead(ProjectFileStatus.Accepted, digest, bytes, proposed, proposed with { Connections = [.. proposed.Connections.Select(each => AsSet(each, kept))] })
                : new ProjectFileRead(ProjectFileStatus.Waiting, digest, bytes, proposed, ConnectionsRead.Nothing with { Waiting = [projectId] });
    }

    private static ProjectFileRead WithProblems(string projectId, string digest, ReadOnlyMemory<byte> content, ConnectionsRead read)
    {
        // One mistake takes the whole file out, not one connection: an answer is for all of it, and the user could not be shown this part.
        ConnectionsRead problems = new([], [.. read.Problems.Select(problem => problem with { ProjectId = projectId })]) { Version = digest };
        return new ProjectFileRead(ProjectFileStatus.HasProblem, digest, content, problems, problems);
    }

    /// <summary>The connection with what the user set for it, run in exactly this way (AC-21).</summary>
    private static ConnectionDefinition AsSet(ConnectionDefinition connection, KeptProjectConnections kept)
    {
        string runsAs = connection.RunsAsDigest();
        return connection with
        {
            Tools = kept.Switches.Where(each => each.Key.Connection == connection.Ref && each.RunsAs == runsAs).ToDictionary(each => each.Key.Tool, each => each.Choice, StringComparer.Ordinal),
            Agents = [.. kept.Agents.Where(each => each.Connection == connection.Ref && each.RunsAs == runsAs).Select(each => each.Agent)],
            ProjectFolders = [.. kept.Folders.Where(each => each.Connection == connection.Ref && each.RunsAs == runsAs).Select(each => each.Folder)],
        };
    }

    /// <summary>The folder is the user's own Saffron folder, of any channel, holds it or is in it: what is there is theirs and no project's.</summary>
    private bool IsTheUsers(string folder)
    {
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return false;
        }

        return FolderPaths.Resolved(folder) is not string real
            || AppIdentity.KnownChannels.Select(channel => Path.Combine(homeDirectory, "." + channel)).Any(users =>
                FolderPaths.Resolved(users) is not string theirs || FolderPaths.IsInside(real, theirs) || FolderPaths.IsInside(theirs, real));
    }

    /// <summary>From now on the project's file counts for nothing, until <see cref="Open"/>: no server of it starts, and no call is sent.</summary>
    public void Close(string projectId)
    {
        _closed[projectId] = true;
        Changed?.Invoke();
    }

    public void Open(string projectId)
    {
        _closed.TryRemove(projectId, out _);
        Changed?.Invoke();
    }

    /// <summary>Has <paramref name="write"/> write to the store, and then goes by what is there. When that can't be read nothing is accepted any more.</summary>
    public async Task WriteAsync(Func<Task> write)
    {
        await _one.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await write().ConfigureAwait(false);
            try
            {
                _kept = await store.ReadProjectConnectionsAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception unread)
            {
                _kept = KeptProjectConnections.None;
                throw new StoreWriteException("What was written could not be read back.", unread);
            }
        }
        finally
        {
            _one.Release();
            Changed?.Invoke();
        }
    }

    public Task WriteAsync(params WriteOp[] ops) => WriteAsync(() => store.WriteAsync(new WriteCommand([.. ops], Flush: true), CancellationToken.None).AsTask());
}
