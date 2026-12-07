using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Saffron.Testing;

/// <summary>
/// Issue #19: a test waits for a real process to end on the kernel's own signal, a pidfd that becomes readable when the
/// process exits, in place of looking at <c>/proc</c> again and again. The pidfd is opened while the process is known to
/// run, so a pid reused afterwards is never mistaken for it. <c>pidfd_open</c> needs glibc 2.36 or later (Ubuntu 24.04 has
/// 2.39) and Linux 5.3.
/// </summary>
[SupportedOSPlatform("linux")]
public static partial class ProcessExit
{
    private const string LibC = "libc";
    private const short PollIn = 0x001;
    private const short PollError = 0x008;
    private const short PollInvalid = 0x020;
    private const int NoSuchProcess = 3;
    private const int Interrupted = 4;
    private const int KillSignal = 9;

    /// <summary>A handle on <paramref name="pid"/> to wait for its end with; null when no such process is running now.</summary>
    public static ProcessExitHandle? Watch(int pid)
    {
        int descriptor = pidfd_open(pid, 0);
        if (descriptor >= 0)
        {
            return new ProcessExitHandle(descriptor);
        }

        int error = Marshal.GetLastPInvokeError();
        return error == NoSuchProcess ? null : throw new InvalidOperationException($"pidfd_open failed with errno {error}.");
    }

    /// <summary>
    /// A watch on every process whose command line holds <paramref name="tag"/> now, each opened while it still holds the
    /// tag, so a pid that ended and was reused is never watched.
    /// </summary>
    public static List<ProcessExitHandle> WatchTagged(string tag)
    {
        List<ProcessExitHandle> watched = [];
        foreach (int pid in Tagged(tag))
        {
            if (Watch(pid) is not ProcessExitHandle handle)
            {
                continue;
            }

            if (Holds(pid, tag))
            {
                watched.Add(handle);
            }
            else
            {
                handle.Dispose();
            }
        }

        return watched;
    }

    /// <summary>
    /// Kills every process whose command line holds <paramref name="tag"/>: a test's teardown, so a process it held is
    /// never left running when the test fails (corrections-log pattern 9). Through the pidfd, so never a reused pid.
    /// </summary>
    public static void KillTagged(string tag)
    {
        foreach (ProcessExitHandle handle in WatchTagged(tag))
        {
            using (handle)
            {
                handle.Kill();
            }
        }
    }

    /// <summary>The pids of processes, other than this one, whose command line holds <paramref name="tag"/>.</summary>
    public static List<int> Tagged(string tag)
    {
        List<int> found = [];
        foreach (string folder in Directory.EnumerateDirectories("/proc"))
        {
            if (int.TryParse(Path.GetFileName(folder), out int pid) && pid != Environment.ProcessId && Holds(pid, tag))
            {
                found.Add(pid);
            }
        }

        return found;
    }

    /// <summary>True when the command line of <paramref name="pid"/> holds <paramref name="tag"/> (a process that has ended has none).</summary>
    private static bool Holds(int pid, string tag)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/cmdline").Contains(tag, StringComparison.Ordinal);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Gone, or not ours.
            return false;
        }
    }

    /// <summary>Completes when every one of <paramref name="handles"/> has ended; fails when one has not within <paramref name="hangGuard"/>.</summary>
    public static Task WhenAllEndedAsync(IEnumerable<ProcessExitHandle> handles, TimeSpan hangGuard) =>
        Task.WhenAll(handles.Select(handle => handle.EndedAsync(hangGuard)));

    /// <summary>
    /// Blocks until the pidfd is readable (the process has exited) or <paramref name="milliseconds"/> pass; true when it
    /// exited. A poll cut short by a signal resumes with the time left. An invalid or failed descriptor throws.
    /// </summary>
    internal static bool PollEnded(int descriptor, int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        PollDescriptor entry = new() { Descriptor = descriptor, Events = PollIn };
        while (true)
        {
            int left = (int)Math.Max(0, until - Environment.TickCount64);
            entry.ReturnedEvents = 0;
            int ready = poll(ref entry, 1, left);
            if (ready > 0)
            {
                if ((entry.ReturnedEvents & (PollError | PollInvalid)) != 0)
                {
                    throw new InvalidOperationException($"poll reported events 0x{entry.ReturnedEvents:x} on the pidfd.");
                }

                return (entry.ReturnedEvents & PollIn) != 0;
            }

            if (ready == 0)
            {
                return false;
            }

            int error = Marshal.GetLastPInvokeError();
            if (error != Interrupted)
            {
                throw new InvalidOperationException($"poll failed with errno {error}.");
            }
        }
    }

    internal static void Close(int descriptor) => _ = close(descriptor);

    /// <summary>Sends SIGKILL through the pidfd; a process that has already ended is left as it is.</summary>
    internal static void Kill(int descriptor)
    {
        if (pidfd_send_signal(descriptor, KillSignal, IntPtr.Zero, 0) == 0)
        {
            return;
        }

        int error = Marshal.GetLastPInvokeError();
        if (error != NoSuchProcess)
        {
            throw new InvalidOperationException($"pidfd_send_signal failed with errno {error}.");
        }
    }

    [LibraryImport(LibC, EntryPoint = "pidfd_open", SetLastError = true)]
    private static partial int pidfd_open(int pid, uint flags);

    [LibraryImport(LibC, EntryPoint = "pidfd_send_signal", SetLastError = true)]
    private static partial int pidfd_send_signal(int descriptor, int signal, IntPtr info, uint flags);

    [LibraryImport(LibC, EntryPoint = "poll", SetLastError = true)]
    private static partial int poll(ref PollDescriptor descriptors, nuint count, int timeoutMilliseconds);

    [LibraryImport(LibC, EntryPoint = "close")]
    private static partial int close(int descriptor);

    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor
    {
        public int Descriptor;
        public short Events;
        public short ReturnedEvents;
    }
}

/// <summary>A process watched by <see cref="ProcessExit.Watch"/>.</summary>
[SupportedOSPlatform("linux")]
public sealed class ProcessExitHandle : IDisposable
{
    private readonly int _descriptor;
    private bool _closed;

    internal ProcessExitHandle(int descriptor) => _descriptor = descriptor;

    /// <summary>
    /// Completes when the process has exited (a zombie not yet reaped counts as ended). <paramref name="hangGuard"/> only
    /// turns a hang into a failure: nothing waits it out to let something catch up.
    /// </summary>
    public Task EndedAsync(TimeSpan hangGuard)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        return Task.Factory.StartNew(
            () =>
            {
                if (!ProcessExit.PollEnded(_descriptor, (int)hangGuard.TotalMilliseconds))
                {
                    throw new TimeoutException("The process did not end.");
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    /// <summary>Kills the process (SIGKILL); one that has already ended is left as it is.</summary>
    public void Kill()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        ProcessExit.Kill(_descriptor);
    }

    public void Dispose()
    {
        if (!_closed)
        {
            _closed = true;
            ProcessExit.Close(_descriptor);
        }
    }
}
