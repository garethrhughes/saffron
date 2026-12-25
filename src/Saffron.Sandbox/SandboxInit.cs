using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Saffron.Sandbox;

/// <summary>What of a sandbox has not ended.</summary>
internal enum LeftOver
{
    Nothing,

    /// <summary>It was held and killed, and is there still.</summary>
    Something,

    /// <summary>Nothing was held: there is no pidfd, or bwrap failed before it had made a process.</summary>
    NotKnown,
}

/// <summary>
/// The first process of one sandbox's pid namespace, held by a pidfd (issue #91). bwrap ends as soon as its program does, and only its own
/// death has the kernel end what the program left in the background: a commit's <c>git maintenance run --detach</c>, for one, can still be in
/// the middle of a change then. That first process has ended only when every process of the namespace has, which is when a command is over.
/// <para>
/// bwrap names it on <c>--info-fd</c> and holds the program back until <c>--block-fd</c> gives a byte or closes (both in 0.5.0), so it is there to
/// be held however short the program is. bwrap can fail before that, and the number be another process's by then: only a child of that bwrap is
/// taken, so bwrap must not be killed before Saffron has looked. The program goes on a closed pipe as on a byte. Neither descriptor reaches the
/// program. Where there is no pidfd (a kernel before 5.3), nothing is held: what was left may change files a moment longer, and a command stopped just
/// as it starts may run on.
/// </para>
/// </summary>
internal sealed partial class SandboxInit : IDisposable
{
    private const string LibC = "libc";
    private const int CloseOnExec = 0x80000;
    private const int SignalKill = 9;
    private const int Interrupted = 4;
    private const short Readable = 1;

    // The same numbers on every architecture; glibc has names for them only from 2.36.
    private const nint PidfdSendSignal = 424;
    private const nint PidfdOpen = 434;

    /// <summary>More than bwrap writes.</summary>
    private const int MostInfo = 4096;

    private readonly SafeFileHandle _info;
    private readonly SafeFileHandle _infoOfBwrap;
    private readonly SafeFileHandle _blockOfBwrap;
    private readonly SafeFileHandle _block;
    private readonly Lock _gate = new();
    private Task _opened = Task.CompletedTask;
    private SafeFileHandle? _process;
    private bool _isKilled;

    public SandboxInit()
    {
        (_info, _infoOfBwrap) = Pipe();
        (_blockOfBwrap, _block) = Pipe();
    }

    /// <summary>For tests: told before Saffron reads what bwrap names.</summary>
    public Action? Awaited { get; init; }

    /// <summary>For tests: told when bwrap has named the process, before it is looked at.</summary>
    public Action? Named { get; init; }

    /// <summary>For tests: told when the process is held and the program not yet let go.</summary>
    public Action? Held { get; init; }

    /// <summary>What bwrap is given.</summary>
    public IReadOnlyList<SafeFileHandle> Inherited => [_infoOfBwrap, _blockOfBwrap];

    public IReadOnlyList<string> Arguments =>
        ["--info-fd", Number(_infoOfBwrap), "--block-fd", Number(_blockOfBwrap)];

    /// <summary>bwrap was started: hold the process it names, then let the program go.</summary>
    /// <param name="bwrap">Its process number.</param>
    public void Started(int bwrap)
    {
        // bwrap has its own now. Its end of the first closes when it has written, or ends.
        _infoOfBwrap.Dispose();
        _blockOfBwrap.Dispose();
        _opened = Task.Factory.StartNew(() => Open(bwrap), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Ends every process of the sandbox. One told before the process is held ends it then.</summary>
    public void Kill()
    {
        lock (_gate)
        {
            _isKilled = true;
            if (_process is { IsClosed: false } process)
            {
                // One that has ended already is left as it is.
                _ = syscall(PidfdSendSignal, (int)process.DangerousGetHandle(), SignalKill, 0, 0);
            }
        }
    }

    /// <summary>Completes when the process has been looked for, and killed if <see cref="Kill"/> was called; or after <paramref name="most"/>, with false.</summary>
    public async Task<bool> LookedAsync(TimeSpan most)
    {
        await _opened.WaitAsync(most).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return _opened.IsCompleted;
    }

    /// <summary>
    /// Completes when every process of the sandbox has ended, or <paramref name="most"/> has passed. Called once bwrap has ended, so what it would
    /// have named is known.
    /// </summary>
    /// <param name="left">Told when something is left that has not ended yet.</param>
    public async Task<LeftOver> EndedAsync(TimeSpan most, Action? left)
    {
        await LookedAsync(most).ConfigureAwait(false);
        if (!_opened.IsCompleted || _process is not SafeFileHandle process)
        {
            return LeftOver.NotKnown;
        }

        if (HasEnded(process, 0))
        {
            return LeftOver.Nothing;
        }

        left?.Invoke();
        return await Task.Factory.StartNew(() => HasEnded(process, (int)most.TotalMilliseconds), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
            .ConfigureAwait(false) ? LeftOver.Nothing : LeftOver.Something;
    }

    /// <summary>The first process's number, from what bwrap wrote; null when it wrote none, having failed before.</summary>
    internal static int? ProcessIn(string info) =>
        ChildPid().Match(info) is { Success: true } found && int.TryParse(found.Groups["pid"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 1 ? pid : null;

    /// <summary>Not before the process has been looked for: that uses all of these.</summary>
    public void Dispose() => _opened.ContinueWith(_ => Close(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private void Close()
    {
        lock (_gate)
        {
            _process?.Dispose();
        }

        _info.Dispose();
        _infoOfBwrap.Dispose();
        _blockOfBwrap.Dispose();
        _block.Dispose();
    }

    private void Open(int bwrap)
    {
        Awaited?.Invoke();
        int? named = ProcessIn(Written());
        Named?.Invoke();
        SafeFileHandle? process = named is int pid ? ChildOf(bwrap, pid) : null;
        lock (_gate)
        {
            _process = process;
        }

        Held?.Invoke();
        lock (_gate)
        {
            if (_isKilled)
            {
                Kill();
                return;
            }

            try
            {
                RandomAccess.Write(_block, [1], 0);
            }
            catch (IOException)
            {
                // bwrap ended before its program: nobody reads.
            }
        }
    }

    /// <summary>The process held, when it is a child of <paramref name="parent"/>: asked once it is held, so the answer is about that one.</summary>
    internal static SafeFileHandle? ChildOf(int parent, int pid)
    {
        if ((int)syscall(PidfdOpen, pid, 0, 0, 0) is not (>= 0 and int descriptor))
        {
            return null;
        }

        SafeFileHandle process = new(descriptor, ownsHandle: true);
        if (SystemProcessTable.ParentIn("/proc", (uint)pid) == (uint)parent)
        {
            return process;
        }

        process.Dispose();
        return null;
    }

    private string Written()
    {
        byte[] bytes = new byte[MostInfo];
        int length = 0;
        try
        {
            while (length < bytes.Length && RandomAccess.Read(_info, bytes.AsSpan(length), 0) is > 0 and int read)
            {
                length += read;
            }
        }
        catch (IOException)
        {
            // As if it had written nothing more.
        }

        return Encoding.UTF8.GetString(bytes, 0, length);
    }

    private static bool HasEnded(SafeFileHandle process, int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        PollEntry entry = new() { Descriptor = (int)process.DangerousGetHandle(), Events = Readable };
        while (true)
        {
            int ready = poll(ref entry, 1, (int)Math.Max(0, until - Environment.TickCount64));
            if (ready >= 0 || Marshal.GetLastPInvokeError() != Interrupted)
            {
                return ready > 0 && (entry.Returned & Readable) != 0;
            }
        }
    }

    private static (SafeFileHandle Read, SafeFileHandle Write) Pipe()
    {
        Span<int> ends = stackalloc int[2];
        return pipe2(ends, CloseOnExec) == 0
            ? (new SafeFileHandle(ends[0], ownsHandle: true), new SafeFileHandle(ends[1], ownsHandle: true))
            : throw new IOException("No pipe could be made (errno " + Marshal.GetLastPInvokeError().ToString(CultureInfo.InvariantCulture) + ").");
    }

    private static string Number(SafeFileHandle handle) => ((int)handle.DangerousGetHandle()).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex("\"child-pid\"\\s*:\\s*(?<pid>[0-9]+)\\s*[,}]", RegexOptions.CultureInvariant)]
    private static partial Regex ChildPid();

    // syscall(2) is variadic: integers go in the same registers either way on x86-64 and AArch64 Linux.
    [LibraryImport(LibC, EntryPoint = "syscall", SetLastError = true)]
    private static partial nint syscall(nint number, nint first, nint second, nint third, nint fourth);

    [LibraryImport(LibC, EntryPoint = "pipe2", SetLastError = true)]
    private static partial int pipe2(Span<int> ends, int flags);

    [LibraryImport(LibC, EntryPoint = "poll", SetLastError = true)]
    private static partial int poll(ref PollEntry entry, nuint count, int milliseconds);

    [StructLayout(LayoutKind.Sequential)]
    private struct PollEntry
    {
        public int Descriptor;
        public short Events;
        public short Returned;
    }
}
