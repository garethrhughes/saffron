using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The messages between Saffron and one web server, over streamable http and nothing else (feature 0042, AC-4 to AC-12), in place of the library's own transport,
/// which can ask at addresses the server names, resume an answer that broke off and copy inputs into headers. Here a message is one POST to the connection's own
/// address and its answer is that POST's; nothing is listened for, asked again or followed. The library never has the keys: <see cref="WebGate"/> adds them.
/// </summary>
/// <param name="end">Told the code, once, of an answer or a wait past which the server is not to go on.</param>
/// <param name="hasKey">It is sent a value of the user's.</param>
/// <param name="access">What the user signed in to; its token is added by the gate too.</param>
/// <param name="whyNotNow">Asked before every message but a call, which its caller has just asked about: null, or the code why nothing may be sent to this address any more (AC-20).</param>
internal sealed class WebTransport(WebGate gate, bool hasKey, WebAccess access, TimeProvider time, Action<string> end, Func<CancellationToken, Task<string?>> whyNotNow) : IServerTransport, ITransport
{
    private const string Json = "application/json";
    private const string Events = "text/event-stream";
    private const string SessionHeader = "Mcp-Session-Id";
    private const string VersionHeader = "MCP-Protocol-Version";
    private const string VersionKey = "io.modelcontextprotocol/protocolVersion";

    /// <summary>
    /// The first version of the protocol that has a request's method and tool in headers, and asks for them. From it on only requests are sent over http: a server
    /// may ask for nothing, a client may not reply, and a call is given up by closing its connection.
    /// </summary>
    private const string OnlyRequests = "2026-07-28";

    private readonly HttpMessageInvoker _way = new(gate);

    // What an answer brings is taken one at a time, whichever request it came for.
    private readonly Channel<JsonRpcMessage> _messages = Channel.CreateBounded<JsonRpcMessage>(new BoundedChannelOptions(1) { SingleReader = true });
    private readonly SemaphoreSlim _requests = new(ConnectionLimits.RequestsAtOnce);
    private readonly CancellationTokenSource _stopped = new();
    private volatile string? _code;
    private volatile string? _session;
    private volatile string? _version;

    public RequestLedger Requests { get; } = new();

    public string? Code => _code;

    public string Name => "connection";

    /// <summary>The library is told of none, so that it can keep or log none.</summary>
    public string? SessionId => null;

    public ChannelReader<JsonRpcMessage> MessageReader => _messages.Reader;

    /// <summary>Contacts nothing: the first message does.</summary>
    public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default) => Task.FromResult<ITransport>(this);

    /// <summary>Sends one message, and for a request waits for its answer, which is then in <see cref="MessageReader"/>.</summary>
    /// <exception cref="WebFailure">There is none.</exception>
    public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        if (message is not JsonRpcRequest && IsOnlyRequests(_version))
        {
            return;
        }

        Requests.TakeTurn(message);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopped.Token);
        using OnceContent content = new(MessageText.Of(message));
        try
        {
            if (message is not JsonRpcRequest { Method: RequestLedger.CallMethod } && await whyNotNow(either.Token).ConfigureAwait(false) is string notNow)
            {
                throw new WebFailure(notNow);
            }

            try
            {
                await ExchangeAsync(message, content, either.Token).ConfigureAwait(false);
            }
            catch (WebFailure renewed) when (renewed.Code == ConnectionCodes.AccessRenewed && message is not JsonRpcRequest { Method: RequestLedger.CallMethod })
            {
                // It was refused unread, and it changes nothing: once more with the new access. A call never is (feature 0043, AC-19).
                using OnceContent again = new(MessageText.Of(message));
                await ExchangeAsync(message, again, either.Token).ConfigureAwait(false);
            }
        }
        catch (Exception) when (either.IsCancellationRequested)
        {
            if (content.WasBegun && !_stopped.IsCancellationRequested && message is JsonRpcRequest { Method: RequestLedger.CallMethod } given)
            {
                // The library tells of a cancel only for what was sent already, by its own count.
                LooseEnds.Forget(TellCancelledAsync(given.Id));
            }

            throw new OperationCanceledException(either.Token);
        }
        catch (Exception failure)
        {
            string code = WhyNot(failure, content.WasBegun);
            if (failure is WebFailure known && known.Code == code)
            {
                throw;
            }

            throw new WebFailure(code);
        }

        // Only a reply that was sent makes room: when one was not, the library tries another for the same request.
        if (message is JsonRpcResponse or JsonRpcError)
        {
            _requests.Release();
        }
    }

    /// <summary>From here on nothing is sent but <see cref="CloseAsync"/>'s, and what is on its way is given up.</summary>
    public Task StopAsync() => _stopped.CancelAsync();

    /// <summary>Tells the server that its session is over, if it gave one. Whatever comes of it, it is over here.</summary>
    public async Task CloseAsync()
    {
        if (_session is null)
        {
            return;
        }

        using CancellationTokenSource limit = new(ConnectionLimits.Close, time);
        if (await whyNotNow(limit.Token).ConfigureAwait(false) is null)
        {
            using HttpRequestMessage last = Request(HttpMethod.Delete, _version);
            if (access.Here() is ConnectionToken here)
            {
                last.Options.Set(WebGate.Token, here);
            }

            _session = null;
            using HttpResponseMessage response = await _way.SendAsync(last, limit.Token).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopped.CancelAsync().ConfigureAwait(false);
        _messages.Writer.TryComplete();
        _way.Dispose();
    }

    private async Task ExchangeAsync(JsonRpcMessage message, OnceContent content, CancellationToken cancellationToken)
    {
        JsonRpcRequest? asked = message as JsonRpcRequest;
        string? version = asked?.Method == RequestMethods.Initialize ? null : VersionOf(asked) ?? _version;
        Task<ConnectionToken?> taking = access.TakeAsync(cancellationToken);
        bool isHere = taking.IsCompleted;
        ConnectionToken? token = await taking.ConfigureAwait(false);
        if (!isHere && asked?.Method == RequestLedger.CallMethod)
        {
            // Its caller's last look was before the wait, and what it looked at can be another by now (AC-20). The next one finds the access here.
            throw new WebFailure(ConnectionCodes.AccessRenewed);
        }

        using HttpRequestMessage post = Request(HttpMethod.Post, version);
        post.Content = content;
        post.Headers.TryAddWithoutValidation("Accept", $"{Json}, {Events}");
        AddNames(post, message, version);
        if (token is not null)
        {
            post.Options.Set(WebGate.Token, token);
        }

        using HttpResponseMessage response = await _way.SendAsync(post, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new WebFailure(await WhyRefusedAsync(response, token, cancellationToken).ConfigureAwait(false));
        }

        if (!response.IsSuccessStatusCode)
        {
            JsonRpcError refusal = asked is not null && response.StatusCode == HttpStatusCode.BadRequest && await RefusalAsync(response, asked, cancellationToken).ConfigureAwait(false) is JsonRpcError said
                ? said : throw Refused(response, asked);
            await TakeAsync(refusal, cancellationToken).ConfigureAwait(false);
            return;
        }

        await access.WorkedAsync(token).ConfigureAwait(false);
        if (asked is null)
        {
            return;
        }

        if (asked.Method == RequestMethods.Initialize)
        {
            _session = SessionOf(response);
        }

        await foreach (JsonRpcMessage came in AnswerAsync(response, cancellationToken).ConfigureAwait(false))
        {
            if (came is not (JsonRpcResponse or JsonRpcError))
            {
                if (came is JsonRpcRequest && IsOnlyRequests(version))
                {
                    continue;
                }

                await TakeAsync(came, cancellationToken).ConfigureAwait(false);
            }
            else if (((JsonRpcMessageWithId)came).Id.Equals(asked.Id))
            {
                if (came is JsonRpcResponse { Result: JsonNode result })
                {
                    // What the older handshake settled on, or what the newer way says in each request.
                    _version = asked.Method != RequestMethods.Initialize ? version : result is JsonObject first && IsVersion(first["protocolVersion"]) ? (string?)first["protocolVersion"] : null;
                }

                await TakeAsync(came, cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        throw new WebFailure(IsEvents(response) ? ConnectionCodes.Broken : ConnectionCodes.SiteError);
    }

    private static bool IsJson(HttpResponseMessage response) => string.Equals(response.Content.Headers.ContentType?.MediaType, Json, StringComparison.OrdinalIgnoreCase);

    private static bool IsEvents(HttpResponseMessage response) => string.Equals(response.Content.Headers.ContentType?.MediaType, Events, StringComparison.OrdinalIgnoreCase);

    /// <summary>What the server sent, for the library. A request of its own waits while <see cref="ConnectionLimits.RequestsAtOnce"/> of them have no reply that was sent.</summary>
    private async Task TakeAsync(JsonRpcMessage came, CancellationToken cancellationToken)
    {
        if (Requests.Settled(came) is not JsonRpcMessage message)
        {
            return;
        }

        if (message is JsonRpcRequest)
        {
            try
            {
                await _requests.WaitAsync(cancellationToken).WaitAsync(ConnectionLimits.Replies, time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw Ended(ConnectionCodes.TooManyRequests);
            }
        }

        await _messages.Writer.WriteAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private HttpRequestMessage Request(HttpMethod method, string? version)
    {
        HttpRequestMessage request = new(method, gate.Address);
        request.Headers.TryAddWithoutValidation("User-Agent", "Saffron");
        if (_session is string session)
        {
            request.Headers.TryAddWithoutValidation(SessionHeader, session);
        }

        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation(VersionHeader, version);
        }

        return request;
    }

    /// <summary>The method and the tool's name, only for a version that wants them there. Never an input, whatever a tool's schema asks (AC-11).</summary>
    private static void AddNames(HttpRequestMessage post, JsonRpcMessage message, string? version)
    {
        if (message is not JsonRpcRequest request || !IsOnlyRequests(version))
        {
            return;
        }

        post.Headers.TryAddWithoutValidation("Mcp-Method", request.Method);
        if (request is { Method: RequestLedger.CallMethod, Params: JsonObject call } && (string?)call["name"] is string tool)
        {
            post.Headers.TryAddWithoutValidation("Mcp-Name", McpHeaderEncoder.EncodeValue(tool));
        }
    }

    private static bool IsOnlyRequests(string? version) => string.CompareOrdinal(version, OnlyRequests) >= 0;

    private static string? VersionOf(JsonRpcRequest? request) =>
        request?.Params is JsonObject parameters && parameters["_meta"] is JsonObject about && IsVersion(about[VersionKey]) ? (string?)about[VersionKey] : null;

    /// <summary>A date, or something as harmless: a server's own word for it goes back in a header.</summary>
    private static bool IsVersion([NotNullWhen(true)] JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && text.Length is > 0 and <= 32 && text.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.');

    private static string? SessionOf(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(SessionHeader, out IEnumerable<string>? values))
        {
            return null;
        }

        string session = string.Join(',', values);
        return session.Length is > 0 and <= ConnectionLimits.SessionLength && session.All(character => character is > ' ' and <= '~') ? session : throw new WebFailure(ConnectionCodes.SiteError);
    }

    // --- an answer that is one

    private async IAsyncEnumerable<JsonRpcMessage> AnswerAsync(HttpResponseMessage response, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool isEvents = IsEvents(response);
        if ((!isEvents && !IsJson(response)) || response.Content.Headers.ContentEncoding.Any(how => !string.Equals(how, "identity", StringComparison.OrdinalIgnoreCase)))
        {
            // A page for a person, or packed though nobody asked for that.
            throw new WebFailure(ConnectionCodes.SiteError);
        }

        Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        EventReader events = new(body);
        while (await NextAsync().ConfigureAwait(false) is byte[] text)
        {
            if (Read(text) is JsonRpcMessage message)
            {
                yield return message;
            }

            if (!isEvents)
            {
                yield break;
            }
        }

        async Task<byte[]?> NextAsync()
        {
            try
            {
                return isEvents ? await events.NextAsync(cancellationToken).ConfigureAwait(false) : await WholeAsync(body, cancellationToken).ConfigureAwait(false);
            }
            catch (MessageTooLargeException)
            {
                throw Ended(ConnectionCodes.MessageTooLarge);
            }
        }
    }

    private static async Task<byte[]> WholeAsync(Stream body, CancellationToken cancellationToken)
    {
        using MemoryStream whole = new();
        byte[] part = new byte[16 * 1024];
        while (await body.ReadAsync(part, cancellationToken).ConfigureAwait(false) is > 0 and int read)
        {
            if (whole.Length + read > ConnectionLimits.MessageBytes)
            {
                throw new MessageTooLargeException();
            }

            whole.Write(part, 0, read);
        }

        return whole.ToArray();
    }

    private JsonRpcMessage? Read(byte[] text)
    {
        try
        {
            return MessageText.Read(Encoding.UTF8.GetString(text is [0xEF, 0xBB, 0xBF, ..] ? text.AsSpan(3) : text));
        }
        catch (TooDeepException)
        {
            throw Ended(ConnectionCodes.MessageTooDeep);
        }
    }

    // --- an answer that is none

    /// <summary>
    /// The protocol's own error in a 400, as the answer to <paramref name="asked"/>; null when there is none. A server that couldn't read the request has no
    /// number for it, or null.
    /// </summary>
    private static async Task<JsonRpcError?> RefusalAsync(HttpResponseMessage response, JsonRpcRequest asked, CancellationToken cancellationToken)
    {
        if (!IsJson(response))
        {
            return null;
        }

        try
        {
            Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            byte[] text = await WholeAsync(body, cancellationToken).ConfigureAwait(false);
            if (JsonNode.Parse(text) is not JsonObject said || said["error"] is not JsonObject)
            {
                return null;
            }

            if (said["id"] is null)
            {
                said["id"] = MessageText.NumberOf(asked.Id);
            }

            return MessageText.Read(said.ToJsonString()) is JsonRpcError error && error.Id.Equals(asked.Id) ? error : null;
        }
        catch (Exception failure) when (failure is MessageTooLargeException or TooDeepException || ServerMessages.IsUnreadable(failure))
        {
            return null;
        }
    }

    /// <summary>
    /// What a 401 or a 403 comes to. A token that ran out is renewed here, once however many were refused with it, and whoever stops waiting for that doesn't stop it. A
    /// site that names no place to sign in may want a key of the user's instead.
    /// </summary>
    private async Task<string> WhyRefusedAsync(HttpResponseMessage response, ConnectionToken? token, CancellationToken cancellationToken)
    {
        SignInChallenge? challenge = response.Headers.TryGetValues("WWW-Authenticate", out IEnumerable<string>? ways) ? SignInChallenge.Read(ways) : null;
        string code = await access.RefusedAsync(token, response.StatusCode == HttpStatusCode.Forbidden, challenge, cancellationToken).ConfigureAwait(false);
        return hasKey && (code is ConnectionCodes.WantsKey or ConnectionCodes.WantsSignIn) ? ConnectionCodes.KeyRefused : code;
    }

    private WebFailure Refused(HttpResponseMessage response, JsonRpcRequest? asked)
    {
        HttpStatusCode status = response.StatusCode;
        if ((int)status is >= 300 and < 400)
        {
            return Ended(ConnectionCodes.Redirected);
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return new WebFailure(ConnectionCodes.TooOften);
        }

        if (status == HttpStatusCode.NotFound && _session is not null)
        {
            // The server knows the session no more. Another is another start, never this call once more.
            _session = null;
            return Ended(ConnectionCodes.Ended);
        }

        // Any other refusal of the first question is what a server that knows only the older handshake may say: the library then asks in that way.
        return new WebFailure(ConnectionCodes.SiteError, asked?.Method == RequestMethods.ServerDiscover ? HttpStatusCode.BadRequest : null);
    }

    private WebFailure Ended(string code)
    {
        _code ??= code;
        end(code);
        return new WebFailure(code);
    }

    /// <param name="wasBegun">Something of the message had left Saffron.</param>
    internal static string WhyNot(Exception failure, bool wasBegun)
    {
        if (WebFailure.In(failure) is WebFailure known && !(wasBegun && ConnectionCodes.NothingWasSent(known.Code)))
        {
            return known.Code;
        }

        return wasBegun ? ConnectionCodes.Broken
            : failure is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } ? ConnectionCodes.NotTrusted
            : ConnectionCodes.NotReached;
    }

    /// <summary>The protocol's word for a call nobody waits for any more: a server may go on with one whose connection closed.</summary>
    private async Task TellCancelledAsync(RequestId call)
    {
        using CancellationTokenSource limit = new(ConnectionLimits.Close, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _stopped.Token);
        await SendMessageAsync(new JsonRpcNotification { Method = MessageText.CancelledMethod, Params = new JsonObject { ["requestId"] = MessageText.NumberOf(call) } }, either.Token).ConfigureAwait(false);
    }
}
