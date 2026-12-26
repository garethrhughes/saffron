using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Shells;

namespace Saffron.Terminal.Tests;

/// <summary>
/// A shell of the test's own with no process behind it: what it prints, what it has room for, and what the system would say of its prompt are the test's to set, and what is written to it is kept.
/// </summary>
internal sealed class ScriptedProcess : IShellProcess
{
    private readonly object _gate = new();
    private readonly Queue<byte[]> _output = new();
    private readonly List<byte> _written = [];
    private readonly List<(Func<string, bool> IsMet, TaskCompletionSource<string> Seen)> _waits = [];
    private readonly TaskCompletionSource _rests = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _room = int.MaxValue;
    private bool _isWoken;
    private ShellExit? _exit;

    public ShellKind Kind { get; init; } = ShellKind.Bash;

    /// <summary>What the system says of the prompt: at first, that all is well.</summary>
    public ShellPromptFacts Prompt { get; set; } = new(true, true, true, false, new FolderId(1, 2));

    public int ForegroundGroup { get; set; } = 100;

    public List<ShellSize> Sizes { get; } = [];

    public bool IsDisposed { get; private set; }

    /// <summary>Called as the terminal reads, before it is given what there is.</summary>
    public Action? Reading { get; set; }

    /// <summary>Called as the terminal writes, before anything is taken.</summary>
    public Action? Writing { get; set; }

    /// <summary>From here on <see cref="Rests"/> tells of the next wait.</summary>
    public bool TellsOfRest { get; set; }

    /// <summary>The terminal waits with nothing to wait for but a signal: it takes no time at all until one comes.</summary>
    public Task Rests => _rests.Task.WaitAsync(TimeSpan.FromSeconds(20));

    /// <summary>The pieces of output that wait to be read.</summary>
    public int Unread
    {
        get
        {
            lock (_gate)
            {
                return _output.Count;
            }
        }
    }

    public string Written
    {
        get
        {
            lock (_gate)
            {
                return Encoding.UTF8.GetString([.. _written]);
            }
        }
    }

    public void Print(string output) => Change(() => _output.Enqueue(Encoding.UTF8.GetBytes(output)));

    /// <summary>How many more bytes it takes before it is full.</summary>
    public void MakeRoom(int bytes) => Change(() => _room = bytes);

    public void Finish(ShellExit exit) => Change(() => _exit = exit);

    /// <summary>Everything written to it, once that is <paramref name="text"/>'s end.</summary>
    public Task<string> WrittenUntil(string text) => WrittenUntil(written => written.EndsWith(text, StringComparison.Ordinal));

    public Task<string> WrittenUntil(Func<string, bool> isMet)
    {
        TaskCompletionSource<string> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _waits.Add((isMet, seen));
            CheckWaits();
        }

        return seen.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    public ShellSignals Wait(bool wantsRoom, bool watches, TimeSpan? limit)
    {
        lock (_gate)
        {
            ShellSignals now;
            while ((now = Now(wantsRoom, watches)) == ShellSignals.None)
            {
                if (TellsOfRest && limit is null)
                {
                    _rests.TrySetResult();
                }

                if (!Monitor.Wait(_gate, limit ?? Timeout.InfiniteTimeSpan))
                {
                    return ShellSignals.None;
                }
            }

            _isWoken = false;
            return now;
        }
    }

    public void Wake() => Change(() => _isWoken = true);

    public int Read(Span<byte> into)
    {
        Reading?.Invoke();
        lock (_gate)
        {
            if (!_output.TryDequeue(out byte[]? next))
            {
                return 0;
            }

            next.CopyTo(into);
            return next.Length;
        }
    }

    public int Write(ReadOnlySpan<byte> bytes)
    {
        Writing?.Invoke();
        lock (_gate)
        {
            int taken = Math.Min(bytes.Length, _room);
            _room -= _room == int.MaxValue ? 0 : taken;
            _written.AddRange(bytes[..taken]);
            CheckWaits();
            return taken;
        }
    }

    public void Resize(ShellSize size) => Sizes.Add(size);

    /// <summary>Called as the prompt is asked about, before the answer is given.</summary>
    public Action? Asked { get; set; }

    public ShellPromptFacts ReadPrompt()
    {
        Asked?.Invoke();
        return Prompt;
    }

    public ShellExit? ReadExit()
    {
        lock (_gate)
        {
            return _exit;
        }
    }

    public IReadOnlyList<string> ReadPrograms() => [];

    public Task<IReadOnlyList<string>> EndAsync(TimeSpan grace) => Task.FromResult<IReadOnlyList<string>>([]);

    public void Dispose() => IsDisposed = true;

    private ShellSignals Now(bool wantsRoom, bool watches) =>
        (_isWoken ? ShellSignals.Woken : 0)
        | (watches && _output.Count > 0 ? ShellSignals.Output : 0)
        | (watches && _exit is not null ? ShellSignals.Ended : 0)
        | (watches && wantsRoom && _room > 0 ? ShellSignals.Room : 0);

    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
            Monitor.PulseAll(_gate);
        }
    }

    private void CheckWaits()
    {
        string written = Encoding.UTF8.GetString([.. _written]);
        foreach ((_, TaskCompletionSource<string> seen) in _waits.Where(wait => wait.IsMet(written)))
        {
            seen.TrySetResult(written);
        }
    }
}
