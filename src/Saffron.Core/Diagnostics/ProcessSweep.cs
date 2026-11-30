namespace Saffron.Core.Diagnostics;

/// <summary>What the start-up sweep did (log 1059: rows, processes killed).</summary>
public readonly record struct ProcessSweepResult(int Rows, int Killed);

/// <summary>
/// The start-up sweep's kill (feature 0003, section 7.4). For each recorded runtime of this boot, every process of the
/// user in its session that started no earlier than the recorded runtime is killed. A mark from another boot is not
/// read. Y-3: a command has its own session and is not reached here; the runtime's own chain ends it.
/// The store's rows are the engine's: the caller removes every mark it passed in afterwards.
/// </summary>
public static class ProcessSweep
{
    public static ProcessSweepResult Run(IReadOnlyList<ProcessMark> marks, IProcessInspector processes, uint userId)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(processes);
        int killed = 0;
        string? bootId = processes.BootId;
        foreach (ProcessMark mark in marks)
        {
            if (bootId is null || !string.Equals(mark.BootId, bootId, StringComparison.Ordinal) || SessionWasReused(mark, processes))
            {
                continue;
            }

            foreach (int pid in processes.InSession(mark.SessionId, userId))
            {
                if (processes.Read(pid) is { } facts && facts.SessionId == mark.SessionId && facts.UserId == userId && facts.StartTicks >= mark.StartTicks)
                {
                    processes.Kill(pid);
                    killed++;
                }
            }
        }

        return new ProcessSweepResult(marks.Count, killed);
    }

    /// <summary>The session id names a newer leader: the recorded runtime is gone and its pid was given to another process.</summary>
    private static bool SessionWasReused(ProcessMark mark, IProcessInspector processes) =>
        processes.Read(mark.SessionId) is { } leader && leader.SessionId == mark.SessionId && leader.StartTicks != mark.StartTicks;
}
