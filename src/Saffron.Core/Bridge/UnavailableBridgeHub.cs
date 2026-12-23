using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>
/// The hub cannot take a claim (feature 0003, section 2.4): no endpoint on this platform, a socket path too long, or
/// the socket could not be bound. A run opened then is never claimed; its <see cref="BridgeRun.Claimed"/> fails at
/// once with this, so a turn fails closed without waiting for the connect timeout.
/// </summary>
public sealed class BridgeUnavailableException : Exception
{
    public BridgeUnavailableException()
        : this(HubRefusals.Unavailable)
    {
    }

    public BridgeUnavailableException(string code)
        : base("The bridge hub cannot accept a bridge: " + code)
    {
        Code = code;
    }

    public BridgeUnavailableException(string code, Exception innerException)
        : base("The bridge hub cannot accept a bridge: " + code, innerException)
    {
        Code = code;
    }

    /// <summary>A short code from <see cref="HubRefusals"/>.</summary>
    public string Code { get; }
}

/// <summary>Windows and Mac Catalyst until slice 9 (D-22), and any hub that could not listen: every run fails closed.</summary>
public sealed class UnavailableBridgeHub(string code = HubRefusals.Unavailable) : IBridgeHub
{
    public string Code { get; } = code;

    public BridgeRun Open(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null) => new UnavailableBridgeRun(run, "unavailable", Code);
}

/// <summary>A run that no bridge can claim: <see cref="Claimed"/> is already faulted with <see cref="BridgeUnavailableException"/>.</summary>
public sealed class UnavailableBridgeRun : BridgeRun
{
    private readonly Task _claimed;

    public UnavailableBridgeRun(RunId run, string endpoint, string code)
        : base(run, endpoint)
    {
        _claimed = Task.FromException(new BridgeUnavailableException(code));
    }

    public override Task Claimed => _claimed;

    /// <summary>Never completes: nothing was claimed, so nothing can be lost.</summary>
    public override Task Lost { get; } = new TaskCompletionSource().Task;

    public override void ExpectParent(int pid)
    {
    }
}

/// <summary>The codes the hub logs when it refuses a connection or cannot listen (section 2.4; log 1052 and 1058). Never content.</summary>
public static class HubRefusals
{
    public const string PeerUser = "peer_user";
    public const string HelloTimeout = "hello_timeout";
    public const string Protocol = "protocol";
    public const string ProtocolVersion = "protocol_version";
    public const string Capability = "capability";
    public const string AlreadyClaimed = "already_claimed";
    public const string PeerParent = "peer_parent";
    public const string PeerImage = "peer_image";
    public const string FrameTooLarge = "frame_too_large";

    /// <summary>The socket path does not fit <c>sun_path</c>.</summary>
    public const string PathTooLong = "hub_path_too_long";

    /// <summary>Another live hub answers on the socket (another Saffron with another data folder).</summary>
    public const string InUse = "hub_in_use";

    /// <summary>Something that is not this user's socket is where the socket goes.</summary>
    public const string EndpointTaken = "hub_endpoint_taken";

    /// <summary>The folder or socket could not be made.</summary>
    public const string ListenFailed = "hub_listen_failed";

    /// <summary>No hub on this platform (D-22).</summary>
    public const string Unavailable = "hub_unavailable";
}
