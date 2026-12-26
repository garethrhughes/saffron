using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The Connections page's side of the engine in memory (feature 0040): the changes asked of it in order, and a state that follows them as the engine's
/// would, each with a new version. A project's group is among them, with the user's answers about its file (<see cref="IProjectConnections"/>). <see cref="Answer"/> has the next change answered with something else, and then nothing is changed.
/// </summary>
public sealed class FakeConnectionSettings : IConnectionSettings, IProjectConnections
{
    private readonly Lock _gate = new();
    private readonly Feed<ConnectionsState> _feed;
    private readonly List<string> _calls = [];
    private readonly List<string> _asked = [];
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

    /// <summary>The values handed over with a command, of every such press.</summary>
    public List<ConnectionNewValue> Given { get; } = [];

    /// <summary>The files that are there, for <see cref="ProgramLengthAsync"/>.</summary>
    public HashSet<string> Programs { get; } = new(StringComparer.Ordinal);

    /// <summary>What <see cref="ProgramLengthAsync"/> was asked about, in order.</summary>
    public IReadOnlyList<string> AskedForPrograms
    {
        get
        {
            lock (_gate)
            {
                return [.. _askedForPrograms];
            }
        }
    }

    private readonly List<string> _askedForPrograms = [];

    /// <summary>When set, <see cref="ProgramLengthAsync"/> answers once it is done.</summary>
    public Task? HoldProgramLength { get; set; }

    public async Task<int> ProgramLengthAsync(string text, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _askedForPrograms.Add(text);
        }

        if (HoldProgramLength is { } hold)
        {
            await hold.ConfigureAwait(false);
        }

        return Programs.Where(program => text.StartsWith(program, StringComparison.Ordinal) && (text.Length == program.Length || text[program.Length] is ' ' or '\t')).Select(program => program.Length).DefaultIfEmpty().Max();
    }

    private string NamesOf(IReadOnlyList<ConnectionNewValue> values)
    {
        lock (_gate)
        {
            Given.AddRange(values);
        }

        return values.Count == 0 ? string.Empty : $" given {string.Join(',', values.Select(value => value.Name))}";
    }

    public Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken) =>
        ChangeAsync($"add {version} {id} {command} [{string.Join('|', arguments)}]{NamesOf(values)}", version, users => users with
        {
            Connections =
            [
                .. users.Connections,
                new ConnectionRow(ConnectionRef.User(id), command, arguments, ConnectionRunState.Starting) { CanEditCommand = true, Values = [.. values.Select(value => new ConnectionValueRow(value.Name, ConnectionValueState.Kept))] },
            ],
        });

    public Task<ConnectionChange> AddWebAsync(string version, string id, string address, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken) =>
        ChangeAsync($"add web {version} {id} {address}{NamesOf(values)}", version, users => users with
        {
            Connections =
            [
                .. users.Connections,
                new ConnectionRow(ConnectionRef.User(id), string.Empty, [], ConnectionRunState.Starting) { Web = WebOf(address), Values = [.. values.Select(value => new ConnectionValueRow(value.Name, ConnectionValueState.Kept))] },
            ],
        });

    /// <summary>Why <see cref="CheckAddressAsync"/> refuses what it is asked; null for one it takes.</summary>
    public string? RefusedAddress { get; set; }

    /// <summary>When set, <see cref="CheckAddressAsync"/> answers once it is done.</summary>
    public Task? HoldAddress { get; set; }

    public async Task<ConnectionAddressCheck> CheckAddressAsync(string text, CancellationToken cancellationToken)
    {
        if (HoldAddress is { } hold)
        {
            await hold.ConfigureAwait(false);
        }

        return RefusedAddress is null && Uri.TryCreate(text, UriKind.Absolute, out Uri? read) && read.Scheme is ("http" or "https") ? new ConnectionAddressCheck(WebOf(text), null)
            : new ConnectionAddressCheck(null, RefusedAddress ?? "The address doesn't begin with https://.");
    }

    public Task<ConnectionChange> SetAddressAsync(string version, ConnectionRef connection, string address, CancellationToken cancellationToken) =>
        ChangeAsync($"address {version} {connection.Id} {address}", version, users => Map(users, connection, row => row with
        {
            Web = WebOf(address),
            State = ConnectionRunState.NotRunning,
            Values = [.. row.Values.Select(value => value.State == ConnectionValueState.Kept ? value with { State = SameSite(row.Web!.Address, address) ? ConnectionValueState.ForAnotherCommand : ConnectionValueState.ForAnotherPlace, EnteredFor = row.Web.Address } : value)],
        }), project: connection.ProjectId);

    private static bool SameSite(string one, string other) => new Uri(one).GetLeftPart(UriPartial.Authority) == new Uri(other).GetLeftPart(UriPartial.Authority);

    public static ConnectionWebRow WebOf(string address) => new(address, new Uri(address).Host) { IsEncrypted = address.StartsWith("https:", StringComparison.Ordinal), IsThisComputer = new Uri(address).IsLoopback, ReadableHost = new Uri(address).Host.Contains("xn--", StringComparison.Ordinal) ? "orch\u0430rd.example.com" : null };

    public Task<ConnectionChange> RestartAsync(string version, ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) =>
        ChangeAsync($"restart {version} {connection.Id} {(cutOffCalls ? "cut" : "ask")}", version, users => Map(users, connection, row => row with { State = ConnectionRunState.Starting, Problem = null }), writes: false, project: connection.ProjectId);

    public Task<ConnectionChange> RemoveAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) =>
        ChangeAsync($"remove {version} {connection.Id}", version, users => users with { Connections = [.. users.Connections.Where(row => row.Ref != connection)] });

    public Task<ConnectionChange> SetToolAsync(string version, ConnectionRef connection, string tool, ConnectionSwitch choice, string? definition, CancellationToken cancellationToken)
    {
        Definition = definition;
        return ChangeAsync($"tool {version} {connection.Id} {tool} {choice}", version, users => Map(users, connection, row => row with
        {
            Tools = [.. row.Tools.Select(each => each.Tool == tool ? each with { Switch = choice } : each)],
        }), project: connection.ProjectId);
    }

    public Task<ConnectionChange> SetCommandAsync(string version, ConnectionRef connection, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken) =>
        ChangeAsync(
            $"command {version} {connection.Id} {command} [{string.Join('|', arguments)}]{NamesOf(values)}", version,
            users => Map(users, connection, row => Replaced(row, command, arguments, values.Select(value => value.Name))), project: connection.ProjectId);

    public Task<ConnectionChange> MoveSettingsAsync(string version, ConnectionRef connection, IReadOnlyList<ConnectionSettingPlace> settings, CancellationToken cancellationToken) =>
        ChangeAsync($"move {version} {connection.Id} {string.Join(',', settings.Select(setting => $"{setting.Argument}:{setting.Name}"))}", version, users => Map(users, connection, row =>
        {
            CommandSetting[] found = [.. CommandSettings.In(row.Command, row.Arguments).Where(each => settings.Contains(new ConnectionSettingPlace(each.Place, each.Name)))];
            return Replaced(row, row.Command, CommandSettings.Without(row.Arguments, found), found.Select(setting => setting.Name));
        }), project: connection.ProjectId);

    private static ConnectionRow Replaced(ConnectionRow row, string command, IReadOnlyList<string> arguments, IEnumerable<string> given) => row with
    {
        Command = command,
        Arguments = arguments,
        State = ConnectionRunState.NotRunning,
        MissingProgram = null,
        AllowedFolders = [],
        Values =
        [
            .. row.Values.Select(value => value.State == ConnectionValueState.Kept ? value with { State = ConnectionValueState.ForAnotherCommand } : value),
            .. given.Select(name => new ConnectionValueRow(name, ConnectionValueState.Kept)),
        ],
    };

    public Task<ConnectionChange> SetAgentAsync(string version, ConnectionRef connection, ConnectionAgentRef agent, bool given, CancellationToken cancellationToken) =>
        ChangeAsync($"agent {version} {connection.Id} {agent.Root}:{agent.Name} {(given ? "give" : "take")}", version, users => Map(users, connection, row => row with
        {
            Agents = given ? [.. row.Agents, agent] : [.. row.Agents.Where(each => each != agent)],
        }), project: connection.ProjectId);

    public Task<ConnectionChange> AllowFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken) =>
        ChangeAsync($"allow {version} {connection.Id} {folder}", version, users => Map(users, connection, row => row with
        {
            State = ConnectionRunState.Starting,
            AllowedFolders = [.. row.AllowedFolders, .. row.FoldersToAllow.Where(each => each.Path == folder)],
            FoldersToAllow = [.. row.FoldersToAllow.Where(each => each.Path != folder)],
        }), project: connection.ProjectId);

    public Task<ConnectionChange> TakeBackFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken) =>
        ChangeAsync($"take back {version} {connection.Id} {folder}", version, users => Map(users, connection, row => row with { AllowedFolders = [.. row.AllowedFolders.Where(each => each.Path != folder)] }), project: connection.ProjectId);

    public Task<ConnectionChange> SaveValueAsync(string version, ConnectionRef connection, string name, SecretText value, CancellationToken cancellationToken)
    {
        Saved = value;
        return ChangeAsync($"save {version} {connection.Id} {name}", version, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Where(each => each.Name != name), new ConnectionValueRow(name, ConnectionValueState.Kept)],
        }), project: connection.ProjectId);
    }

    public Task<ConnectionChange> UseKeptValuesAsync(string version, ConnectionRef connection, CancellationToken cancellationToken) =>
        ChangeAsync($"use kept {version} {connection.Id}", version, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Select(value => value.State == ConnectionValueState.ForAnotherCommand ? value with { State = ConnectionValueState.Kept } : value)],
        }), writes: false, project: connection.ProjectId);

    public Task<ConnectionChange> DeleteValueAsync(ConnectionRef connection, string name, CancellationToken cancellationToken) =>
        ChangeAsync($"delete {connection.Id} {name}", null, users => Map(users, connection, row => row with
        {
            Values = [.. row.Values.Select(value => value.Name == name ? value with { State = ConnectionValueState.Missing } : value)],
        }), left => [.. left.Where(each => each.Connection != connection || each.Name != name)], project: connection.ProjectId);

    public Task<ConnectionChange> RemoveValueNameAsync(string version, ConnectionRef connection, string name, CancellationToken cancellationToken) =>
        ChangeAsync($"remove name {version} {connection.Id} {name}", version, users => Map(users, connection, row => row with { Values = [.. row.Values.Where(value => value.Name != name)] }), project: connection.ProjectId);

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
        state with { Groups = [.. state.Groups.Select(group => Map(group, row.Ref, _ => row))] };

    // --- a project's file

    /// <summary>What an accepted file lists: what the page is shown once the question is answered.</summary>
    public IReadOnlyList<ConnectionRow> Accepts { get; set; } = [];

    /// <summary>What git was asked of, in order: a project and the question's digest.</summary>
    public IReadOnlyList<string> AskedOfGit
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    /// <summary>What git says of the last commit. Whoever asks waits for it.</summary>
    public Func<string, string, Task<LastCommitAnswer>> LastCommit { get; set; } = (_, digest) => Task.FromResult(new LastCommitAnswer(digest, CommittedContent.Unknown));

    /// <summary>A project's group, as its file stands. Its version is its digest.</summary>
    public static ConnectionGroup ProjectGroup(ProjectConnectionsFile file, string digest = "d1", string id = "p1", string name = "website", params ConnectionRow[] rows) =>
        new(id, $"~/code/{name}/.saffron/connections.yml", $"/home/me/code/{name}/.saffron/connections.yml", digest, rows, []) { ProjectName = name, File = file };

    public static ConnectionsState WithProject(ConnectionsState state, ConnectionGroup group) => state with
    {
        Groups = [.. state.Groups.Where(each => each.ProjectId != group.ProjectId), group],
        Projects = [.. state.Projects.Where(each => each.Id != group.ProjectId), new ConnectionProject(group.ProjectId!, group.ProjectName!)],
    };

    public Task<ConnectionChange> AcceptAsync(string projectId, string digest, CancellationToken cancellationToken) =>
        ChangeAsync($"accept {projectId} {digest}", digest, group => group with { Connections = Accepts, File = new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true } }, writes: false, project: projectId);

    public Task<LastCommitAnswer> LastCommitAsync(string projectId, string digest, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _asked.Add($"{projectId} {digest}");
        }

        return LastCommit(projectId, digest);
    }

    public Task<ConnectionChange> StopUsingAsync(string projectId, bool deleteValues, CancellationToken cancellationToken) =>
        ChangeAsync($"stop using {projectId} {(deleteValues ? "delete" : "keep")}", null, group => group with { Connections = [], File = new ProjectConnectionsFile(ProjectFileState.Gone) }, project: projectId);

    /// <param name="version">Null for a change that doesn't read the file.</param>
    /// <param name="writes">Whether one that reads it writes it too. A project's file is never written.</param>
    /// <param name="project">Whose file it is; null for the user's own.</param>
    private async Task<ConnectionChange> ChangeAsync(
        string call, string? version, Func<ConnectionGroup, ConnectionGroup> change, Func<IReadOnlyList<ConnectionLeftover>, IReadOnlyList<ConnectionLeftover>>? leftovers = null, bool writes = true, string? project = null)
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
            ConnectionGroup? file = _state.Groups.FirstOrDefault(group => group.ProjectId == project);
            if (file is null && leftovers is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            if (version is not null && version != file?.Version)
            {
                return new ConnectionChange(ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again.");
            }

            ConnectionGroup? users = file is null ? null : change(file);
            writes &= version is not null && project is null;
            if (writes && users is not null)
            {
                users = users with { Version = string.Create(CultureInfo.InvariantCulture, $"v{++_version}") };
            }

            _state = _state with { Groups = [.. _state.Groups.Select(group => ReferenceEquals(group, file) ? users! : group)], Leftovers = leftovers?.Invoke(_state.Leftovers) ?? _state.Leftovers };
            if (Follows)
            {
                _feed.Publish(_state);
            }

            return ConnectionChange.Done with { Version = writes ? users?.Version : null };
        }
    }
}
