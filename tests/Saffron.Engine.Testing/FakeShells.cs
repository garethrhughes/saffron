using Saffron.Contracts.Shells;
using Saffron.Core.Shells;

namespace Saffron.Engine.Testing;

/// <summary>Shells without a process (feature 0045): what was started and where, and what each one's session has in it as the test says.</summary>
public sealed class FakeShellHost : IShellHost
{
    private readonly Lock _gate = new();
    private readonly List<FakeShellProcess> _started = [];

    public bool IsSupported { get; set; } = true;

    public ShellAccount? Account { get; set; } = new(Path.GetTempPath(), "/bin/bash");

    /// <summary>What a start comes to in place of a shell.</summary>
    public ShellRefusal? Refuses { get; set; }

    /// <summary>Called as a shell starts, on the thread that starts it.</summary>
    public Action? Starting { get; set; }

    public ShellKind Kind { get; set; } = ShellKind.Bash;

    public IReadOnlyList<FakeShellProcess> Started
    {
        get
        {
            lock (_gate)
            {
                return [.. _started];
            }
        }
    }

    /// <summary>Folders some process works in.</summary>
    public HashSet<string> Used { get; } = new(StringComparer.Ordinal);

    public bool IsUsed(string folder) => Used.Contains(folder);

    public ShellAccount? ReadAccount() => Account;

    public ShellStartResult Start(ShellStart start)
    {
        Starting?.Invoke();
        if (Refuses is ShellRefusal reason)
        {
            return new ShellStartResult(null, reason);
        }

        FakeShellProcess process = new(start, Kind);
        lock (_gate)
        {
            _started.Add(process);
        }

        return new ShellStartResult(process, null);
    }
}

public sealed class FakeShellProcess(ShellStart start, ShellKind kind) : IShellProcess
{
    private readonly TaskCompletionSource _ending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly System.Collections.Concurrent.ConcurrentQueue<TimeSpan> _graces = new();

    public ShellStart Start { get; } = start;

    public ShellKind Kind { get; } = kind;

    /// <summary>What runs in its session besides itself.</summary>
    public IReadOnlyList<string> Programs { get; set; } = [];

    /// <summary>What is left when it is ended.</summary>
    public IReadOnlyList<string> CantEnd { get; set; } = [];

    public bool EndThrows { get; set; }

    /// <summary>The time it was given at each end that was asked for.</summary>
    public IReadOnlyList<TimeSpan> Graces => [.. _graces];

    /// <summary>How the shell itself ended; null while it runs.</summary>
    public ShellExit? Exit { get; set; }

    /// <summary>What its end waits for; without it, nothing.</summary>
    public Task MayEnd { get; set; } = Task.CompletedTask;

    /// <summary>Done as its end is asked for.</summary>
    public Task Ending => _ending.Task;

    public bool HasEnded { get; private set; }

    public int ForegroundGroup => 0;

    public IReadOnlyList<string> ReadPrograms() => Programs;

    public async Task<IReadOnlyList<string>> EndAsync(TimeSpan grace)
    {
        _graces.Enqueue(grace);
        _ending.TrySetResult();
        await MayEnd;
        HasEnded = true;
        if (EndThrows)
        {
            throw new IOException("planted");
        }

        if (CantEnd.Count == 0)
        {
            Programs = [];
            Exit ??= new ShellExit(ShellEndKind.Signalled, 1);
        }

        return CantEnd;
    }

    public ShellSignals Wait(bool wantsRoom, bool watches, TimeSpan? limit) => throw new NotSupportedException();

    public void Wake()
    {
    }

    public int Read(Span<byte> into) => throw new NotSupportedException();

    public int Write(ReadOnlySpan<byte> bytes) => throw new NotSupportedException();

    public void Resize(ShellSize size)
    {
    }

    public ShellPromptFacts ReadPrompt() => default;

    public ShellExit? ReadExit() => Exit;

    public void Dispose()
    {
    }
}

public sealed class FakeShellTerminals : IShellTerminals
{
    private readonly Lock _gate = new();
    private readonly List<FakeShellTerminal> _made = [];

    public IReadOnlyList<FakeShellTerminal> Made
    {
        get
        {
            lock (_gate)
            {
                return [.. _made];
            }
        }
    }

    /// <summary>Lets go of those made so far, for a test of what else holds them.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _made.Clear();
        }
    }

    /// <summary>What the tests of "Run again" come to in terminals made from now on.</summary>
    public ShellPlaced NewPlaced { get; set; } = new(ShellPlaceOutcome.Passed, 80);

    /// <summary>Called with each terminal before it is given to the engine.</summary>
    public Action<FakeShellTerminal>? Making { get; set; }

    public IShellTerminal Start(IShellProcess process, ShellTerminalStart start)
    {
        FakeShellTerminal terminal = new((FakeShellProcess)process, start) { Placed = NewPlaced };
        lock (_gate)
        {
            _made.Add(terminal);
        }

        Making?.Invoke(terminal);
        return terminal;
    }
}

/// <summary>A terminal that keeps what it was told. "Run again" comes to <see cref="Placed"/>.</summary>
public sealed class FakeShellTerminal(FakeShellProcess process, ShellTerminalStart start) : IShellTerminal
{
    private readonly Lock _gate = new();
    private readonly List<ShellPlacing> _placings = [];
    private readonly List<string> _told = [];

    public FakeShellProcess Process { get; } = process;

    public ShellExit? HowEnded { get; private set; }

    public bool IsScrollbackCut { get; private set; }

    public int Columns { get; private set; } = start.Size.Columns;

    public int ScrollbackLines { get; private set; } = start.ScrollbackLines;

    public ShellColours? Colours { get; private set; } = start.Colours;

    public ShellPlaced Placed { get; set; }

    public bool IsDisposed { get; private set; }

    /// <summary>Its session had ended when it was disposed: the other way round, a program that prints as it ends would wait.</summary>
    public bool EndedFirst { get; private set; }

    public IReadOnlyList<ShellPlacing> Placings
    {
        get
        {
            lock (_gate)
            {
                return [.. _placings];
            }
        }
    }

    public IReadOnlyList<string> Texts => [.. Placings.Select(placing => placing.Text).OfType<string>()];

    public IReadOnlyList<string> Told
    {
        get
        {
            lock (_gate)
            {
                return [.. _told];
            }
        }
    }

    public void End(ShellExit how)
    {
        HowEnded = how;
        start.Changed();
    }

    public void Cut()
    {
        IsScrollbackCut = true;
        start.Changed();
    }

    /// <summary>Called before a new limit is taken.</summary>
    public Action? Limiting { get; set; }

    /// <summary>Its close fails, as when its own thread never comes back.</summary>
    public bool CloseThrows { get; set; }

    public void LimitScrollback(int lines)
    {
        Limiting?.Invoke();
        ScrollbackLines = lines;
    }

    public async IAsyncEnumerable<ShellFrame> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        Tell("frames");
        yield break;
    }

    public async IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        Tell("speech");
        yield break;
    }

    public void UseColours(ShellColours colours) => Colours = colours;

    public void Resize(ShellSize size) => Columns = size.Columns;

    public void SetFocus(bool focused) => Tell("focus");

    public void SendKey(ShellKey key) => Tell("key");

    public void SendText(string text) => Tell("text");

    public void SendMouse(ShellMouse mouse) => Tell("mouse");

    public void SendWheel(int lines, int column, int row, ShellModifiers modifiers) => Tell("wheel");

    public Task<ShellPasteResult> PasteAsync(string text, CancellationToken cancellationToken) => Pasted("paste");

    public Task<ShellPasteResult> ConfirmPasteAsync(string question, CancellationToken cancellationToken) => Pasted("confirm");

    public void ScrollBy(int lines) => Tell("scroll");

    public void ScrollToLine(long layout, long line) => Tell("line");

    public void ScrollToEnd() => Tell("end");

    public void BeginSelection(ShellPoint at, ShellSelectionUnit unit) => Tell("begin");

    public void ExtendSelection(ShellPoint until) => Tell("extend");

    public void SelectAll() => Tell("all");

    public void ClearSelection() => Tell("clear");

    public Task<ShellSelectionText?> ReadSelectionAsync(long selection, ShellTextFor use, CancellationToken cancellationToken)
    {
        Tell("read");
        return Task.FromResult<ShellSelectionText?>(new ShellSelectionText("selected"));
    }

    public Task<ShellPlaced> PlaceAsync(ShellPlacing placing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _placings.Add(placing);
        }

        return Task.FromResult(Placed);
    }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        EndedFirst = Process.HasEnded;
        return CloseThrows ? ValueTask.FromException(new TimeoutException()) : ValueTask.CompletedTask;
    }

    private Task<ShellPasteResult> Pasted(string what)
    {
        Tell(what);
        return Task.FromResult<ShellPasteResult>(new ShellPasted());
    }

    private void Tell(string what)
    {
        lock (_gate)
        {
            _told.Add(what);
        }
    }
}
