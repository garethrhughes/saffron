using System.Buffers.Binary;
using System.Text.Json;

namespace Saffron.Bridge.Protocol;

/// <summary>Reads and writes frames: a 4-byte big-endian length, then that many bytes of UTF-8 JSON (section 2.4).</summary>
public static class FrameCodec
{
    public const int HeaderBytes = 4;

    /// <summary>The largest frame either side accepts: a Write's content rides in its permission request.</summary>
    public const int MaxFrameBytes = 16 * 1024 * 1024;

    /// <summary>The largest hello the hub reads (section 2.4, check 2).</summary>
    public const int MaxHelloBytes = 1024;

    /// <summary>The frame protocol's version, the <c>v</c> of hello and welcome. 2: a call names its tool and carries its <c>_meta</c>, an answer its error flag (feature 0006). 3: the run's connection tools follow the welcome (feature 0039).</summary>
    public const int Version = 3;

    /// <summary>Writes <paramref name="frame"/> as one length-prefixed write. Throws <see cref="BridgeProtocolException"/> (<c>frame_too_large</c>) and writes nothing when it is over <see cref="MaxFrameBytes"/>.</summary>
    public static async ValueTask WriteAsync(Stream stream, Frame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(frame);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(frame, FrameJsonContext.Default.Frame);
        if (body.Length > MaxFrameBytes)
        {
            throw new BridgeProtocolException(BridgeProtocolException.FrameTooLarge);
        }

        byte[] message = new byte[HeaderBytes + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, body.Length);
        body.CopyTo(message, HeaderBytes);
        await stream.WriteAsync(message, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one frame. Null when the stream ends cleanly before a header. Throws <see cref="BridgeProtocolException"/>:
    /// <c>frame_too_large</c> when the length is over <paramref name="maxBytes"/> (the body is not read), <c>protocol</c>
    /// when the stream ends inside a frame or the bytes are not one of the seven frames.
    /// </summary>
    public static async ValueTask<Frame?> ReadAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        byte[] header = new byte[HeaderBytes];
        int headerRead = await stream.ReadAtLeastAsync(header, HeaderBytes, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return null;
        }

        if (headerRead < HeaderBytes)
        {
            throw new BridgeProtocolException(BridgeProtocolException.Protocol);
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length > (uint)maxBytes)
        {
            throw new BridgeProtocolException(BridgeProtocolException.FrameTooLarge);
        }

        byte[] body = new byte[length];
        int bodyRead = await stream.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (bodyRead < body.Length)
        {
            throw new BridgeProtocolException(BridgeProtocolException.Protocol);
        }

        try
        {
            return JsonSerializer.Deserialize(body, FrameJsonContext.Default.Frame)
                ?? throw new BridgeProtocolException(BridgeProtocolException.Protocol);
        }
        catch (Exception problem) when (problem is JsonException or NotSupportedException)
        {
            throw new BridgeProtocolException(BridgeProtocolException.Protocol, problem);
        }
    }
}
