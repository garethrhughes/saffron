using System.Text;
using System.Threading.Channels;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The lines between Saffron and one server, in place of the library's own transport, which reads as fast as a server writes, keeps every
/// reply until the server has read it, and drops a line it cannot read with no word (code review of stream A; infosec F-5). Here:
/// nothing more is read while <see cref="ConnectionLimits.RequestsAtOnce"/> replies wait to be written; half a character in a text is
/// replaced; and a line that ends the connection says why.
/// </summary>
/// <param name="end">Told the code, once, of a line or a wait past which the server is not to go on.</param>
internal sealed class ServerTransport(Stream input, Stream output, TimeProvider time, Action<string> end) : IServerTransport, ITransport
{
    // One at a time: the library takes each as it comes, and what it has not taken is not read.
    private readonly Channel<JsonRpcMessage> _messages = Channel.CreateBounded<JsonRpcMessage>(new BoundedChannelOptions(1) { SingleReader = true, SingleWriter = true });
    private readonly SemaphoreSlim _requests = new(ConnectionLimits.RequestsAtOnce);
    private readonly SemaphoreSlim _writing = new(1);
    private readonly CancellationTokenSource _stopped = new();
    private volatile string? _code;
    private bool _inputClosed;

    /// <summary>Why this ended the connection; null when it did not.</summary>
    public string? Code => _code;

    public RequestLedger Requests { get; } = new();

    public string Name => "connection";

    public string? SessionId => null;

    public ChannelReader<JsonRpcMessage> MessageReader => _messages.Reader;

    public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
    {
        CancellationToken stopped = _stopped.Token;
        _ = Task.Run(() => ReadAsync(stopped), CancellationToken.None);
        return Task.FromResult<ITransport>(this);
    }

    /// <summary>Writes one line whole, or none of it: a cancel stops the wait for its turn, not the writing.</summary>
    public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        Requests.TakeTurn(message);
        byte[] line = [.. MessageText.Of(message), (byte)'\n'];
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
                if (MessageText.Read(line) is not JsonRpcMessage read || Requests.Settled(read) is not JsonRpcMessage message)
                {
                    continue;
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
}
