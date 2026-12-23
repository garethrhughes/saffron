namespace Saffron.Core.Diagnostics;

/// <summary>
/// The tree of a process Saffron started as a session leader: a runtime's CLI (feature 0003, section 7.2 with departure Y-3), told of
/// below, and a connection's server (feature 0039, AC-13), for which the same holds. The CLI is started as a session leader, so
/// its group and session are its pid; but a command is in neither: the CLI's per-command shell calls <c>setsid()</c>
/// and <c>bwrap</c> adds <c>--new-session</c> (V2b-8). So a kill takes the group, then walks the CLI's descendants by
/// parent pid, before the CLI is reaped, killing every session a descendant leads and the descendant itself; after the
/// exit, whatever is left of what was seen, or of the CLI's session, is killed by pid and counted.
///
/// What it does not cover (R-029): a command that left the session and was never a descendant the walk saw.
/// Review fixes D (reviewer 7, infosec F5): after the exit the CLI's pid may name another process; a group or session it
/// leads then is not the CLI's and is spared, as <see cref="ProcessSweep"/> spares a reused session.
/// </summary>
/// <param name="startTicks">The CLI's start ticks (field 22 of /proc/pid/stat), which with its pid name it for ever.</param>
public sealed class ProcessTree(IProcessInspector inspector, int pid, uint userId, ulong startTicks)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, ulong> _seen = [];

    public int Pid => pid;

    /// <summary>
    /// Notes every descendant there is now, so the check after the exit can find one that was re-parented. Nothing is noted once the
    /// pid names another process: its descendants are not this tree's to kill (feature 0039, where a tree lives for hours).
    /// </summary>
    public void Remember()
    {
        if (inspector.Read(pid)?.StartTicks != startTicks)
        {
            return;
        }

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
        bool reused = PidWasReused();
        if (!reused)
        {
            inspector.KillGroup(pid);
        }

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

        if (reused)
        {
            return survivors;
        }

        foreach (int left in inspector.InSession(pid, userId))
        {
            if (inspector.Read(left) is ProcessFacts facts && facts.SessionId == pid && facts.StartTicks >= startTicks)
            {
                inspector.Kill(left);
                survivors++;
            }
        }

        return survivors;
    }

    /// <summary>The CLI's pid names a newer process that leads a group or session: those ids are no longer the CLI's.</summary>
    private bool PidWasReused() =>
        inspector.Read(pid) is ProcessFacts now && now.StartTicks != startTicks && (now.SessionId == pid || now.GroupId == pid);
}
