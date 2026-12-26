using System.Globalization;
using Saffron.Contracts.Shells;
using Saffron.Core.Diagnostics;
using Saffron.Core.Shells;
using Saffron.Platform.Linux.Processes;

namespace Saffron.Platform.Linux.Shells;

/// <summary>One shell on Linux: its terminal's master side, a handle on it, and its session.</summary>
/// <param name="process">A handle on the shell, which can be waited on and never comes to mean another.</param>
/// <param name="program">The file it was started from.</param>
/// <param name="leaveUnreaped">Takes the shell's number when its session isn't empty yet as this is let go.</param>
internal sealed class LinuxShellProcess(int master, int pid, int process, int waker, ShellKind kind, FolderId program, TimeProvider time, Action<int> leaveUnreaped) : IShellProcess
{
    private readonly Lock _gate = new();
    private bool _isHungUp;
    private bool _isClosed;
    private bool _isReaped;

    public ShellKind Kind => kind;

    /// <summary>For tests, which watch what they started.</summary>
    internal int Pid => pid;

    public int ForegroundGroup => ShellNative.ForegroundGroup(master);

    public ShellSignals Wait(bool wantsRoom, bool watches, TimeSpan? limit)
    {
        Span<ShellNative.PollEntry> entries = stackalloc ShellNative.PollEntry[3];
        entries[0] = new() { Descriptor = waker, Events = ShellNative.PollIn };

        // A negative descriptor is passed over. A terminal nobody has would end every wait at once: it is read again now and then instead.
        entries[1] = new() { Descriptor = watches ? process : -1, Events = ShellNative.PollIn };
        entries[2] = new() { Descriptor = watches && !_isHungUp ? master : -1, Events = (short)(ShellNative.PollIn | (wantsRoom ? ShellNative.PollOut : 0)) };
        int milliseconds = limit is TimeSpan most ? (int)Math.Min(Math.Ceiling(most.TotalMilliseconds), int.MaxValue) : -1;
        if (ShellNative.Poll(entries, milliseconds) <= 0)
        {
            return ShellSignals.None;
        }

        ShellSignals signals = ShellSignals.None;
        if (entries[0].Returned != 0)
        {
            ShellNative.ClearWaker(waker);
            signals |= ShellSignals.Woken;
        }

        signals |= entries[1].Returned != 0 ? ShellSignals.Ended : 0;
        signals |= (entries[2].Returned & ShellNative.PollIn) != 0 ? ShellSignals.Output : 0;
        signals |= (entries[2].Returned & ShellNative.PollOut) != 0 ? ShellSignals.Room : 0;
        signals |= (entries[2].Returned & (ShellNative.PollHangup | ShellNative.PollError)) != 0 ? ShellSignals.HungUp : 0;
        return signals;
    }

    public void Wake()
    {
        lock (_gate)
        {
            if (!_isClosed)
            {
                ShellNative.Wake(waker);
            }
        }
    }

    public int Read(Span<byte> into)
    {
        int read = ShellNative.Read(master, into);
        _isHungUp = read < 0;
        return read;
    }

    public int Write(ReadOnlySpan<byte> bytes) => ShellNative.Write(master, bytes);

    public void Resize(ShellSize size) => ShellNative.Resize(master, size.Columns, size.Rows);

    public ShellPromptFacts ReadPrompt() => new ShellPromptFacts(
        ShellHasTerminal: ForegroundGroup == pid,
        IsStartedProgram: RunsStartedProgram(),
        IsLineEditor: ShellNative.IsLineEditor(master),
        HasUnreadInput: ShellNative.HasUnreadInput(master),
        Folder: ShellNative.FolderAt(Path("cwd"))) with
    {
        IsBusy = !ProcFsProcessInspector.IsAsleep(pid),
    };

    public ShellExit? ReadExit() => ShellNative.ReadEnd(pid) switch
    {
        null => null,
        (null, _) => new ShellExit(ShellEndKind.Unknown, null),
        (int code, bool isSignal) => new ShellExit(isSignal ? ShellEndKind.Signalled : ShellEndKind.Exited, code),
    };

    public IReadOnlyList<string> ReadPrograms()
    {
        lock (_gate)
        {
            // Without the shell, unless it has become another program. One that ended isn't in the session's living.
            return _isReaped ? [] : [.. ProcFsProcessInspector.LivingInSession(pid).Where(found => found.Pid != pid || !RunsStartedProgram()).Select(NameOf).OfType<string>()];
        }
    }

    public async Task<IReadOnlyList<string>> EndAsync(TimeSpan grace)
    {
        lock (_gate)
        {
            if (_isReaped)
            {
                return [];
            }
        }

        IReadOnlyList<ProcessFacts> left = await Task.Factory
            .StartNew(() => ShellSession.End(pid, grace, time), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
        return [.. left.Select(found => NameOf(found) ?? string.Empty)];
    }

    /// <summary>Closes the terminal, which hangs up whatever still has it, and lets the shell's number go once nothing of its session is left.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_isClosed)
            {
                return;
            }

            _isClosed = true;
            ShellNative.Close(master);
            ShellNative.Close(process);
            ShellNative.Close(waker);
            _isReaped = TryReap(pid);
        }

        if (!_isReaped)
        {
            leaveUnreaped(pid);
        }
    }

    /// <summary>True when the shell has ended, its session is empty and its number was let go.</summary>
    internal static bool TryReap(int pid)
    {
        if (ShellNative.ReadEnd(pid) is null || ProcFsProcessInspector.LivingInSession(pid).Count > 0)
        {
            return false;
        }

        ShellNative.Reap(pid);
        return true;
    }

    private bool RunsStartedProgram() => ShellNative.FileAt(Path("exe")) == program;

    private string Path(string part) => string.Create(CultureInfo.InvariantCulture, $"/proc/{pid}/{part}");

    /// <summary>As the system has it: at most 15 bytes, the program's to choose. Null when it has gone.</summary>
    private static string? NameOf(ProcessFacts found)
    {
        try
        {
            return File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{found.Pid}/comm")).TrimEnd('\n');
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
