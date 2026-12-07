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

    [LibraryImport(LibC, EntryPoint = "pidfd_open", SetLastError = true)]
    private static partial int pidfd_open(int pid, uint flags);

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

    public void Dispose()
    {
        if (!_closed)
        {
            _closed = true;
            ProcessExit.Close(_descriptor);
        }
    }
}
