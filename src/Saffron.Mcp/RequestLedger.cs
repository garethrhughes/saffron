using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Saffron.Mcp;

/// <summary>
/// Which requests may leave Saffron, and which answer counts, for either kind of server. A request is written once for each time it was asked for here
/// (<see cref="Expect"/>), whatever the library does: by itself it sends one again, up to ten times, when the result asks for more, and one approved call is
/// one call (ADR 0083). What it may send unasked is only what connects. A result that doesn't finish the request is no answer: the library is given an error
/// in its place.
/// </summary>
internal sealed class RequestLedger
{
    public const string ListMethod = "tools/list";
    public const string CallMethod = "tools/call";

    private const string KindKey = "resultType";
    private const string Complete = "complete";

    /// <summary>Far from the numbers the library gives its own requests, which count from 1.</summary>
    private const long FirstNumber = 1_000_000;

    private readonly ConcurrentDictionary<RequestId, OneRequest> _expected = new();
    private long _number = FirstNumber;

    /// <summary>
    /// Lets one request through, once, under the id given back. Every other one but <see cref="Connects"/> is refused before it is written.
    /// Dispose it when the request is over.
    /// </summary>
    public OneRequest Expect()
    {
        OneRequest request = new(this, new RequestId(Interlocked.Increment(ref _number)));
        _expected[request.Id] = request;
        return request;
    }

    /// <summary>Takes the one turn <paramref name="message"/> has, if it is a request that needs one. Throws when it has none, and nothing is to be written then.</summary>
    public void TakeTurn(JsonRpcMessage message)
    {
        if (message is JsonRpcRequest request && !Connects(request.Method) && !(_expected.TryGetValue(request.Id, out OneRequest? expected) && expected.Take()))
        {
            throw new NotExpectedException();
        }
    }

    /// <summary>What the library is given for <paramref name="message"/>, which came from the server; null when it is a second answer to one request, or one to a request that was not written yet.</summary>
    public JsonRpcMessage? Settled(JsonRpcMessage message)
    {
        OneRequest? asked = message is JsonRpcResponse or JsonRpcError ? _expected.GetValueOrDefault(((JsonRpcMessageWithId)message).Id) : null;
        if (asked is not null && !(asked.IsTaken && asked.TakeAnswer()))
        {
            // One that came before its request was written answers nothing; and the library takes messages side by side, so a second could count in place of the first.
            return null;
        }

        if (message is JsonRpcResponse { Result: JsonObject result } answer && !IsFinished(result))
        {
            // The library is given an error in its place, so it has nothing to ask again for.
            asked?.IsUnfinished = true;
            return new JsonRpcError { Id = answer.Id, Error = new JsonRpcErrorDetail { Code = (int)McpErrorCode.InternalError, Message = "Not finished." } };
        }

        return message;
    }

    /// <summary>What the library sends by itself to connect, and to ask whether the server is there. None of it does anything at the server.</summary>
    private static bool Connects(string method) => method is RequestMethods.Initialize or RequestMethods.ServerDiscover or RequestMethods.Ping;

    /// <summary>
    /// Whether a result says that it is complete, or says nothing of it, as older servers do. Any other word, one that is no text included, is
    /// something Saffron can't go on with. Each key of the name is looked at: one that is there twice is no way round it.
    /// </summary>
    private static bool IsFinished(JsonObject result) =>
        ServerMessages.Element(result).EnumerateObject().All(one => !one.NameEquals(KindKey) || (one.Value.ValueKind == JsonValueKind.String && one.Value.ValueEquals(Complete)));

    /// <summary>One request that may be written, once.</summary>
    internal sealed class OneRequest(RequestLedger ledger, RequestId id) : IDisposable
    {
        private int _taken;
        private int _answered;

        /// <summary>What the request must be sent with.</summary>
        public RequestId Id { get; } = id;

        /// <summary>What the server gave for it doesn't finish it.</summary>
        public volatile bool IsUnfinished;

        public bool IsTaken => Volatile.Read(ref _taken) != 0;

        public bool Take() => Interlocked.Exchange(ref _taken, 1) == 0;

        /// <summary>Whether what came for it is the first.</summary>
        public bool TakeAnswer() => Interlocked.Exchange(ref _answered, 1) == 0;

        public void Dispose() => ledger._expected.TryRemove(Id, out _);
    }
}
