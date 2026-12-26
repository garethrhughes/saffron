using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Processes;

namespace Saffron.Platform.Linux.Shells;

/// <summary>A shell by its number and its start: a number alone comes to mean another process once the system gives it out again.</summary>
internal readonly record struct ShellLeader(int Pid, ulong StartTicks);

/// <summary>
/// Ends what runs in a shell's session (feature 0045, AC-5 and AC-5b). A process is found by its session, held by a handle that can't come to mean another, and looked at again through the handle's
/// lifetime before each signal: the same start time, and still in this session. The session's number is the shell's, which isn't let go meanwhile.
/// </summary>
internal static class ShellSession
{
    /// <summary>After the kill, how long the system may take to end what it can end.</summary>
    private static readonly TimeSpan KillPatience = TimeSpan.FromSeconds(5);

    /// <summary>What Saffron may not end was told to go by the system as the shell ended; it is given this long.</summary>
    private static readonly TimeSpan OthersPatience = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(100);

    /// <summary>How a process is looked at before a signal, and how it is sent through a handle on it (0, or the errno). A test puts a reused number or another user's program here.</summary>
    internal sealed record Seams(Func<int, ProcessFacts?> Look, Func<ProcessFacts, int, int, int> Send)
    {
        public static Seams System { get; } = new(new ProcFsProcessInspector().Read, (_, handle, signal) => ShellNative.Signal(handle, signal));
    }

    /// <summary>
    /// What lives in the shell's session; nothing when the shell's number is another process's. The system gives a number out again only once nobody is in its session, so nothing of the shell's is left then.
    /// </summary>
    public static List<ProcessFacts> Living(ShellLeader shell, Func<int, ProcessFacts?> look) =>
        IsAnother(shell, look) ? [] : ProcFsProcessInspector.LivingInSession(shell.Pid);

    private static bool IsAnother(ShellLeader shell, Func<int, ProcessFacts?> look) => look(shell.Pid) is ProcessFacts now && now.StartTicks != shell.StartTicks;

    /// <summary>Returns what still runs.</summary>
    public static IReadOnlyList<ProcessFacts> End(ShellLeader session, TimeSpan grace, TimeProvider time, Seams? seams = null)
    {
        Seams used = seams ?? Seams.System;
        using Handles handles = new(session, used);
        long begun = time.GetTimestamp();
        while (Living(session, used.Look) is { Count: > 0 } living)
        {
            // Each once. The second signal is for a stopped one, which would never see the first.
            foreach (ProcessFacts process in living.Where(handles.Hold))
            {
                _ = handles.Signal(process, ShellNative.Hangup);
                _ = handles.Signal(process, ShellNative.Continue);
            }

            TimeSpan left = grace - time.GetElapsedTime(begun);
            if (left <= TimeSpan.Zero)
            {
                return Kill(session, used, handles, time);
            }

            handles.WaitForAnEnd(left);
        }

        return [];
    }

    private static List<ProcessFacts> Kill(ShellLeader session, Seams seams, Handles handles, TimeProvider time)
    {
        long begun = time.GetTimestamp();
        while (true)
        {
            List<ProcessFacts> living = Living(session, seams.Look);
            bool isAnyKilled = false;
            foreach (ProcessFacts process in living)
            {
                _ = handles.Hold(process);
                isAnyKilled |= handles.Signal(process, ShellNative.Kill);
            }

            if (living.Count == 0 || time.GetElapsedTime(begun) >= (isAnyKilled ? KillPatience : OthersPatience))
            {
                return living;
            }

            handles.WaitForAnEnd(LookAgain);
        }
    }

    private sealed class Handles(ShellLeader session, Seams seams) : IDisposable
    {
        private readonly Dictionary<(int Pid, ulong Start), int> _held = [];

        /// <summary>True when it wasn't held before.</summary>
        public bool Hold(ProcessFacts process)
        {
            if (!ProcFsProcessInspector.IsSignallable(process.Pid) || _held.ContainsKey((process.Pid, process.StartTicks)))
            {
                return false;
            }

            int handle = ShellNative.OpenProcess(process.Pid);
            if (handle < 0)
            {
                return false;
            }

            _held.Add((process.Pid, process.StartTicks), handle);
            return true;
        }

        /// <summary>
        /// True when it was sent. The look comes after the handle was opened, so if the number is still that process's now, the handle is that process's too.
        /// </summary>
        public bool Signal(ProcessFacts process, int signal) =>
            _held.TryGetValue((process.Pid, process.StartTicks), out int handle)
            && seams.Look(process.Pid) is ProcessFacts now
            && now.StartTicks == process.StartTicks && now.SessionId == session.Pid && !IsAnother(session, seams.Look)
            && seams.Send(process, handle, signal) == 0;

        public void WaitForAnEnd(TimeSpan limit)
        {
            ShellNative.PollEntry[] entries = [.. _held.Values.Select(handle => new ShellNative.PollEntry { Descriptor = handle, Events = ShellNative.PollIn })];
            _ = ShellNative.Poll(entries, (int)Math.Ceiling(limit.TotalMilliseconds));

            // One that ended would end every later wait at once.
            foreach ((int Pid, ulong Start) ended in _held.Where((_, index) => entries[index].Returned != 0).Select(held => held.Key).ToList())
            {
                ShellNative.Close(_held[ended]);
                _held.Remove(ended);
            }
        }

        public void Dispose()
        {
            foreach (int handle in _held.Values)
            {
                ShellNative.Close(handle);
            }
        }
    }
}
