namespace Saffron.Bridge.Protocol;

/// <summary>The connection broke the framing rules. <see cref="Code"/> is what the hub logs (1052) and the bridge writes to standard error.</summary>
public sealed class BridgeProtocolException : Exception
{
    /// <summary>A frame's length is over the reader's limit (section 2.4: 1 KiB for a hello, 16 MiB otherwise).</summary>
    public const string FrameTooLarge = "frame_too_large";

    /// <summary>The bytes are not one of the six frames, or the stream ended inside one.</summary>
    public const string Protocol = "protocol";

    public BridgeProtocolException()
        : this(Protocol)
    {
    }

    public BridgeProtocolException(string code)
        : base("The bridge connection broke the frame protocol: " + code)
    {
        Code = code;
    }

    public BridgeProtocolException(string code, Exception innerException)
        : base("The bridge connection broke the frame protocol: " + code, innerException)
    {
        Code = code;
    }

    /// <summary>A short machine code: <see cref="FrameTooLarge"/> or <see cref="Protocol"/>.</summary>
    public string Code { get; }
}
