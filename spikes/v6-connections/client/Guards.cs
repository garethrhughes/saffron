using System.Net;

namespace V6;

/// <summary>What Saffron would put between the library and the outside: every limit question (c) and (d) asks about.</summary>
internal sealed class TooMuchException(string what) : Exception(what); // Not an IOException: the library reconnects after one of those.

/// <summary>Ends the stream with an error once one message (up to a line end; for events, up to an empty line) passes the cap.</summary>
internal sealed class CappedStream(Stream inner, long cap, bool events) : Stream
{
    private long _message;
    private bool _lineEmpty = true;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Count(buffer.Span[..read]);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count)
    {
        int read = inner.Read(buffer, offset, count);
        Count(buffer.AsSpan(offset, read));
        return read;
    }

    private void Count(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            _message++;
            if (value == (byte)'\n')
            {
                _message = events && !_lineEmpty ? _message : 0;
                _lineEmpty = true;
            }
            else if (value != (byte)'\r')
            {
                _lineEmpty = false;
            }

            if (_message > cap)
            {
                throw new TooMuchException("message_too_large");
            }
        }
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>https only, but for a server that is itself on this computer; no redirect; a cap on every answer.</summary>
internal sealed class GuardHandler(Uri server, long cap) : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
{
    public static bool Allowed(Uri server, Uri target) => target.Scheme == Uri.UriSchemeHttps || (IsThisComputer(target) && IsThisComputer(server));

    private static bool IsThisComputer(Uri uri) => uri.Host == "localhost" || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not Uri target || !Allowed(server, target))
        {
            throw new HttpRequestException("address_not_allowed");
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new HttpRequestException("redirect_refused");
        }

        StreamContent capped = new(new CappedStream(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cap, response.Content.Headers.ContentType?.MediaType == "text/event-stream"));
        foreach ((string name, IEnumerable<string> values) in response.Content.Headers)
        {
            capped.Headers.TryAddWithoutValidation(name, values);
        }

        response.Content = capped;
        return response;
    }
}
