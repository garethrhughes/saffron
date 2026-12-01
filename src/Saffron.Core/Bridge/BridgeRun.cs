using System.Buffers.Text;
using System.Security.Cryptography;
using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>
/// One run's place on the hub (feature 0003, section 2.4): its endpoint, its capability, and whether a verified bridge
/// has claimed it. The capability is 32 random bytes held only here, zeroed when the run is disposed (revoked).
/// </summary>
public abstract class BridgeRun : IDisposable
{
    /// <summary>The capability's length in bytes.</summary>
    public const int CapabilityBytes = 32;

    private readonly byte[] _capability = RandomNumberGenerator.GetBytes(CapabilityBytes);
    private readonly Lock _gate = new();
    private bool _disposed;
    private int _peerPid;

    protected BridgeRun(RunId run, string endpoint)
    {
        ArgumentException.ThrowIfNullOrEmpty(endpoint);
        Run = run;
        Endpoint = endpoint;
    }

    public RunId Run { get; }

    /// <summary>The hub's socket path (or pipe name). Not secret; never logged.</summary>
    public string Endpoint { get; }

    /// <summary>True once the run is revoked.</summary>
    public bool IsRevoked
    {
        get
        {
            lock (_gate)
            {
                return _disposed;
            }
        }
    }

    /// <summary>Completes when a bridge passed every check of section 2.4 and claimed the run.</summary>
    public abstract Task Claimed { get; }

    /// <summary>
    /// The verified bridge's pid, once it has claimed the run (feature 0004, section 7.3: the preflight's canary reads the
    /// names in its environment, which the CLI passes it whole). Null before a claim.
    /// </summary>
    public int? PeerPid => Volatile.Read(ref _peerPid) is var pid and > 0 ? pid : null;

    /// <summary>Completes when the claimed bridge's connection ended before the run was revoked (Y-4: <c>bridge_lost</c>).</summary>
    public abstract Task Lost { get; }

    /// <summary>The runtime's pid: a claim is accepted only from its child (section 2.4, check 6).</summary>
    public abstract void ExpectParent(int pid);

    /// <summary>Records the claiming bridge's pid; called once, by the hub, when every check passed.</summary>
    protected void SetPeer(int pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        Volatile.Write(ref _peerPid, pid);
    }

    /// <summary>The capability as base64url, for the runtime's environment only. Throws once the run is revoked.</summary>
    public string FormatCapability()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return Base64Url.EncodeToString(_capability);
        }
    }

    /// <summary>Whether <paramref name="presented"/> is this run's capability, in constant time. Always false once revoked.</summary>
    public bool CapabilityEquals(ReadOnlySpan<byte> presented)
    {
        lock (_gate)
        {
            return CryptographicOperations.FixedTimeEquals(_capability, presented) && !_disposed;
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Revokes the run: an override closes its connection and answers any waiting call with an error, then calls this.</summary>
    protected virtual void Dispose(bool disposing)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CryptographicOperations.ZeroMemory(_capability);
        }
    }
}
