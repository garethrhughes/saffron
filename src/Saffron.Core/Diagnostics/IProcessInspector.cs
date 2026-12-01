using System.Net.Sockets;
using Saffron.Core.Providers;

namespace Saffron.Core.Diagnostics;

/// <summary>Who is at the other end of a local socket (feature 0003, section 2.5).</summary>
public sealed record PeerCredential(int Pid, uint UserId, uint GroupId);

/// <summary>Reads a connected socket's peer credentials (<c>SO_PEERCRED</c> on Linux). Fails closed where it cannot: null.</summary>
public interface IPeerCredentialReader
{
    /// <summary>The peer of <paramref name="connected"/>, or null when it cannot be read (the hub then refuses, <c>peer_user</c>).</summary>
    PeerCredential? Read(Socket connected);
}

/// <summary>What the process checks read about one process.</summary>
/// <param name="StartTicks">Field 22 of /proc/pid/stat: with the boot id, names one process for ever.</param>
public sealed record ProcessFacts(int Pid, int ParentPid, int GroupId, int SessionId, uint UserId, ulong StartTicks);

/// <summary>
/// Facts about running processes and the kills the process tree needs (feature 0003, sections 2.5, 7.2 and 7.4).
/// The Linux implementation reads /proc; on a platform without one every check fails closed (D-22).
/// </summary>
public interface IProcessInspector
{
    /// <summary>False where processes cannot be inspected: every check that needs it then refuses.</summary>
    bool IsSupported { get; }

    /// <summary>The kernel's boot id, or null when it cannot be read.</summary>
    string? BootId { get; }

    ProcessFacts? Read(int pid);

    /// <summary>The running image (/proc/pid/exe), for hashing. Null when it cannot be opened.</summary>
    Stream? OpenImage(int pid);

    /// <summary>Every file the process maps, without the kernel's pseudo-entries (<c>[heap]</c>, <c>[vdso]</c>, …; V2b-13); null when it cannot be read (the check then refuses).</summary>
    IReadOnlyList<string>? MappedFiles(int pid);

    /// <summary>
    /// The names of the process's environment variables, never their values (feature 0004, section 7.3: the canary's
    /// <c>env</c> signal reads the bridge's). Null when it cannot be read.
    /// </summary>
    IReadOnlyList<string>? EnvironmentNames(int pid);

    /// <summary>Every process of <paramref name="userId"/> in session <paramref name="sessionId"/>.</summary>
    IReadOnlyList<int> InSession(int sessionId, uint userId);

    /// <summary>
    /// Every descendant of <paramref name="pid"/>, found by parent pid, whatever group or session it is in (Y-3: the
    /// runtime's per-command shell calls <c>setsid()</c>). Empty when <paramref name="pid"/> has none or is gone.
    /// </summary>
    IReadOnlyList<ProcessFacts> Descendants(int pid);

    /// <summary>SIGKILL to every process in the group. Harmless when it is empty.</summary>
    void KillGroup(int groupId);

    /// <summary>SIGKILL to one process. Harmless when it is gone.</summary>
    void Kill(int pid);
}

/// <summary>
/// A runtime process tree that may outlive the app (feature 0003, section 7.4): recorded right after the spawn and
/// before the first message, removed when the tree is confirmed gone; the next start's sweep kills what is left.
/// </summary>
/// <param name="SessionId">The runtime's session, which is its own pid: it is started as a session leader.</param>
public sealed record ProcessMark(RunId Run, int Pid, int SessionId, ulong StartTicks, string BootId);
