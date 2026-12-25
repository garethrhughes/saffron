using System.Net;

namespace Saffron.Mcp;

/// <summary>
/// The body of one message to a web server, which can be written once. .NET can send a request again by itself when the connection it took from its pool had
/// been closed; one approved call is one call, so a second time fails here, before a byte of the body, whatever .NET makes of it.
/// </summary>
internal sealed class OnceContent : HttpContent
{
    private readonly byte[] _body;
    private int _written;

    public OnceContent(byte[] body, string type = "application/json")
    {
        _body = body;
        Headers.TryAddWithoutValidation("Content-Type", type);
    }

    /// <summary>The writing has begun, so the server may have the message. While it is false nothing of it has left Saffron.</summary>
    public bool WasBegun => Volatile.Read(ref _written) != 0;

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
        Interlocked.Exchange(ref _written, 1) == 0 ? stream.WriteAsync(_body, cancellationToken).AsTask() : throw new NotExpectedException();

    protected override bool TryComputeLength(out long length)
    {
        length = _body.Length;
        return true;
    }
}
