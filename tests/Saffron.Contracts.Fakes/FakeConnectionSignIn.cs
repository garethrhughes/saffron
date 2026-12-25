using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The sign-in to web servers in memory (feature 0043): what was asked, in order, and the state of <see cref="FakeConnectionSettings"/> following it as the engine's
/// would, up to where the user is in their browser. The test ends that with <see cref="End"/>. It contacts nobody and opens nothing.
/// </summary>
public sealed class FakeConnectionSignIn(FakeConnectionSettings settings) : IConnectionSignIn
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly Queue<ConnectionChange> _answers = [];
    private readonly HashSet<ConnectionRef> _withClientId = [];

    /// <summary>What the next sign-in asks the user; null leaves it reading.</summary>
    public ConnectionSignInQuestion? Next { get; set; } = SignInRows.Question;

    /// <summary>What was asked, in order. A client id is never in it: see <see cref="ClientId"/>.</summary>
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

    /// <summary>The last client id given.</summary>
    public string? ClientId { get; private set; }

    /// <summary>Set, Cancel comes too late: it says so, and the row is this one.</summary>
    public ConnectionSignInRow? KeptBeforeCancel { get; set; }

    /// <summary>The next request is answered with this, and nothing changes.</summary>
    public void Answer(ConnectionChange change)
    {
        lock (_gate)
        {
            _answers.Enqueue(change);
        }
    }

    /// <summary>The sign-in under way ends and the row is as given.</summary>
    public void End(ConnectionRef connection, ConnectionSignInRow row) => Change(connection, _ => row);

    public Task<ConnectionChange> StartAsync(ConnectionRef connection, CancellationToken cancellationToken) =>
        Did($"start {connection.Id}", () =>
        {
            if (RowOf(connection) is not { } row)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            if (row.WhyNot is not null || row.State == ConnectionSignInState.NotAskedFor)
            {
                return NotAccepted(row.WhyNot ?? "The site didn't ask for a sign-in.");
            }

            if (settings.Current.Groups.SelectMany(group => group.Connections).Any(each => each.SignIn?.Attempt is not null))
            {
                return new ConnectionChange(ConnectionChangeOutcome.SignInRunning, "Another sign-in is under way.");
            }

            return Change(connection, now => now with
            {
                Problem = null,
                ProblemCode = null,
                Attempt = new ConnectionSignInAttempt(Next is null ? ConnectionSignInStep.Reading : ConnectionSignInStep.Asking, Next),
            });
        });

    public Task<ConnectionChange> OpenBrowserAsync(ConnectionRef connection, string question, CancellationToken cancellationToken) =>
        Did($"open {connection.Id} {question}", () => Asked(connection, question) switch
        {
            null => new ConnectionChange(ConnectionChangeOutcome.Gone),
            { WantsClientId: true } => NotAccepted("The sign-in service wants a client id."),
            _ => Change(connection, row => row with { Attempt = row.Attempt! with { Step = ConnectionSignInStep.Waiting } }),
        });

    public Task<ConnectionChange> CancelAsync(ConnectionRef connection, CancellationToken cancellationToken) =>
        Did($"cancel {connection.Id}", () =>
        {
            if (RowOf(connection)?.Attempt is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            if (KeptBeforeCancel is ConnectionSignInRow kept)
            {
                Change(connection, _ => kept);
                return NotAccepted("The access was kept already, so you are signed in. Sign out to end that.");
            }

            return Change(connection, row => row with { Attempt = null });
        });

    public Task<ConnectionChange> SetClientIdAsync(ConnectionRef connection, string question, string clientId, CancellationToken cancellationToken) =>
        Did($"client id {connection.Id} {question}", () =>
        {
            string id = clientId.Trim();
            if (id.Length > ConnectionSignInQuestion.MostClientIdCharacters || id.Any(character => character is < ' ' or > '~'))
            {
                return NotAccepted("A client id has at most 512 characters, and none that can't be seen or is outside ASCII.");
            }

            if (Asked(connection, question) is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            ClientId = id;
            bool isGiven = id.Length > 0;
            _ = isGiven ? _withClientId.Add(connection) : _withClientId.Remove(connection);
            return Change(connection, row => row with
            {
                Attempt = row.Attempt! with { Question = row.Attempt.Question! with { WantsClientId = !isGiven && Next?.WantsClientId == true, ClientId = isGiven ? ConnectionClientIdUse.Used : ConnectionClientIdUse.None } },
            });
        });

    public Task<ConnectionChange> SignOutAsync(ConnectionRef connection, CancellationToken cancellationToken) =>
        Did($"sign out {connection.Id}", () =>
        {
            ConnectionsState state = settings.Current;
            if (state.SignInsLeft.FirstOrDefault(left => left.Connection == connection) is ConnectionSignInLeft gone)
            {
                if (!gone.IsKept)
                {
                    // Only the notice is left, which stays until Saffron closes.
                    return new ConnectionChange(ConnectionChangeOutcome.Gone);
                }

                settings.Publish(state with { SignInsLeft = [.. state.SignInsLeft.Where(left => left.Connection != connection)] });
                return ConnectionChange.Done;
            }

            // A sign-in that goes on ends, also when there is nothing to sign out of.
            Change(connection, row => row with { Attempt = null });
            return RowOf(connection)?.State is ConnectionSignInState.SignedIn or ConnectionSignInState.Again || _withClientId.Contains(connection)
                ? Change(connection, _ => new ConnectionSignInRow(ConnectionSignInState.Needed) { CanStart = true }) : new ConnectionChange(ConnectionChangeOutcome.Gone);
        });

    private Task<ConnectionChange> Did(string call, Func<ConnectionChange> change)
    {
        lock (_gate)
        {
            _calls.Add(call);
            if (_answers.TryDequeue(out ConnectionChange? answer))
            {
                return Task.FromResult(answer);
            }
        }

        return Task.FromResult(change());
    }

    private ConnectionSignInRow? RowOf(ConnectionRef connection) => settings.Current.Groups.SelectMany(group => group.Connections).FirstOrDefault(row => row.Ref == connection)?.SignIn;

    private ConnectionSignInQuestion? Asked(ConnectionRef connection, string question) =>
        RowOf(connection)?.Attempt is { Step: ConnectionSignInStep.Asking, Question: { } asked } && asked.Id == question ? asked : null;

    private static ConnectionChange NotAccepted(string reason) => new(ConnectionChangeOutcome.NotAccepted, reason);

    private ConnectionChange Change(ConnectionRef connection, Func<ConnectionSignInRow, ConnectionSignInRow> change)
    {
        if (RowOf(connection) is not { } now)
        {
            return new ConnectionChange(ConnectionChangeOutcome.Gone);
        }

        ConnectionsState state = settings.Current;
        settings.Publish(state with
        {
            Groups = [.. state.Groups.Select(group => group with { Connections = [.. group.Connections.Select(row => row.Ref == connection ? row with { SignIn = change(now) } : row)] })],
        });
        return ConnectionChange.Done;
    }
}
