using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>What the connections of projects are now, for whom it is the same where they come from (feature 0040, AC-20 to AC-25).</summary>
public interface IProjectConnectionFiles
{
    /// <summary>The project's connections that count: those of its file while the user has accepted exactly what it holds, each with what they set for it.</summary>
    Task<ConnectionsRead> ReadAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>The projects' agents the user gave one of their own connections to, run in exactly this way.</summary>
    IReadOnlyList<ConnectionAgent> AgentsOf(ConnectionDefinition usersConnection);

    /// <summary>The folder the project's file is in, to watch it; null for a project that is gone.</summary>
    string? FolderOf(string projectId);

    /// <summary>The user answered about a file, or set something for a project's connection. Raised on any thread.</summary>
    event Action? Changed;
}

/// <summary>
/// The connections that count now: the user's file, and beside it the files of the projects asked for. Every look goes through here, a turn's,
/// a start's and a call's alike, so that all of them go by the same words. A mistake in one file says nothing of another's connections.
/// </summary>
/// <param name="projects">Null: there is no project's connection.</param>
public sealed class ConnectionFiles(ConnectionsStore users, IProjectConnectionFiles? projects = null)
{
    /// <summary>The user's own connections first, then those of <paramref name="projectIds"/>.</summary>
    public async Task<ConnectionsRead> ReadAsync(IEnumerable<string?> projectIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        ConnectionsRead read = await users.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (projects is null)
        {
            return read;
        }

        read = read with { Connections = [.. read.Connections.Select(connection => connection with { ProjectAgents = projects.AgentsOf(connection) })] };
        foreach (string projectId in projectIds.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            ConnectionsRead project = await projects.ReadAsync(projectId, cancellationToken).ConfigureAwait(false);
            read = read with { Connections = [.. read.Connections, .. project.Connections], Problems = [.. read.Problems, .. project.Problems], Waiting = [.. read.Waiting, .. project.Waiting] };
        }

        return read;
    }

    public Task<ConnectionsRead> ReadAsync(string? projectId, CancellationToken cancellationToken) => ReadAsync([projectId], cancellationToken);

    /// <summary>
    /// Calls <paramref name="changed"/> each time the user's file may have changed, or one of the projects' that <see cref="ConnectionsFollower.Include"/>
    /// was given, or what the user accepted or set. Where something can't be watched it is still read at each turn, start and call.
    /// </summary>
    public ConnectionsFollower Follow(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return new ConnectionsFollower(users, projects, changed);
    }
}

/// <summary>The watches of one that follows the connections. A project's is begun when it is first asked for, and before its file is next read.</summary>
public sealed class ConnectionsFollower : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, IDisposable> _watches = new(StringComparer.Ordinal);
    private readonly ConnectionsStore _users;
    private IDisposable? _usersWatch;
    private readonly IProjectConnectionFiles? _projects;
    private readonly Action _changed;
    private bool _disposed;

    internal ConnectionsFollower(ConnectionsStore users, IProjectConnectionFiles? projects, Action changed)
    {
        (_users, _projects, _changed) = (users, projects, changed);
        if (projects is not null)
        {
            projects.Changed += changed;
        }

        Include([]);
    }

    /// <summary>Watches the projects' files too, and tries again what could not be watched before.</summary>
    public void Include(IEnumerable<string?> projectIds)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _usersWatch ??= _users.Watch(_changed);
            foreach (string projectId in projectIds.OfType<string>())
            {
                if (!_watches.ContainsKey(projectId) && _projects?.FolderOf(projectId) is string folder && ConnectionsWatch.Begin(folder, _changed) is IDisposable watch)
                {
                    _watches[projectId] = watch;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _usersWatch?.Dispose();
            foreach (IDisposable watch in _watches.Values)
            {
                watch.Dispose();
            }
        }

        if (_projects is not null)
        {
            _projects.Changed -= _changed;
        }
    }
}
