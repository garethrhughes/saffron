using System.Text.Json;
using Saffron.Core.Connections;

namespace Saffron.Engine.Testing;

/// <summary>One tool, <c>find</c>, for each connection, unless the test says otherwise.</summary>
public sealed class FakeConnectionServers : IConnectionServers
{
    public Dictionary<string, ConnectionOffer> Offers { get; } = new(StringComparer.Ordinal);

    public List<string> Asked { get; } = [];

    public int Calls { get; private set; }

    /// <summary>Thrown in place of an answer, when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>What the last question was given to end it by.</summary>
    public CancellationToken Stop { get; private set; }

    public TaskCompletionSource? Hold { get; set; }

    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        Asked.Add(string.Join(',', ids));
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

        return [.. ids.Select(id => Offers.GetValueOrDefault(id) ?? new ConnectionOffer(id, [Tool(id, "find")], null))];
    }

    public Task<ConnectionCallResult> CallAsync(string id, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult<ConnectionCallResult>(new ConnectionAnswer("sent", IsError: false, 4));
    }

    public static ConnectionTool Tool(string connection, string tool, string description = "", string schema = """{"type":"object"}""") =>
        new(connection, tool, ConnectionToolNames.For(connection, tool), description, JsonElement.Parse(schema), "definition", "version");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
