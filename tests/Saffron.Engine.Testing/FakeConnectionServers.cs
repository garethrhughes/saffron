using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Engine.Testing;

/// <summary>One tool, <c>find</c>, for each connection, unless the test says otherwise. A project's connection is <c>project/</c> and its id here.</summary>
public sealed class FakeConnectionServers : IConnectionServers
{
    /// <summary>False stands for a system on which no server can be started.</summary>
    public bool CanRun { get; set; } = true;

    /// <summary>Where a bare command name is found.</summary>
    public Dictionary<string, string> Programs { get; } = new(StringComparer.Ordinal);

    public string? WhereIs(string command) => Programs.GetValueOrDefault(command);

    /// <summary>The programs in the usual folders under the user's home, by name.</summary>
    public Dictionary<string, string> UsualPlaces { get; } = new(StringComparer.Ordinal);

    public string? UsualPlaceOf(string command) => UsualPlaces.GetValueOrDefault(command);

    public Dictionary<string, ConnectionOffer> Offers { get; } = new(StringComparer.Ordinal);

    public List<string> Asked { get; } = [];

    /// <summary>What reached a server: only a call that was not refused at the last moment.</summary>
    public List<(string Id, string Tool, string Version, string Input)> Sent { get; } = [];

    /// <summary>What the last question before each call was sent was answered; null for one that was sent.</summary>
    public List<string?> Refusals { get; } = [];

    /// <summary>What each call is answered.</summary>
    public ConnectionCallResult Answer { get; set; } = new ConnectionAnswer("sent", IsError: false, 4);

    /// <summary>Done while a call waits for its place, before the last question.</summary>
    public Func<Task>? BeforeLastQuestion { get; set; }

    /// <summary>Done once an answered call has given its place away, before its result is returned.</summary>
    public Func<Task>? PlaceGiven { get; set; }

    /// <summary>When set, a call that was sent waits here for its answer.</summary>
    public TaskCompletionSource? HoldAnswer { get; set; }

    public TaskCompletionSource CallSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Thrown in place of an answer, when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>What the last question was given to end it by.</summary>
    public CancellationToken Stop { get; private set; }

    public TaskCompletionSource? Hold { get; set; }

    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken)
    {
        Asked.Add(string.Join(',', connections.Select(Named)));
        Stop = cancellationToken;
        if (Failure is Exception failure)
        {
            throw failure;
        }

        if (Hold is TaskCompletionSource hold)
        {
            Waiting.TrySetResult();
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return [.. connections.Select(connection => Offers.GetValueOrDefault(Named(connection)) ?? new ConnectionOffer(connection, [Tool(connection.Id, "find") with { Connection = connection }], null))];
    }

    public async Task<ConnectionCallResult> CallAsync(ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (BeforeLastQuestion is Func<Task> before)
        {
            await before().ConfigureAwait(false);
        }

        string? refused = await refusal(cancellationToken).ConfigureAwait(false);
        lock (Sent)
        {
            Refusals.Add(refused);
            if (refused is null)
            {
                Sent.Add((Named(connection), tool, version, input.GetRawText()));
            }
        }

        if (refused is not null)
        {
            return new ConnectionCallFailed(refused);
        }

        CallSent.TrySetResult();
        if (HoldAnswer is TaskCompletionSource hold)
        {
            try
            {
                await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new ConnectionCallCancelled();
            }
        }

        // As the real servers do it: the outcome, then the place, then the result.
        outcome(Answer);
        if (PlaceGiven is Func<Task> given)
        {
            await given().ConfigureAwait(false);
        }

        return Answer;
    }

    /// <summary>How each connection's server stands, as the test says.</summary>
    public Dictionary<ConnectionRef, ConnectionServerStatus> Standing { get; } = [];

    public IReadOnlyList<ConnectionServerStatus> Statuses
    {
        get
        {
            lock (Standing)
            {
                return [.. Standing.Values];
            }
        }
    }

    public event Action? Changed;

    /// <summary>What Saffron did to servers but call them, in order: <c>start</c>, <c>values</c>, <c>end</c> or <c>forget</c>, and the connection's id.</summary>
    public List<string> Done { get; } = [];

    public void Stand(ConnectionServerStatus status)
    {
        lock (Standing)
        {
            Standing[status.Definition.Ref] = status;
        }

        Changed?.Invoke();
    }

    /// <summary>Called as a server is about to be started.</summary>
    public Action<ConnectionRef>? Starting { get; set; }

    public Task<bool> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken)
    {
        Starting?.Invoke(connection);
        bool may;
        lock (Standing)
        {
            may = cutOffCalls || Standing.GetValueOrDefault(connection) is not { Calls: > 0 };
        }

        return Task.FromResult(may && Did("start", connection));
    }

    public void ValuesChanged(ConnectionRef connection)
    {
        ExcuseIf(connection, _ => true);
        Did("values", connection);
    }

    public void Excuse(ConnectionRef connection, string code)
    {
        ExcuseIf(connection, problem => problem == code);
        Changed?.Invoke();
    }

    private void ExcuseIf(ConnectionRef connection, Func<string?, bool> so)
    {
        lock (Standing)
        {
            if (Standing.GetValueOrDefault(connection) is { Stage: ConnectionServerStage.Gone } gone && so(gone.Problem))
            {
                Standing[connection] = gone with { Problem = null, Folders = [] };
            }
        }
    }

    public Task EndAsync(ConnectionRef connection, bool forget, CancellationToken cancellationToken)
    {
        lock (Standing)
        {
            // As the real one: why it ended is said until something else is.
            if (forget)
            {
                Standing.Remove(connection);
            }
            else if (Standing.TryGetValue(connection, out ConnectionServerStatus? stood) && stood.Stage != ConnectionServerStage.Gone)
            {
                Standing[connection] = stood with { Stage = ConnectionServerStage.Gone, Calls = 0, Problem = ConnectionCodes.Ended };
            }
        }

        return Task.FromResult(Did(forget ? "forget" : "end", connection));
    }

    private bool Did(string what, ConnectionRef connection)
    {
        lock (Done)
        {
            Done.Add($"{what} {Named(connection)}");
        }

        Changed?.Invoke();
        return true;
    }

    private static string Named(ConnectionRef connection) => (connection.IsUsers ? string.Empty : "project/") + connection.Id;

    public static ConnectionTool Tool(string connection, string tool, string description = "", string schema = """{"type":"object"}""") =>
        new(ConnectionRef.User(connection), tool, ConnectionToolNames.For(connection, tool), description, JsonElement.Parse(schema), "definition", "version");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
