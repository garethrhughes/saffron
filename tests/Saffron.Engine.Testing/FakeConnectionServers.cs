using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Engine.Testing;

/// <summary>One tool, <c>find</c>, for each connection, unless the test says otherwise.</summary>
public sealed class FakeConnectionServers : IConnectionServers
{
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
        Asked.Add(string.Join(',', connections.Select(connection => connection.Id)));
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

        return [.. connections.Select(connection => Offers.GetValueOrDefault(connection.Id) ?? new ConnectionOffer(connection, [Tool(connection.Id, "find")], null))];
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
                Sent.Add((connection.Id, tool, version, input.GetRawText()));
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

    public static ConnectionTool Tool(string connection, string tool, string description = "", string schema = """{"type":"object"}""") =>
        new(ConnectionRef.User(connection), tool, ConnectionToolNames.For(connection, tool), description, JsonElement.Parse(schema), "definition", "version");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
