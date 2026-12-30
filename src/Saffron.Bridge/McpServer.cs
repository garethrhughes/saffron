using System.Buffers;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;

namespace Saffron.Bridge;

/// <param name="ProgressInterval">How often a waiting call gets a progress notification (60 s in the spawn contract).</param>
public sealed record McpServerOptions(TimeSpan ProgressInterval);

/// <summary>
/// The MCP subset the bridge speaks (feature 0003, section 2.3; departure Y-2): newline-delimited JSON-RPC 2.0 on
/// standard input and output. It knows MCP, not the runtime: a <c>tools/call</c> of one of its tools, or of one
/// of the run's connection tools (feature 0039), is forwarded to the hub with its name, its arguments exactly as sent and its <c>_meta</c>, and
/// the hub's text is returned as the tool's result. Every waiting call gets a progress notification each interval, so a
/// command that runs long, or waits long for the user, is not given up on (S3 finding b; feature 0006, C-5). A request is
/// always answered unless it was cancelled: one holding text that cannot be sent on is refused (issue #59), or the
/// runtime would wait out its limit for a tool call.
/// </summary>
public sealed class McpServer : IDisposable
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;

    /// <summary>The hub answered with an error or is gone; the message is the short code only.</summary>
    public const int HubError = -32000;

    public const string ServerName = "saffron-bridge";

    private const string InvalidArguments = "invalid_arguments";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IHubLink _hub;
    private readonly Stream _output;
    private readonly TextWriter _error;
    private readonly McpServerOptions _options;
    private readonly ServerInfo _server = new(ServerName, typeof(McpServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0");
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _calls = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Task, byte> _running = new();
    private volatile bool _inputOpen = true;

    public McpServer(IHubLink hub, Stream output, TextWriter error, McpServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ProgressInterval, TimeSpan.Zero);
        _hub = hub;
        _output = output;
        _error = error;
        _options = options;
    }

    /// <summary>False once standard input has ended: the runtime is done with the bridge (section 2.4's watchdog then stays still).</summary>
    public bool InputOpen => _inputOpen;

    public void Dispose() => _writeGate.Dispose();

    /// <summary>Serves until <paramref name="input"/> ends; then every call still waiting is cancelled.</summary>
    public async Task RunAsync(Stream input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        using StreamReader reader = new(input, Utf8, detectEncodingFromByteOrderMarks: false, bufferSize: 64 * 1024, leaveOpen: true);
        try
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is string line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    await DispatchAsync(line).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _inputOpen = false;
            foreach (CancellationTokenSource call in _calls.Values)
            {
                await TryCancelAsync(call).ConfigureAwait(false);
            }

            await Task.WhenAll(_running.Keys).ConfigureAwait(false);
        }
    }

    private async Task DispatchAsync(string line)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(null, ParseError, "parse_error").ConfigureAwait(false);
            return;
        }

        using (document)
        {
            try
            {
                await DispatchAsync(document.RootElement).ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (HasNoId(document.RootElement))
            {
                // A notification, whatever it says: never answered.
            }
            catch (InvalidOperationException)
            {
                // The method, the id or a parameter it needed is not readable text (JsonText).
                await WriteErrorAsync(ReadableId(document.RootElement), InvalidRequest, "invalid_request").ConfigureAwait(false);
            }
        }
    }

    /// <summary>The message can be read well enough to show that it has no id. False when another key hides whether it has.</summary>
    private static bool HasNoId(JsonElement message)
    {
        try
        {
            return !message.TryGetProperty("id", out _);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The message's id, or null when it has none that can be written back.</summary>
    private static JsonElement? ReadableId(JsonElement message)
    {
        try
        {
            return message.ValueKind == JsonValueKind.Object && message.TryGetProperty("id", out JsonElement id) && JsonText.IsReadable(id) ? id.Clone() : null;
        }
        catch (InvalidOperationException)
        {
            // Another key of the message is not readable text.
            return null;
        }
    }

    private async Task DispatchAsync(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("method", out JsonElement methodElement)
            || methodElement.ValueKind != JsonValueKind.String)
        {
            await WriteErrorAsync(ReadableId(message), InvalidRequest, "invalid_request").ConfigureAwait(false);
            return;
        }

        string method = methodElement.GetString()!;
        JsonElement? id = message.TryGetProperty("id", out JsonElement idElement) ? idElement.Clone() : null;
        JsonElement parameters = message.TryGetProperty("params", out JsonElement paramsElement) ? paramsElement.Clone() : default;
        await DispatchAsync(method, id, parameters).ConfigureAwait(false);
    }

    private async Task DispatchAsync(string method, JsonElement? id, JsonElement parameters)
    {
        switch (method)
        {
            case "server/discover":
                await WriteResultAsync(id, McpResults.Discover(_server), McpJsonContext.Default.DiscoverResult).ConfigureAwait(false);
                return;
            case "initialize":
                await WriteResultAsync(id, McpResults.Initialize(_server, RequestedVersion(parameters)), McpJsonContext.Default.InitializeResult).ConfigureAwait(false);
                return;
            case "tools/list":
                await WriteResultAsync(id, McpResults.ToolsList(_server, _hub.Tools, _hub.ChangesFiles), McpJsonContext.Default.ToolsListResult).ConfigureAwait(false);
                return;
            case "ping":
                await WriteAsync(id, writer =>
                {
                    writer.WritePropertyName("result");
                    writer.WriteStartObject();
                    writer.WriteEndObject();
                }).ConfigureAwait(false);
                return;
            case "tools/call" when id is JsonElement callId:
                Track(CallAsync(callId, parameters));
                return;
            case "notifications/cancelled":
                await CancelAsync(parameters).ConfigureAwait(false);
                return;
            default:
                // A notification (no id) is never answered; an unknown request is.
                if (id is not null)
                {
                    await WriteErrorAsync(id, MethodNotFound, "method_not_found").ConfigureAwait(false);
                }

                return;
        }
    }

    private static string? RequestedVersion(JsonElement parameters) =>
        parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out JsonElement version) && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;

    private void Track(Task task)
    {
        _running[task] = 0;
        _ = task.ContinueWith(done => _running.TryRemove(done, out _), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task CallAsync(JsonElement id, JsonElement parameters)
    {
        if (!JsonText.IsReadable(id))
        {
            await WriteErrorAsync(null, InvalidRequest, "invalid_request").ConfigureAwait(false);
            return;
        }

        if (parameters.ValueKind != JsonValueKind.Undefined && !JsonText.IsReadable(parameters))
        {
            // It could not be written into a frame, so the hub is not asked (issue #59).
            await WriteErrorAsync(id, InvalidParams, InvalidArguments).ConfigureAwait(false);
            return;
        }

        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("name", out JsonElement name)
            || name.ValueKind != JsonValueKind.String
            || name.GetString() is not string tool
            || !(McpResults.IsTool(tool) || _hub.Tools.Any(offered => string.Equals(offered.Name, tool, StringComparison.Ordinal))))
        {
            await WriteErrorAsync(id, InvalidParams, "unknown_tool").ConfigureAwait(false);
            return;
        }

        if (!parameters.TryGetProperty("arguments", out JsonElement arguments) || arguments.ValueKind != JsonValueKind.Object)
        {
            await WriteErrorAsync(id, InvalidParams, InvalidArguments).ConfigureAwait(false);
            return;
        }

        JsonElement? progressToken = parameters.TryGetProperty("_meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty("progressToken", out JsonElement token) ? token : null;
        JsonElement? forwarded = meta.ValueKind == JsonValueKind.Object ? WithoutProgressToken(meta) : null;

        string key = id.GetRawText();
        using CancellationTokenSource cancelled = new();
        _calls[key] = cancelled;
        using CancellationTokenSource answered = new();
        Task progress = progressToken is JsonElement tokenValue ? SendProgressAsync(tokenValue, answered.Token) : Task.CompletedTask;
        try
        {
            HubAnswer answer;
            try
            {
                answer = await _hub.CallAsync(tool, arguments, forwarded, cancelled.Token).ConfigureAwait(false);
            }
            catch (Exception problem) when (problem is JsonException or InvalidOperationException)
            {
                // The frame could not be written, though the check above passed it. It never reached the hub, so nothing ran.
                await WriteErrorAsync(id, InvalidParams, InvalidArguments).ConfigureAwait(false);
                return;
            }

            await answered.CancelAsync().ConfigureAwait(false);
            await progress.ConfigureAwait(false);
            if (answer.Text is string text)
            {
                await WriteResultAsync(id, McpResults.CallText(_server, text, answer.IsError), McpJsonContext.Default.CallToolResult).ConfigureAwait(false);
            }
            else
            {
                await WriteErrorAsync(id, HubError, answer.Error ?? BridgeCodes.HubLost).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested)
        {
            // Cancelled by the runtime, or the input ended: a cancelled request is not answered.
        }
        catch (HubUnavailableException problem)
        {
            await WriteErrorAsync(id, HubError, problem.Code).ConfigureAwait(false);
        }
        finally
        {
            await answered.CancelAsync().ConfigureAwait(false);
            await progress.ConfigureAwait(false);
            _calls.TryRemove(new KeyValuePair<string, CancellationTokenSource>(key, cancelled));
        }
    }

    /// <summary>The request's <c>_meta</c> without its progress token, which is the bridge's own business.</summary>
    private static JsonElement WithoutProgressToken(JsonElement meta)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in meta.EnumerateObject())
            {
                if (!string.Equals(property.Name, "progressToken", StringComparison.Ordinal))
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private async Task SendProgressAsync(JsonElement token, CancellationToken answered)
    {
        using PeriodicTimer timer = new(_options.ProgressInterval);
        long progress = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(answered).ConfigureAwait(false))
            {
                progress++;
                long current = progress;
                await WriteMessageAsync(writer =>
                {
                    writer.WriteString("method", "notifications/progress");
                    writer.WritePropertyName("params");
                    writer.WriteStartObject();
                    writer.WritePropertyName("progressToken");
                    token.WriteTo(writer);
                    writer.WriteNumber("progress", current);
                    writer.WriteEndObject();
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The call was answered or cancelled.
        }
    }

    private async Task CancelAsync(JsonElement parameters)
    {
        if (parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("requestId", out JsonElement requestId)
            && _calls.TryGetValue(requestId.GetRawText(), out CancellationTokenSource? call))
        {
            await TryCancelAsync(call).ConfigureAwait(false);
        }
    }

    /// <summary>Cancels a call that may have just finished, in which case its source is already disposed.</summary>
    private static async Task TryCancelAsync(CancellationTokenSource call)
    {
        try
        {
            await call.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The call was answered meanwhile.
        }
    }

    private Task WriteResultAsync<T>(JsonElement? id, T result, JsonTypeInfo<T> typeInfo) => WriteAsync(id, writer =>
    {
        writer.WritePropertyName("result");
        JsonSerializer.Serialize(writer, result, typeInfo);
    });

    private async Task WriteErrorAsync(JsonElement? id, int code, string message)
    {
        if (code == HubError)
        {
            await ReportAsync(message).ConfigureAwait(false);
        }

        await WriteAsync(id, writer =>
        {
            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
        }).ConfigureAwait(false);
    }

    /// <summary>A response: the request's id (or null) and what <paramref name="body"/> writes.</summary>
    private Task WriteAsync(JsonElement? id, Action<Utf8JsonWriter> body) => WriteMessageAsync(writer =>
    {
        writer.WritePropertyName("id");
        if (id is JsonElement value)
        {
            value.WriteTo(writer);
        }
        else
        {
            writer.WriteNullValue();
        }

        body(writer);
    });

    private async Task WriteMessageAsync(Action<Utf8JsonWriter> body)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            body(writer);
            writer.WriteEndObject();
        }

        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(buffer.WrittenMemory).ConfigureAwait(false);
            await _output.WriteAsync("\n"u8.ToArray()).ConfigureAwait(false);
            await _output.FlushAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The runtime closed our output; it is gone, and so is anyone to tell.
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>One short code per failure on standard error (section 2.3).</summary>
    private async Task ReportAsync(string code)
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _error.WriteLineAsync(code).ConfigureAwait(false);
            await _error.FlushAsync().ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }
}
