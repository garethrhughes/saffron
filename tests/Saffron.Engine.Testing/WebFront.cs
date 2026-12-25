using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Saffron.Engine.Testing;

/// <summary>
/// The test server of the local kind behind an address: each message of a POST is a line to it, and each line it writes goes into the answer of the request it is
/// for, or of any that is open. So one test can run over both kinds of connection (feature 0042, AC-14).
/// </summary>
public sealed class WebFront : IAsyncDisposable
{
    private readonly Process _server;
    private readonly WebServerStub _web;
    private readonly SemaphoreSlim _writing = new(1);
    private readonly ConcurrentDictionary<string, (WebAsked Asked, TaskCompletionSource Done)> _open = new();

    public WebFront(string program, IEnumerable<string> arguments)
    {
        _server = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        _web = new WebServerStub(AnswerAsync);
        _ = ReadAsync();
    }

    public string Address => $"http://127.0.0.1:{_web.Port}/mcp";

    public WebServerStub Web => _web;

    public async ValueTask DisposeAsync()
    {
        await _web.DisposeAsync();
        _server.Kill(entireProcessTree: true);
        _server.Dispose();
    }

    private async Task AnswerAsync(WebAsked asked)
    {
        if (asked.Method != "POST")
        {
            await asked.AnswerAsync(200);
            return;
        }

        if (asked.Asks is null || asked.Id is not string id)
        {
            await WriteAsync(asked.Body);
            await asked.AnswerAsync(202);
            return;
        }

        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await asked.BeginEventsAsync(asked.Asks == "initialize" ? [("Mcp-Session-Id", "front")] : []);
        _open[id] = (asked, done);
        await WriteAsync(asked.Body);
        await done.Task;
    }

    private async Task WriteAsync(string line)
    {
        await _writing.WaitAsync();
        try
        {
            await _server.StandardInput.WriteLineAsync(line);
            await _server.StandardInput.FlushAsync();
        }
        finally
        {
            _writing.Release();
        }
    }

    private async Task ReadAsync()
    {
        while (await _server.StandardOutput.ReadLineAsync() is string line)
        {
            string? id = null;
            bool asks = true;
            try
            {
                JsonElement message = JsonElement.Parse(line);
                asks = message.ValueKind != JsonValueKind.Object || message.TryGetProperty("method", out _);
                id = !asks && message.TryGetProperty("id", out JsonElement number) ? number.GetRawText() : null;
            }
            catch (JsonException)
            {
                // A line that is no message is for whoever waits.
            }

            try
            {
                if (id is not null && _open.TryRemove(id, out (WebAsked Asked, TaskCompletionSource Done) one))
                {
                    await one.Asked.EventAsync(line);
                    await one.Asked.EndAsync();
                    one.Done.SetResult();
                }
                else if (asks && _open.Values.FirstOrDefault() is { Asked: WebAsked any })
                {
                    await any.EventAsync(line);
                }
            }
            catch (IOException)
            {
                // Whoever asked has gone.
            }
        }

        foreach ((WebAsked asked, TaskCompletionSource done) in _open.Values)
        {
            asked.Cut();
            done.TrySetResult();
        }
    }
}
