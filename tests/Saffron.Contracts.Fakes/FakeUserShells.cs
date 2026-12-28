using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The user's shells for the fixtures and the UI's tests (feature 0045): tabs in memory, no process and no terminal. Opening gives an empty screen; <see cref="Show"/> puts a frame or lines on
/// it, and everything the user does is kept in <see cref="Acts"/>, in order. What a call comes to can be set once, before it (<see cref="NextOpen"/> and the like).
/// </summary>
public sealed class FakeUserShells(TimeProvider? time = null) : IUserShells, IShellScreens
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<ShellId, Shell> _shells = [];
    private readonly Dictionary<ThreadId, ThreadShells> _threads = [];
    private readonly List<ShellAct> _acts = [];
    private readonly List<ShellOpenRequest> _opens = [];
    private readonly List<RunAgainRequest> _runAgains = [];
    private long _lastShell;
    private long _lastSelection;

    /// <summary>Something the user did in a shell, as the view gave it.</summary>
    public abstract record ShellAct(ShellId Shell);

    public sealed record KeySent(ShellId Shell, ShellKey Key) : ShellAct(Shell);

    public sealed record TextSent(ShellId Shell, string Text) : ShellAct(Shell);

    public sealed record MouseSent(ShellId Shell, ShellMouse Mouse) : ShellAct(Shell);

    public sealed record WheelSent(ShellId Shell, int Lines, int Column, int Row, ShellModifiers Modifiers) : ShellAct(Shell);

    /// <param name="Confirmed">The user said yes to a question about it first.</param>
    public sealed record TextPasted(ShellId Shell, string Text, bool Confirmed) : ShellAct(Shell);

    public sealed record FocusSet(ShellId Shell, bool Focused) : ShellAct(Shell);

    public sealed record Resized(ShellId Shell, ShellSize Size) : ShellAct(Shell);

    public sealed record Scrolled(ShellId Shell, long TopLine) : ShellAct(Shell);

    public bool IsSupported { get; set; } = true;

    /// <summary>What the next <see cref="OpenAsync"/> comes to in place of a shell, once.</summary>
    public ShellOpenResult? NextOpen { get; set; }

    /// <summary>What the next <see cref="RunAgainAsync"/> comes to, once; without it the command is placed in the shell shown, or in a new one.</summary>
    public RunAgainResult? NextRunAgain { get; set; }

    /// <summary>The next paste asks first, once, as with brackets off.</summary>
    public bool NextPasteAsks { get; set; }

    /// <summary>What the next <see cref="CloseAsync"/> that ends a shell couldn't end, once.</summary>
    public ShellPrograms NextStillRunning { get; set; } = ShellPrograms.None;

    /// <summary>While set, a close waits for it, as when a shell's end takes long.</summary>
    public Task? CloseTakes { get; set; }

    /// <summary>While set, an opened shell and a command put on a prompt come only after it.</summary>
    public Task? StartTakes { get; set; }

    public ShellColours? Colours { get; private set; }

    public IReadOnlyList<ShellAct> Acts => Copy(_acts);

    public IReadOnlyList<ShellOpenRequest> Opens => Copy(_opens);

    public IReadOnlyList<RunAgainRequest> RunAgains => Copy(_runAgains);

    /// <summary>What each <see cref="OpenAsync"/> and <see cref="RunAgainAsync"/> can be ended by.</summary>
    public IReadOnlyList<CancellationToken> Tokens => Copy(_tokens);

    private readonly List<CancellationToken> _tokens = [];

    private List<T> Copy<T>(List<T> list)
    {
        lock (_gate)
        {
            return [.. list];
        }
    }

    /// <summary>A frame whose rows are <paramref name="lines"/> in the plain look, at the end of what there is; the rest is blank. A character outside printable ASCII is taken to be one cell wide.</summary>
    public static ShellFrame FrameOf(ShellSize size, params string[] lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ShellRow[] rows = [.. Enumerable.Range(0, size.Rows).Select(row => row < lines.Length ? RowOf(lines[row]) : ShellRow.Blank)];
        return new ShellFrame(size, Layout: 1, FirstLine: 0, TopLine: 0, EndLine: size.Rows, [.. rows], Cursor: null, Selection: null);
    }

    public static ShellRow RowOf(string text, ShellStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ShellStyle look = style ?? ShellStyle.Plain;
        ImmutableArray<ShellRun>.Builder runs = ImmutableArray.CreateBuilder<ShellRun>();
        int column = 0;
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            bool plain = IsPlain(element);
            if (plain && runs.Count > 0 && IsPlain(runs[^1].Text))
            {
                ShellRun last = runs[^1];
                runs[^1] = last with { Cells = last.Cells + 1, Text = last.Text + element };
            }
            else
            {
                runs.Add(new ShellRun(column, 1, element, look));
            }

            column++;
        }

        return new ShellRow(runs.ToImmutable());
    }

    private static bool IsPlain(string text) => text.All(c => c is >= ' ' and <= '~');

    /// <summary>Puts <paramref name="frame"/> on the shell's screen.</summary>
    public void Show(ShellId shell, ShellFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            _shells[shell].SetFrame(frame);
        }
    }

    /// <summary>Changes what the shell's screen shows now.</summary>
    public void Show(ShellId shell, Func<ShellFrame, ShellFrame> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            _shells[shell].SetFrame(change(_shells[shell].Frame));
        }
    }

    /// <summary>Puts <paramref name="lines"/> on the shell's screen, keeping the row objects of lines that are the same.</summary>
    public void Show(ShellId shell, params string[] lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        lock (_gate)
        {
            Shell held = _shells[shell];
            ShellFrame next = FrameOf(held.Frame.Size, lines);
            ImmutableArray<ShellRow> before = held.Frame.Rows;
            held.SetFrame(next with { Rows = [.. next.Rows.Select((row, index) => index < before.Length && before[index].Runs.SequenceEqual(row.Runs) ? before[index] : row)] });
        }
    }

    public void Speak(ShellId shell, ShellSpoken spoken)
    {
        lock (_gate)
        {
            Shell held = _shells[shell];
            held.Spoken = spoken;
            held.Speech.Publish(spoken);
        }
    }

    /// <summary>What runs in the shell besides itself, for closing, deleting and quitting.</summary>
    public void SetPrograms(ShellId shell, params string[] names)
    {
        lock (_gate)
        {
            _shells[shell].Programs = [.. names];
        }
    }

    /// <summary>The text a selection has, until the next frame with another <see cref="ShellSelection.Id"/>.</summary>
    public void SetSelectionText(ShellId shell, string text)
    {
        lock (_gate)
        {
            _shells[shell].SelectionText = text;
        }
    }

    /// <summary>The shell ended, or its tab changed in another way.</summary>
    public void Change(ShellId shell, Func<ShellTab, ShellTab> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            Shell held = _shells[shell];
            held.Tab = change(held.Tab);
            Of(held.Thread).Publish();
        }
    }

    public void End(ShellId shell, ShellEndKind kind = ShellEndKind.Exited, int? code = 0) =>
        Change(shell, tab => tab with { End = new ShellEnd(kind, code, _time.GetUtcNow()) });

    /// <summary>As when the thread is deleted: its shells are gone and its streams end.</summary>
    public void RemoveThread(ThreadId thread)
    {
        lock (_gate)
        {
            ThreadShells shells = Of(thread);
            foreach (Shell shell in shells.Open.ToList())
            {
                Remove(shell);
            }

            shells.Feed.Complete();
        }
    }

    public IAsyncEnumerable<ShellTabs> ObserveAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ThreadShells shells = Of(thread);
            return shells.Feed.ReadAsync(shells.Tabs, cancellationToken);
        }
    }

    public async Task<ShellOpenResult> OpenAsync(ShellOpenRequest request, CancellationToken cancellationToken)
    {
        if (StartTakes is { } takes)
        {
            await takes.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await OpenNowAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private Task<ShellOpenResult> OpenNowAsync(ShellOpenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _opens.Add(request);
            _tokens.Add(cancellationToken);
            if (NextOpen is { } set)
            {
                NextOpen = null;
                return Task.FromResult(set);
            }

            return Task.FromResult(Open(request.Thread, request.Size, request.Folder?.Choice == ShellFolderChoice.Home));
        }
    }

    private ShellOpenResult Open(ThreadId thread, ShellSize size, bool home)
    {
        ThreadShells shells = Of(thread);
        ShellRefusal? refused = !IsSupported ? ShellRefusal.NotSupported
            : shells.Open.Count >= ShellLimits.MostInThread ? ShellRefusal.TooManyInThread
            : _shells.Count >= ShellLimits.MostInAll ? ShellRefusal.TooManyInAll
            : null;
        if (refused is { } reason)
        {
            return new ShellRefused(reason);
        }

        ShellId id = new(++_lastShell);
        Shell shell = new(_gate, thread, new ShellTab(id, ++shells.LastNumber, home ? "~" : "~/project") { InHomeFolder = home }, FrameOf(size));
        _shells.Add(id, shell);
        shells.Open.Add(shell);
        shells.Publish();
        return new ShellOpened(id);
    }

    /// <summary>The closes asked for without leave to end programs.</summary>
    public IReadOnlyList<ShellId> Closes => Copy(_closes);

    private readonly List<ShellId> _closes = [];

    public async Task<ShellCloseResult> CloseAsync(ShellId shell, bool endPrograms, CancellationToken cancellationToken)
    {
        if (!endPrograms)
        {
            lock (_gate)
            {
                _closes.Add(shell);
            }
        }

        if (CloseTakes is { } takes)
        {
            await takes.ConfigureAwait(false);
        }

        return Close(shell, endPrograms);
    }

    private ShellCloseResult Close(ShellId shell, bool endPrograms)
    {
        lock (_gate)
        {
            if (!_shells.TryGetValue(shell, out Shell? held))
            {
                return new ShellClosed(ShellPrograms.None);
            }

            if (!endPrograms && held.Tab.IsRunning && held.Programs.Count > 0)
            {
                return new ShellCloseAsks(Named(held.Programs));
            }

            Remove(held);
            Of(held.Thread).Publish();
            ShellPrograms left = NextStillRunning;
            NextStillRunning = ShellPrograms.None;
            return new ShellClosed(left);
        }
    }

    private void Remove(Shell shell)
    {
        _shells.Remove(shell.Tab.Id);
        Of(shell.Thread).Open.Remove(shell);
        shell.Frames.Complete();
        shell.Speech.Complete();
    }

    /// <summary>What a look at what runs waits for.</summary>
    public Task? LookTakes { get; set; }

    /// <summary>What the end of them all waits for.</summary>
    public Task? CloseAllTakes { get; set; }

    public async Task<ShellsRunning> ReadRunningAsync(ThreadId? thread, CancellationToken cancellationToken)
    {
        await (LookTakes ?? Task.CompletedTask).ConfigureAwait(false);
        lock (_gate)
        {
            List<Shell> running = [.. _shells.Values.Where(shell => shell.Tab.IsRunning && (thread is null || shell.Thread == thread))];
            return new ShellsRunning(running.Count, Named([.. running.SelectMany(shell => shell.Programs)]));
        }
    }

    /// <summary>How often Saffron ended them all, as it quit.</summary>
    public int ClosedAll { get; private set; }

    public async Task<ShellPrograms> CloseAllAsync(CancellationToken cancellationToken)
    {
        await (CloseAllTakes ?? Task.CompletedTask).ConfigureAwait(false);
        lock (_gate)
        {
            ClosedAll++;
            foreach (Shell shell in _shells.Values.ToArray())
            {
                Remove(shell);
                Of(shell.Thread).Publish();
            }

            ShellPrograms left = NextStillRunning;
            NextStillRunning = ShellPrograms.None;
            return left;
        }
    }

    private static ShellPrograms Named(IReadOnlyList<string> names)
    {
        string[] distinct = [.. names.Distinct(StringComparer.Ordinal).Take(ShellPrograms.MostNamed)];
        return new ShellPrograms(distinct, names.Count(name => !distinct.Contains(name)));
    }

    public async Task<RunAgainResult> RunAgainAsync(RunAgainRequest request, CancellationToken cancellationToken)
    {
        if (StartTakes is { } takes)
        {
            await takes.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await RunAgainNowAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private Task<RunAgainResult> RunAgainNowAsync(RunAgainRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _runAgains.Add(request);
            _tokens.Add(cancellationToken);
            if (NextRunAgain is { } set)
            {
                NextRunAgain = null;
                return Task.FromResult(set);
            }

            if (request.Shown is { } shown && _shells.TryGetValue(shown, out Shell? held) && held.Thread == request.Thread && held.Tab.IsRunning)
            {
                return Task.FromResult<RunAgainResult>(new RunAgainPlaced(shown));
            }

            return Task.FromResult<RunAgainResult>(Open(request.Thread, request.Size, home: false) switch
            {
                ShellOpened opened => new RunAgainPlaced(opened.Shell),
                ShellRefused refused => new RunAgainRefused(RunAgainRefusal.NoShell, Copy: null, refused.Reason),
                _ => throw new InvalidOperationException("Open gives a shell or a refusal."),
            });
        }
    }

    public IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _shells.TryGetValue(shell, out Shell? held) ? FramesOf(held, cancellationToken) : AsyncEnumerable.Empty<ShellFrame>();
        }
    }

    /// <summary>The stream of its pictures ends with an error at the next one; the shell runs on.</summary>
    public void FailFrames(ShellId shell)
    {
        lock (_gate)
        {
            _shells[shell].FramesFail = true;
            _shells[shell].Frames.Publish(_shells[shell].Frame);
        }
    }

    /// <summary>After <see cref="FailFrames"/>: who asks for the pictures from now on gets them.</summary>
    public void ShowFramesAgain(ShellId shell)
    {
        lock (_gate)
        {
            _shells[shell].FramesFail = false;
        }
    }

    private static async IAsyncEnumerable<ShellFrame> FramesOf(Shell shell, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (ShellFrame frame in shell.Frames.ReadAsync(() => shell.Frame, cancellationToken).ConfigureAwait(false))
        {
            if (shell.FramesFail)
            {
                throw new InvalidDataException();
            }

            yield return frame;
        }
    }

    public IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _shells.TryGetValue(shell, out Shell? held) ? held.Speech.ReadAsync(() => held.Spoken, cancellationToken) : AsyncEnumerable.Empty<ShellSpoken>();
        }
    }

    public void UseColours(ShellColours colours) => Colours = colours;

    public void Resize(ShellId shell, ShellSize size) => Act(new Resized(shell, size), held =>
    {
        ImmutableArray<ShellRow> rows = [.. held.Frame.Rows.Take(size.Rows), .. Enumerable.Repeat(ShellRow.Blank, Math.Max(0, size.Rows - held.Frame.Rows.Length))];
        held.SetFrame(held.Frame with { Size = size, Layout = held.Frame.Layout + 1, Rows = rows, EndLine = held.Frame.TopLine + size.Rows, Selection = null });
    });

    public void SetFocus(ShellId shell, bool focused) => Act(new FocusSet(shell, focused));

    // As the engine: on the ordinary screen it scrolls, and is no key of the program's.
    public void SendKey(ShellId shell, ShellKey key)
    {
        bool isAlternate;
        lock (_gate)
        {
            isAlternate = _shells.TryGetValue(shell, out Shell? held) && held.Frame.IsAlternate;
        }

        if (!key.Scrolls || isAlternate)
        {
            Act(new KeySent(shell, key));
            return;
        }

        ScrollTo(shell, held => key.Name switch
        {
            ShellKeyName.PageUp => held.Frame.TopLine - (held.Frame.Size.Rows - 1),
            ShellKeyName.PageDown => held.Frame.TopLine + held.Frame.Size.Rows - 1,
            ShellKeyName.Home => 0,
            _ => long.MaxValue,
        });
    }

    public void SendText(ShellId shell, string text) => Act(new TextSent(shell, text));

    public void SendMouse(ShellId shell, ShellMouse mouse) => Act(new MouseSent(shell, mouse));

    public void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers) => Act(new WheelSent(shell, lines, column, row, modifiers));

    public Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            if (!_shells.TryGetValue(shell, out Shell? held) || !held.Tab.IsRunning)
            {
                return Refused(ShellPasteRefusal.Ended);
            }

            if (text.Length is 0 or > ShellLimits.MostPasteCharacters)
            {
                return Refused(text.Length == 0 ? ShellPasteRefusal.Empty : ShellPasteRefusal.TooLong);
            }

            if (NextPasteAsks)
            {
                NextPasteAsks = false;
                held.PasteAsked = text;
                return Task.FromResult<ShellPasteResult>(new ShellPasteAsks(PasteQuestion, text));
            }

            _acts.Add(new TextPasted(shell, text, Confirmed: false));
            return Task.FromResult<ShellPasteResult>(new ShellPasted());
        }
    }

    public const string PasteQuestion = "paste";

    public Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_shells.TryGetValue(shell, out Shell? held) || !held.Tab.IsRunning)
            {
                return Refused(ShellPasteRefusal.Ended);
            }

            if (question != PasteQuestion || held.PasteAsked is not { } text)
            {
                return Refused(ShellPasteRefusal.ProgramChanged);
            }

            held.PasteAsked = null;
            _acts.Add(new TextPasted(shell, text, Confirmed: true));
            return Task.FromResult<ShellPasteResult>(new ShellPasted());
        }
    }

    private static Task<ShellPasteResult> Refused(ShellPasteRefusal reason) => Task.FromResult<ShellPasteResult>(new ShellPasteRefused(reason));

    public void ScrollBy(ShellId shell, int lines) => ScrollTo(shell, held => held.Frame.TopLine + lines);

    public void ScrollToLine(ShellId shell, long layout, long line) => ScrollTo(shell, held => held.Frame.Layout == layout ? line : held.Frame.TopLine);

    public void ScrollToEnd(ShellId shell) => ScrollTo(shell, _ => long.MaxValue);

    /// <summary>Moves the view's place; the rows stay as a test showed them.</summary>
    private void ScrollTo(ShellId shell, Func<Shell, long> top)
    {
        lock (_gate)
        {
            if (_shells.TryGetValue(shell, out Shell? held))
            {
                ShellFrame frame = held.Frame;
                long line = Math.Clamp(top(held), frame.FirstLine, Math.Max(frame.FirstLine, frame.EndLine - frame.Size.Rows));
                _acts.Add(new Scrolled(shell, line));
                held.SetFrame(frame with { TopLine = line });
            }
        }
    }

    public void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit) => Select(shell, held =>
    {
        held.SelectionStart = at;
        return unit == ShellSelectionUnit.Character ? null : (at with { Column = 0 }, at with { Column = held.Frame.Size.Columns });
    });

    public void ExtendSelection(ShellId shell, ShellPoint until) => Select(shell, held => held.SelectionStart is not { } from || from == until ? null
        : (from.Line, from.Column).CompareTo((until.Line, until.Column)) < 0 ? (from, until) : (until, from));

    public void SelectAll(ShellId shell) => Select(shell, held =>
        (new ShellPoint(held.Frame.Layout, held.Frame.FirstLine, 0), new ShellPoint(held.Frame.Layout, held.Frame.EndLine - 1, held.Frame.Size.Columns)));

    public void ClearSelection(ShellId shell) => Select(shell, _ => null);

    private void Select(ShellId shell, Func<Shell, (ShellPoint Start, ShellPoint End)?> range)
    {
        lock (_gate)
        {
            if (_shells.TryGetValue(shell, out Shell? held))
            {
                ShellSelection? selection = range(held) is { } found ? new ShellSelection(++_lastSelection, found.Start, found.End) : null;
                held.SetFrame(held.Frame with { Selection = selection });
            }
        }
    }

    /// <summary>What <see cref="SetSelectionText"/> gave it; without that, null.</summary>
    public Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_shells.TryGetValue(shell, out Shell? held) && held.Frame.Selection?.Id == selection && held.SelectionText is { } text
                ? new ShellSelectionText(text) : null);
        }
    }

    private void Act(ShellAct act, Action<Shell>? change = null)
    {
        lock (_gate)
        {
            if (_shells.TryGetValue(act.Shell, out Shell? held) && held.Tab.IsRunning)
            {
                _acts.Add(act);
                change?.Invoke(held);
            }
        }
    }

    private ThreadShells Of(ThreadId thread)
    {
        if (!_threads.TryGetValue(thread, out ThreadShells? shells))
        {
            _threads.Add(thread, shells = new ThreadShells(thread, _gate));
        }

        return shells;
    }

    private sealed class ThreadShells(ThreadId thread, Lock gate)
    {
        public List<Shell> Open { get; } = [];

        public int LastNumber { get; set; }

        public Feed<ShellTabs> Feed { get; } = new(gate);

        public ShellTabs Tabs() => new(thread, [.. Open.Select(shell => shell.Tab)], EverOpened: LastNumber > 0);

        public void Publish() => Feed.Publish(Tabs());
    }

    private sealed class Shell(Lock gate, ThreadId thread, ShellTab tab, ShellFrame frame)
    {
        public ThreadId Thread { get; } = thread;

        public ShellTab Tab { get; set; } = tab;

        public ShellFrame Frame { get; private set; } = frame;

        public Feed<ShellFrame> Frames { get; } = new(gate);

        public ShellSpoken? Spoken { get; set; }

        public Feed<ShellSpoken> Speech { get; } = new(gate);

        public IReadOnlyList<string> Programs { get; set; } = [];

        public bool FramesFail { get; set; }

        public string? PasteAsked { get; set; }

        public ShellPoint? SelectionStart { get; set; }

        public string? SelectionText { get; set; }

        public void SetFrame(ShellFrame next)
        {
            Frame = next;
            Frames.Publish(next);
        }
    }
}
