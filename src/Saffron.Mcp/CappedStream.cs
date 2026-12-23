namespace Saffron.Mcp;

/// <summary>More came in one message than <see cref="CappedStream"/> lets through. Not an <see cref="IOException"/>: nothing is to be tried again.</summary>
internal sealed class MessageTooLargeException() : Exception("A message is past the limit.");

/// <summary>
/// A server's output, one message a line, ended with an error once a line passes the limit (feature 0039, AC-16). The library reads a
/// line whole whatever its length: 200 MB took 1.7 GB in spike V6. It learns of the limit before it has kept more than that.
/// </summary>
/// <param name="limit">The most bytes of a line, its line end included.</param>
internal sealed class CappedStream(Stream inner, long limit) : Stream
{
    private long _line;
    private volatile bool _passed;

    /// <summary>A line passed the limit. Everything after it is lost, so the connection is over.</summary>
    public bool Passed => _passed;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Refuse();
        int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Count(buffer.Span[..read]);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        Refuse();
        int read = inner.Read(buffer);
        Count(buffer[..read]);
        return read;
    }

    public override void Flush()
    {
    }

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

    /// <summary>Counts what was read, line by line; throws when a line in it is too long, so none of it reaches the library.</summary>
    private void Count(ReadOnlySpan<byte> read)
    {
        while (read.IndexOf((byte)'\n') is >= 0 and int end)
        {
            Add(end + 1);
            _line = 0;
            read = read[(end + 1)..];
        }

        Add(read.Length);
    }

    private void Add(int bytes)
    {
        _line += bytes;
        if (_line > limit)
        {
            _passed = true;
            Refuse();
        }
    }

    private void Refuse()
    {
        if (_passed)
        {
            throw new MessageTooLargeException();
        }
    }
}
