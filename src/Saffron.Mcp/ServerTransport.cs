using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The lines between Saffron and one server, in place of the library's own transport, which reads as fast as a server writes, keeps every
/// reply until the server has read it, and drops a line it cannot read with no word (code review of stream A; infosec F-5). Here:
/// nothing more is read while <see cref="ConnectionLimits.RequestsAtOnce"/> replies wait to be written; half a character in a text is
/// replaced; and a line that ends the connection says why.
///
/// A request is written once for each time it was asked for here (<see cref="Expect"/>), whatever the library does: by itself it sends one
/// again, up to ten times, when the result asks for more, and one approved call is one call (ADR 0083). What it may send unasked is only
/// what connects. A result that doesn't finish the request is no answer: the library is given an error in its place.
/// </summary>
/// <param name="end">Told the code, once, of a line or a wait past which the server is not to go on.</param>
internal sealed class ServerTransport(Stream input, Stream output, TimeProvider time, Action<string> end) : IClientTransport, ITransport
{
    public const string ListMethod = "tools/list";
    public const string CallMethod = "tools/call";

    private const string CancelledMethod = "notifications/cancelled";
    private const string KindKey = "resultType";
    private const string Complete = "complete";

    /// <summary>Far from the numbers the library gives its own requests, which count from 1.</summary>
    private const long FirstNumber = 1_000_000;

    private static readonly JsonTypeInfo<JsonRpcMessage> Message = McpJsonUtilities.DefaultOptions.GetTypeInfo<JsonRpcMessage>();

    // One at a time: the library takes each as it comes, and what it has not taken is not read.
    private readonly Channel<JsonRpcMessage> _messages = Channel.CreateBounded<JsonRpcMessage>(new BoundedChannelOptions(1) { SingleReader = true, SingleWriter = true });
    private readonly SemaphoreSlim _requests = new(ConnectionLimits.RequestsAtOnce);
    private readonly SemaphoreSlim _writing = new(1);
    private readonly CancellationTokenSource _stopped = new();
    private readonly ConcurrentDictionary<RequestId, OneRequest> _expected = new();
    private long _number = FirstNumber;
    private volatile string? _code;
    private bool _inputClosed;

    /// <summary>Why this ended the connection; null when it did not.</summary>
    public string? Code => _code;

    public string Name => "connection";

    public string? SessionId => null;

    public ChannelReader<JsonRpcMessage> MessageReader => _messages.Reader;

    public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
    {
        CancellationToken stopped = _stopped.Token;
        _ = Task.Run(() => ReadAsync(stopped), CancellationToken.None);
        return Task.FromResult<ITransport>(this);
    }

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

    /// <summary>Writes one line whole, or none of it: a cancel stops the wait for its turn, not the writing.</summary>
    public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        if (message is JsonRpcRequest request && !Connects(request.Method) && !(_expected.TryGetValue(request.Id, out OneRequest? expected) && expected.Take()))
        {
            throw new NotExpectedException();
        }

        byte[] line = [.. JsonSerializer.SerializeToUtf8Bytes(message, Message), (byte)'\n'];
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_inputClosed)
            {
                throw new IOException("The server's input is closed.");
            }

            // On another thread: a server that does not read can hold the write, and must not hold the library's reading.
            await Task.Run(() => WriteAsync(line), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _writing.Release();
        }

        // Only a reply that was written makes room: when one was not, the library tries another for the same request.
        if (message is JsonRpcResponse or JsonRpcError)
        {
            _requests.Release();
        }
    }

    /// <summary>Tells the server that no more comes, which asks it to end. False when a write it does not read is in the way.</summary>
    public bool CloseInput()
    {
        if (!_writing.Wait(0))
        {
            return false;
        }

        try
        {
            _inputClosed = true;
            input.Dispose();
            return true;
        }
        catch (IOException)
        {
            // It is gone already.
            return true;
        }
        finally
        {
            _writing.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopped.CancelAsync().ConfigureAwait(false);
        _messages.Writer.TryComplete();
    }

    private async Task WriteAsync(byte[] line)
    {
        await input.WriteAsync(line, CancellationToken.None).ConfigureAwait(false);
        await input.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task ReadAsync(CancellationToken stopped)
    {
        try
        {
            using StreamReader lines = new(new CappedStream(output, ConnectionLimits.MessageBytes), Encoding.UTF8);
            while (await lines.ReadLineAsync(stopped).ConfigureAwait(false) is string line)
            {
                if (Read(line) is not JsonRpcMessage message)
                {
                    continue;
                }

                OneRequest? asked = message is JsonRpcResponse or JsonRpcError ? _expected.GetValueOrDefault(((JsonRpcMessageWithId)message).Id) : null;
                if (asked?.TakeAnswer() is false)
                {
                    // The library takes messages side by side, so a second answer could count in place of the first.
                    continue;
                }

                if (message is JsonRpcResponse { Result: JsonObject result } answer && !IsFinished(result))
                {
                    // The library is given an error in its place, so it has nothing to ask again for.
                    asked?.IsUnfinished = true;
                    message = new JsonRpcError { Id = answer.Id, Error = new JsonRpcErrorDetail { Code = (int)McpErrorCode.InternalError, Message = "Not finished." } };
                }

                if (message is JsonRpcRequest)
                {
                    await _requests.WaitAsync(stopped).WaitAsync(ConnectionLimits.Replies, time, stopped).ConfigureAwait(false);
                }

                await _messages.Writer.WriteAsync(message, stopped).ConfigureAwait(false);
            }
        }
        catch (MessageTooLargeException)
        {
            Fail(ConnectionCodes.MessageTooLarge);
        }
        catch (TooDeepException)
        {
            Fail(ConnectionCodes.MessageTooDeep);
        }
        catch (TimeoutException)
        {
            Fail(ConnectionCodes.TooManyRequests);
        }
        catch (Exception)
        {
            // The pipe broke, or the connection is over. Its text can hold nothing of use, and the end of the messages says it.
        }
        finally
        {
            _messages.Writer.TryComplete();
        }
    }

    private void Fail(string code)
    {
        _code = code;
        end(code);
    }

    /// <summary>
    /// The message on <paramref name="line"/>; null when there is none, as in a line a server prints by mistake. A cancel of the server's
    /// is passed over too: Saffron's only replies are refusals made at once, and each request read has exactly one.
    /// </summary>
    private static JsonRpcMessage? Read(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        string whole = HalfCharacters.Replaced(line);
        try
        {
            return JsonSerializer.Deserialize(whole, Message) is { } message and not JsonRpcNotification { Method: CancelledMethod } ? message : null;
        }
        catch (Exception failure) when (ServerMessages.IsUnreadable(failure))
        {
            return IsTooDeep(whole) ? throw new TooDeepException() : null;
        }
    }

    /// <summary>Whether <paramref name="line"/> is JSON whose one fault is that it is nested deeper than the library reads.</summary>
    private static bool IsTooDeep(string line)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(line), new JsonReaderOptions { MaxDepth = int.MaxValue });
        int limit = McpJsonUtilities.DefaultOptions.MaxDepth is > 0 and int set ? set : DefaultDepth;
        bool deep = false;
        try
        {
            while (reader.Read())
            {
                deep |= reader.CurrentDepth >= limit;
            }

            return deep;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>What <see cref="JsonSerializerOptions.MaxDepth"/> means by 0.</summary>
    private const int DefaultDepth = 64;

    /// <summary>What the library sends by itself to connect, and to ask whether the server is there. None of it does anything at the server.</summary>
    private static bool Connects(string method) => method is RequestMethods.Initialize or RequestMethods.ServerDiscover or RequestMethods.Ping;

    /// <summary>
    /// Whether a result says that it is complete, or says nothing of it, as older servers do. Any other word, one that is no text included, is
    /// something Saffron can't go on with. Each key of the name is looked at: one that is there twice is no way round it.
    /// </summary>
    private static bool IsFinished(JsonObject result)
    {
        try
        {
            return ServerMessages.Element(result).EnumerateObject().All(one =>
                !one.NameEquals(KindKey) || (one.Value.ValueKind == JsonValueKind.String && one.Value.ValueEquals(Complete)));
        }
        catch (Exception failure) when (ServerMessages.IsUnreadable(failure))
        {
            return false;
        }
    }

    /// <summary>One request that may be written, once.</summary>
    internal sealed class OneRequest(ServerTransport transport, RequestId id) : IDisposable
    {
        private int _taken;
        private int _answered;

        /// <summary>What the request must be sent with.</summary>
        public RequestId Id { get; } = id;

        /// <summary>What the server gave for it doesn't finish it.</summary>
        public volatile bool IsUnfinished;

        public bool Take() => Interlocked.Exchange(ref _taken, 1) == 0;

        /// <summary>Whether what came for it is the first.</summary>
        public bool TakeAnswer() => Interlocked.Exchange(ref _answered, 1) == 0;

        public void Dispose() => transport._expected.TryRemove(Id, out _);
    }

    /// <summary>A request nobody asked for, or one that was written already. Nothing was written.</summary>
    internal sealed class NotExpectedException() : Exception("A request is sent once.");

    private sealed class TooDeepException() : Exception("A message is nested past the limit.");
}
