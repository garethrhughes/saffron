using Saffron.Core.Diagnostics;

namespace Saffron.Providers.ClaudeCode.Processes;

/// <summary>
/// The CLI's process tree (feature 0003, section 7.2 with departure Y-3). The CLI is started as a session leader, so
/// its group and session are its pid; but a command is in neither: the CLI's per-command shell calls <c>setsid()</c>
/// and <c>bwrap</c> adds <c>--new-session</c> (V2b-8). So a kill takes the group, then walks the CLI's descendants by
/// parent pid, before the CLI is reaped, killing every session a descendant leads and the descendant itself; after the
/// exit, whatever is left of what was seen, or of the CLI's session, is killed by pid and counted.
///
/// What it does not cover (R-029): a command that left the session and was never a descendant the walk saw.
/// </summary>
public sealed class ProcessTree(IProcessInspector inspector, int pid, uint userId)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, ulong> _seen = [];

    public int Pid => pid;

    /// <summary>Notes every descendant there is now, so the check after the exit can find one that was re-parented.</summary>
    public void Remember()
    {
        foreach (ProcessFacts descendant in inspector.Descendants(pid))
        {
            lock (_gate)
            {
                _seen[descendant.Pid] = descendant.StartTicks;
            }
        }
    }

    /// <summary>SIGKILL to the group, to every session a descendant leads, and to each descendant. Before the CLI is reaped.</summary>
    public void Kill()
    {
        inspector.KillGroup(pid);
        foreach (ProcessFacts descendant in inspector.Descendants(pid))
        {
            lock (_gate)
            {
                _seen[descendant.Pid] = descendant.StartTicks;
            }

            if (descendant.SessionId == descendant.Pid)
            {
                inspector.KillGroup(descendant.SessionId);
            }

            inspector.Kill(descendant.Pid);
        }
    }

    /// <summary>
    /// After the CLI has exited: the group again (the bridge and the CLI's proxy stay in it), then every process that was
    /// seen as a descendant and is still the same process, and every process of the user left in the CLI's session.
    /// Returns how many were left.
    /// </summary>
    public int Sweep()
    {
        inspector.KillGroup(pid);
        int survivors = 0;
        List<KeyValuePair<int, ulong>> seen;
        lock (_gate)
        {
            seen = [.. _seen];
        }

        foreach ((int descendant, ulong started) in seen)
        {
            if (inspector.Read(descendant) is ProcessFacts facts && facts.StartTicks == started)
            {
                inspector.Kill(descendant);
                survivors++;
            }
        }

        foreach (int left in inspector.InSession(pid, userId))
        {
            inspector.Kill(left);
            survivors++;
        }

        return survivors;
    }
}
