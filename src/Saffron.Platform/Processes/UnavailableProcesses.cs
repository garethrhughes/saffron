using System.Net.Sockets;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Processes;

/// <summary>Windows and macOS until slice 9 (feature 0003, D-22): nothing can be read, so every check that needs it refuses.</summary>
public sealed class UnavailableProcessInspector : IProcessInspector
{
    public bool IsSupported => false;

    public string? BootId => null;

    public ProcessFacts? Read(int pid) => null;

    public Stream? OpenImage(int pid) => null;

    public IReadOnlyList<string>? MappedFiles(int pid) => null;

    public IReadOnlyList<string>? EnvironmentNames(int pid) => null;

    public IReadOnlyList<int> InSession(int sessionId, uint userId) => [];

    public IReadOnlyList<ProcessFacts> Descendants(int pid) => [];

    public void KillGroup(int groupId)
    {
    }

    public void Kill(int pid)
    {
    }
}

/// <summary>Windows and macOS until slice 9 (D-22): no peer is ever known, so the hub refuses every connection (<c>peer_user</c>).</summary>
public sealed class UnavailablePeerCredentialReader : IPeerCredentialReader
{
    public PeerCredential? Read(Socket connected) => null;
}
