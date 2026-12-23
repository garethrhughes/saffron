using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Saffron.Bridge;
using Saffron.Bridge.Protocol.Mcp;

namespace Saffron.Bridge.Tests.Support;

/// <summary>
/// Plays the runtime's MCP client against an in-process <see cref="McpServer"/>: lines go in on one pipe, the server's
/// lines come back on another. Every wait has a timeout, so a hang fails the test instead of stalling the run.
/// </summary>
internal sealed class McpSession : IAsyncDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Pipe _input = new();
    private readonly Pipe _output = new();
    private readonly StreamReader _reader;
    private readonly Stream _inputWriter;

    public McpSession(IHubLink hub, TimeSpan? progressInterval = null)
    {
        Error = new StringWriter();
        Server = new McpServer(hub, _output.Writer.AsStream(), Error, new McpServerOptions(progressInterval ?? TimeSpan.FromMinutes(1)));
        _inputWriter = _input.Writer.AsStream();
        _reader = new StreamReader(_output.Reader.AsStream(), Encoding.UTF8);
        Running = Server.RunAsync(_input.Reader.AsStream(), CancellationToken.None);
    }

    public McpServer Server { get; }

    public StringWriter Error { get; }

    public Task Running { get; }

    public async Task SendAsync(string line)
    {
        await _inputWriter.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
        await _inputWriter.FlushAsync();
    }

    /// <summary>The server's next line, parsed. Fails after <see cref="Patience"/>.</summary>
    public async Task<JsonObject> ReceiveAsync()
    {
        using CancellationTokenSource timeout = new(Patience);
        string? line = await _reader.ReadLineAsync(timeout.Token);
        return JsonNode.Parse(line ?? throw new EndOfStreamException("The server closed its output."))!.AsObject();
    }

    /// <summary>True when the server writes nothing within <paramref name="within"/>.</summary>
    public async Task<bool> StaysQuietAsync(TimeSpan within)
    {
        using CancellationTokenSource timeout = new(within);
        try
        {
            await _reader.ReadLineAsync(timeout.Token);
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    public async Task CloseInputAsync()
    {
        await _input.Writer.CompleteAsync();
        await Running.WaitAsync(Patience);
    }

    public async ValueTask DisposeAsync()
    {
        await _input.Writer.CompleteAsync();
        try
        {
            await Running.WaitAsync(Patience);
        }
        finally
        {
            _reader.Dispose();
            Server.Dispose();
        }
    }

    /// <param name="idJson">The request id as JSON: <c>1</c> or <c>"probe"</c>.</param>
    public static string Request(string idJson, string method, string paramsJson = "{}") =>
        $$"""{"jsonrpc":"2.0","id":{{idJson}},"method":"{{method}}","params":{{paramsJson}}}""";

    public static string Notification(string method, string paramsJson = "{}") =>
        $$"""{"jsonrpc":"2.0","method":"{{method}}","params":{{paramsJson}}}""";

    /// <summary>A <c>tools/call</c> of <c>run</c> as CLI 2.1.334 sends it (C-3): the tool-use id and the progress token in <c>_meta</c>.</summary>
    public static string RunCall(string idJson, string argumentsJson, string toolUseId, int progressToken) =>
        Request(idJson, "tools/call", $$$"""{"name":"run","arguments":{{{argumentsJson}}},"_meta":{"claudecode/toolUseId":"{{{toolUseId}}}","progressToken":{{{progressToken}}}}}""");

    public static string ApproveCall(string idJson, string argumentsJson, int? progressToken = null)
    {
        string meta = progressToken is int token ? $$""","_meta":{"progressToken":{{token}}}""" : string.Empty;
        return Request(idJson, "tools/call", $$"""{"name":"approve","arguments":{{argumentsJson}}{{meta}}}""");
    }
}

/// <summary>A hub the test answers by hand: each call waits until the test completes it.</summary>
internal sealed class ScriptedHub : IHubLink
{
    public IReadOnlyList<ToolDefinition> Tools { get; init; } = [];

    private readonly Channel<PendingCall> _arrived = Channel.CreateUnbounded<PendingCall>();

    public async Task<PendingCall> NextCallAsync()
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        try
        {
            return await _arrived.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException problem)
        {
            throw new TimeoutException("No call reached the hub.", problem);
        }
    }

    public Task<HubAnswer> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => CallAsync("approve", arguments, meta: null, cancellationToken);

    public async Task<HubAnswer> CallAsync(string tool, JsonElement arguments, JsonElement? meta, CancellationToken cancellationToken)
    {
        PendingCall call = new(arguments.GetRawText(), cancellationToken) { Tool = tool, MetaJson = meta?.GetRawText() };
        await _arrived.Writer.WriteAsync(call, CancellationToken.None);
        try
        {
            return await call.Answer.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            call.Cancelled.TrySetResult();
            throw;
        }
    }

    internal sealed class PendingCall(string argumentsJson, CancellationToken token)
    {
        public string ArgumentsJson { get; } = argumentsJson;

        public string Tool { get; init; } = "approve";

        public string? MetaJson { get; init; }

        public CancellationToken Token { get; } = token;

        public TaskCompletionSource<HubAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
