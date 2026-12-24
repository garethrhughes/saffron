using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The Connections page's side of the engine in memory (feature 0040): the changes asked of it in order, and a state that follows them as the engine's
/// would, each with a new version. <see cref="Answer"/> has the next change answered with something else, and then nothing is changed.
/// </summary>
public sealed class FakeConnectionSettings : IConnectionSettings
{
    private readonly Lock _gate = new();
    private readonly Feed<ConnectionsState> _feed;
    private readonly List<string> _calls = [];
    private readonly Queue<Func<Task<ConnectionChange>>> _answers = [];
    private ConnectionsState _state;
    private int _version;
    private int _readers;
    private int _breaks;
    private int _reads;

    public FakeConnectionSettings(ConnectionsState? state = null)
    {
        _feed = new Feed<ConnectionsState>(_gate);
        _state = state ?? Empty();
    }

    /// <summary>The user's file, which doesn't exist yet.</summary>
    public static ConnectionsState Empty() => State();

    public static ConnectionsState State(params ConnectionRow[] rows) =>
        new([new ConnectionGroup(null, "~/.saffron/connections.yml", "/home/me/.saffron/connections.yml", "v0", rows, [])], [], SecretStoreProblem.None);

    /// <summary>Whether a change that goes well is told to the page at once; false holds the state until <see cref="Publish()"/>.</summary>
    public bool Follows { get; set; } = true;

    /// <summary>What each reading gives before it fails; null where a reading goes on.</summary>
    public IReadOnlyList<Func<ConnectionsState>>? GivesThenBreaks { get; set; }

    /// <summary>Reading the state fails.</summary>
    public bool Breaks { get; set; }

    /// <summary>What was asked, in order: the change, its version and what it was for. A value is never in it.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The last value handed over.</summary>
    public SecretText? Saved { get; private set; }

    /// <summary>The definition the last switch was given for.</summary>
    public string? Definition { get; private set; }

    /// <summary>How many read the state now.</summary>
    public int Readers => Volatile.Read(ref _readers);

    /// <summary>How often somebody began to read the state.</summary>
    public int Reads => Volatile.Read(ref _reads);

    /// <summary>One of <see cref="Readers"/> has stopped reading.</summary>
    public event Action? ReaderLeft;

    public ConnectionsState Current
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public void Answer(ConnectionChange change) => Answer(() => Task.FromResult(change));

    public void Answer(Func<Task<ConnectionChange>> change)
    {
        lock (_gate)
        {
            _answers.Enqueue(change);
        }
    }

    public void Publish(ConnectionsState state)
    {
        lock (_gate)
        {
            _state = state;
            _feed.Publish(state);
        }
    }

    public void Publish() => Publish(Current);

    /// <summary>Whoever reads the state now is thrown out at once; who starts again reads it as before.</summary>
    public void Break()
    {
        lock (_gate)
        {
            _breaks = 1;
            _feed.Publish(_state);
        }
    }

    /// <summary>One connection of the user's as it is now, in place of what it was.</summary>
    public void PublishRow(ConnectionRow row) => Publish(WithRow(Current, row));

    public async IAsyncEnumerable<ConnectionsState> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        if (Breaks)
        {
            throw new InvalidOperationException("Broken.");
        }

        Interlocked.Increment(ref _readers);
        try
        {
            if (GivesThenBreaks is { } gives)
            {
                foreach (Func<ConnectionsState> state in gives)
                {
                    yield return state();
                }

                throw new InvalidOperationException("Broken.");
            }

            await foreach (ConnectionsState state in _feed.ReadAsync(() => _state, cancellationToken).ConfigureAwait(false))
            {
                if (Interlocked.Exchange(ref _breaks, 0) == 1)
                {
                    throw new InvalidOperationException("Broken.");
                }

                yield return state;
            }
        }
        finally
        {
            Interlocked.Decrement(ref _readers);
            ReaderLeft?.Invoke();
        }
    }

    public Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        ChangeAsync($"add {version} {id} {command} [{string.Join('|', arguments)}]", version, users => users with
        {
            Connections = [.. users.Connections, new ConnectionRow(ConnectionRef.User(id), command, arguments, ConnectionRunState.Starting) { CanEditCommand = true }],
        });

    public Task<ConnectionChange> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) =>
        ChangeAsync($"restart {connection.Id} {(cutOffCalls ? "cut" : "ask")}", null, users => Map(users, connection, row => row with { State = ConnectionRunState.Starting, Problem = null }));

    public Task<ConnectionChange> RemoveAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) =>
        ChangeAsync($"remove {version} {connection.Id}", version, users => users with { Connections = [.. users.Connections.Where(row => row.Ref != connection)] });

    public Task<ConnectionChange> SetToolAsync(string version, ConnectionRef connection, string tool, ConnectionSwitch choice, string? definition, CancellationToken cancellationToken)
    {
        Definition = definition;
        return ChangeAsync($"tool {version} {connection.Id} {tool} {choice}", version, users => Map(users, connection, row => row with
        {
            Tools = [.. row.Tools.Select(each => each.Tool == tool ? each with { Switch = choice } : each)],
        }));
    }

    public Task<ConnectionChange> SetCommandAsync(string version, ConnectionRef connection, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        ChangeAsync($"command {version} {connection.Id} {command} [{string.Join('|', arguments)}]", version, users => Map(users, connection, row => row with
        {
            Command = command,
            Arguments = arguments,
            State = ConnectionRunState.NotRunning,
            AllowedFolders = [],
            Values = [.. row.Values.Select(value => value.State == ConnectionValueState.Kept ? value with { State = ConnectionValueState.ForAnotherCommand } : value)],
        }));

    public Task<ConnectionChange> SetAgentAsync(string version, ConnectionRef connection, ConnectionAgentRef agent, bool given, CancellationToken cancellationToken) =>
        ChangeAsync($"agent {version} {connection.Id} {agent.Root}:{agent.Name} {(given ? "give" : "take")}", version, users => Map(users, connection, row => row with
        {
            Agents = given ? [.. row.Agents, agent] : [.. row.Agents.Where(each => each != agent)],
        }));

    public Task<ConnectionChange> AllowFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken) =>
        ChangeAsync($"allow {version} {connection.Id} {folder}", version, users => Map(users, connection, row => row with
        {
            State = ConnectionRunState.Starting,
            AllowedFolders = [.. row.AllowedFolders, .. row.FoldersToAllow.Where(each => each.Path == folder)],
            FoldersToAllow = [.. row.FoldersToAllow.Where(each => each.Path != folder)],
        }));

    public Task<ConnectionChange> TakeBackFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken) =>
        ChangeAsync($"take back {version} {connection.Id} {folder}", version, users => Map(users, connection, row => row with { AllowedFolders = [.. row.AllowedFolders.Where(each => each.Path != folder)] }));

    public Task<ConnectionChange> SaveValueAsync(string version, ConnectionRef connection, string name, SecretText value, CancellationToken cancellationToken)
    {
        Saved = value;
        return ChangeAsync($"save {version} {connection.Id} {name}", version, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Where(each => each.Name != name), new ConnectionValueRow(name, ConnectionValueState.Kept)],
        }));
    }

    public Task<ConnectionChange> UseKeptValuesAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) =>
        ChangeAsync($"use kept {version} {connection.Id}", version, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Select(value => value.State == ConnectionValueState.ForAnotherCommand ? value with { State = ConnectionValueState.Kept } : value)],
        }), writes: false);

    public Task<ConnectionChange> DeleteValueAsync(ConnectionRef connection, string name, CancellationToken cancellationToken) =>
        ChangeAsync($"delete {connection.Id} {name}", null, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Select(value => value.Name == name ? value with { State = ConnectionValueState.Missing } : value)],
        }), left => [.. left.Where(each => each.Connection != connection || each.Name != name)]);

    public Task<ConnectionChange> RemoveValueNameAsync(string version, ConnectionRef connection, string name, CancellationToken cancellationToken) =>
        ChangeAsync($"remove name {version} {connection.Id} {name}", version, users => Map(users, connection, row => row with { Values = [.. row.Values.Where(value => value.Name != name)] }));

    public Task LookAgainAsync(bool mayPrompt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls.Add($"look {(mayPrompt ? "prompt" : "quiet")}");
        }

        return Task.CompletedTask;
    }

    private static ConnectionGroup Map(ConnectionGroup users, ConnectionRef connection, Func<ConnectionRow, ConnectionRow> change) =>
        users with { Connections = [.. users.Connections.Select(row => row.Ref == connection ? change(row) : row)] };

    private static ConnectionsState WithRow(ConnectionsState state, ConnectionRow row) =>
        state with { Groups = [Map(state.Groups[0], row.Ref, _ => row), .. state.Groups.Skip(1)] };

    /// <param name="version">Null for a change that doesn't read the file.</param>
    /// <param name="writes">Whether one that reads it writes it too.</param>
    private async Task<ConnectionChange> ChangeAsync(
        string call, string? version, Func<ConnectionGroup, ConnectionGroup> change, Func<IReadOnlyList<ConnectionLeftover>, IReadOnlyList<ConnectionLeftover>>? leftovers = null, bool writes = true)
    {
        Func<Task<ConnectionChange>>? answer;
        lock (_gate)
        {
            _calls.Add(call);
            _answers.TryDequeue(out answer);
        }

        if (answer is not null)
        {
            return await answer().ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (version is not null && version != _state.Groups[0].Version)
            {
                return new ConnectionChange(ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again.");
            }

            ConnectionGroup users = change(_state.Groups[0]);
            writes &= version is not null;
            if (writes)
            {
                users = users with { Version = string.Create(CultureInfo.InvariantCulture, $"v{++_version}") };
            }

            _state = _state with { Groups = [users, .. _state.Groups.Skip(1)], Leftovers = leftovers?.Invoke(_state.Leftovers) ?? _state.Leftovers };
            if (Follows)
            {
                _feed.Publish(_state);
            }

            return ConnectionChange.Done with { Version = writes ? users.Version : null };
        }
    }
}
