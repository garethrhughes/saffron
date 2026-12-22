namespace Saffron.Engine.Testing;

/// <summary>A stream that gives each of <paramref name="pieces"/> to one read, so a test says where its bytes are split (issue #58). No piece is empty.</summary>
public sealed class PiecesStream(IEnumerable<byte[]> pieces) : Stream
{
    private readonly Queue<ReadOnlyMemory<byte>> _pieces = new(pieces.Select(piece => new ReadOnlyMemory<byte>(piece)));

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_pieces.TryDequeue(out ReadOnlyMemory<byte> piece))
        {
            return ValueTask.FromResult(0);
        }

        int taken = Math.Min(piece.Length, buffer.Length);
        piece[..taken].CopyTo(buffer);
        if (taken < piece.Length)
        {
            // The rest of a piece longer than the reader's buffer comes before the next one.
            ReadOnlyMemory<byte>[] after = [piece[taken..], .. _pieces];
            _pieces.Clear();
            foreach (ReadOnlyMemory<byte> each in after)
            {
                _pieces.Enqueue(each);
            }
        }

        return ValueTask.FromResult(taken);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush() => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
