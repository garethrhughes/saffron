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

    /// <summary>The project's folder is where it was when it was added, and is that folder.</summary>
    bool IsThere(string projectId);

    /// <summary>The user answered about a file, or set something for a project's connection. Raised on any thread.</summary>
    event Action? Changed;
}

/// <summary>
/// The connections that count now: the user's file, and beside it the files of the projects asked for. Every look goes through here, a turn's,
/// a start's and a call's alike, so that all of them go by the same words. A mistake in one file says nothing of another's connections.
/// </summary>
/// <param name="projects">Null: there is no project's connection.</param>
/// <param name="time">Has a follower look again now and then at what it couldn't watch, or what was moved.</param>
public sealed class ConnectionFiles(ConnectionsStore users, IProjectConnectionFiles? projects = null, TimeProvider? time = null)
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
    /// was given, or what the user accepted or set. Where something can't be watched it is called every <see cref="ConnectionsFollower.Again"/>
    /// instead, and the file is still read at each turn, start and call.
    /// </summary>
    public ConnectionsFollower Follow(Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return new ConnectionsFollower(users, projects, changed, time ?? TimeProvider.System);
    }
}

/// <summary>
/// The watches of one that follows the connections. A project's is begun when it is first asked for, and before its file is next read. A watch
/// stays with the folder it was put on and can fail to be put at all, as where the user's limit is used up, and neither is told: so each is looked
/// at again now and then.
/// </summary>
public sealed class ConnectionsFollower : IDisposable
{
    /// <summary>How long a project that was moved, or a file that can't be watched, can be otherwise unseen between two uses.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Watched> _watches = new(StringComparer.Ordinal);
    private readonly ConnectionsStore _users;
    private ConnectionsWatch? _usersWatch;
    private readonly IProjectConnectionFiles? _projects;
    private readonly Action _changed;
    private readonly ITimer _again;
    private bool _disposed;

    /// <param name="IsThere">The project's folder was there when this was begun.</param>
    private readonly record struct Watched(ConnectionsWatch? Watch, bool IsThere)
    {
        public bool IsWhole => !IsThere || Watch?.IsWhole == true;
    }

    internal ConnectionsFollower(ConnectionsStore users, IProjectConnectionFiles? projects, Action changed, TimeProvider time)
    {
        (_users, _projects, _changed) = (users, projects, changed);
        if (projects is not null)
        {
            projects.Changed += changed;
        }

        Include([]);
        _again = time.CreateTimer(_ => LookAgain(), null, Again, Again);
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
                if (_watches.GetValueOrDefault(projectId).Watch is null)
                {
                    Begin(projectId);
                }
            }
        }
    }

    /// <summary>Puts each watch anew that isn't whole, or whose project's folder went or came back, and tells: what happened meanwhile was not seen.</summary>
    private void LookAgain()
    {
        bool isUnseen = false;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_users.CanBeWatched && _usersWatch?.IsWhole != true)
            {
                isUnseen = true;
                _usersWatch?.Dispose();
                _usersWatch = _users.Watch(_changed);
            }

            foreach ((string projectId, Watched watched) in _watches.ToList())
            {
                if (!watched.IsWhole || watched.IsThere != _projects?.IsThere(projectId))
                {
                    isUnseen = true;
                    watched.Watch?.Dispose();
                    Begin(projectId);
                }
            }
        }

        if (isUnseen)
        {
            _changed();
        }
    }

    private void Begin(string projectId)
    {
        if (_projects?.FolderOf(projectId) is not string folder)
        {
            _watches.Remove(projectId);
            return;
        }

        bool isThere = _projects.IsThere(projectId);
        _watches[projectId] = new Watched(isThere ? ConnectionsWatch.Begin(folder, _changed) : null, isThere);
    }

    public void Dispose()
    {
        _again.Dispose();
        lock (_gate)
        {
            _disposed = true;
            _usersWatch?.Dispose();
            foreach (Watched watched in _watches.Values)
            {
                watched.Watch?.Dispose();
            }
        }

        if (_projects is not null)
        {
            _projects.Changed -= _changed;
        }
    }
}
