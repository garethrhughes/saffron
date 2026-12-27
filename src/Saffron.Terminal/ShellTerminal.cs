using System.Runtime.CompilerServices;
using Saffron.Contracts.Shells;
using Saffron.Core.Permissions;
using Saffron.Core.Shells;

namespace Saffron.Terminal;

/// <summary>
/// One shell's terminal (feature 0045, AC-7, AC-7a, AC-14, AC-15). One thread of its own owns the screen and the process's terminal: it does what the user did, in the order they did it, writes what
/// the program has room for, and reads one piece of what was printed, in turn. So a key is never behind more than one piece of output, reading never waits for writing, and a program that floods is
/// slowed by its terminal. Nothing here is logged, and no exception that leaves it holds what was typed or printed.
/// </summary>
internal sealed class ShellTerminal : IShellTerminal
{
    /// <summary>One piece of output: small enough that a key waits a moment at most.</summary>
    private const int ReadBytes = 32 * 1024;

    /// <summary>The most pieces read in a row: a program that prints more than this without a pause isn't a prompt (AC-15), and one a shell left behind could print for ever.</summary>
    private const int MostReadsInARow = 64;

    private const string PasteStart = "\u001b[200~";
    private const string PasteEnd = "\u001b[201~";

    /// <summary>A screen a program draws in one go is shown when it says it is done, or after this.</summary>
    private static readonly TimeSpan LongestDrawing = TimeSpan.FromMilliseconds(150);

    /// <summary>How soon it is looked at again whether there is room, or whether a prompt is ready, when no signal says so.</summary>
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(50);

    private static readonly TimeSpan LookAgainHungUp = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a close waits for this shell's own thread, which one endless loop in the engine would hold for ever.</summary>
    internal static readonly TimeSpan LongestClose = TimeSpan.FromSeconds(10);

    private readonly IShellProcess _process;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly ShellScreen _screen;
    private readonly OutQueue _out = new();
    private readonly PromptWatch _prompt;
    private readonly byte[] _read = new byte[ReadBytes];
    private readonly Task _running;

    private readonly Lock _gate = new();
    private List<Act> _acts = [];
    private bool _isClosing;

    private readonly List<FrameAsk> _asks = [];
    private readonly List<Placing> _placings = [];
    private ShellFrame? _lastFrame;
    private long _lastFrameOf = -1;
    private long? _drawingSince;
    private PasteQuestion? _question;

    /// <summary>Something was typed, pasted or put on the prompt, now or before.</summary>
    private bool _isUsed;

    /// <summary>What the shell's prompt said before anything was given to it; null when it wasn't at its prompt then. Never logged, and it leaves this thread by no way.</summary>
    private (string Before, string After)? _firstPrompt;

    /// <summary>The same as it was before the window first had another size: a later prompt may read as either.</summary>
    private (string Before, string After)? _keptPrompt;

    /// <summary>The group that had the terminal as bracketed paste was turned on; 0 when it is off or nobody had it.</summary>
    private int _marksAreOf;
    private bool _isHungUp;
    private bool _wasCut;
    private volatile bool _hasFailed;
    private volatile int _columns;
    private volatile bool _isCut;
    private volatile StrongBox<ShellExit>? _ended;

    public ShellTerminal(IShellProcess process, ShellTerminalStart start, TimeProvider time)
    {
        _process = process;
        _time = time;
        _changed = start.Changed;
        _prompt = new PromptWatch(isFish: process.Kind == ShellKind.Fish);
        _screen = new ShellScreen(start.Size, start.ScrollbackLines, start.Colours);
        _columns = _screen.Size.Columns;
        _screen.Replied += _out.Answer;
        _screen.BracketedPasteSet += isOn =>
        {
            _marksAreOf = isOn ? _process.ForegroundGroup : 0;
            _prompt.BracketedPasteSet(isOn);
            ForgetPrompt();
        };
        _screen.Marked += _prompt.Marked;
        _running = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public ShellExit? HowEnded => _ended?.Value;

    public bool IsScrollbackCut => _isCut;

    public int Columns => _columns;

    private bool IsRunning => _ended is null;

    /// <summary>
    /// The program that has the terminal now asked for a paste's marks itself. One that was killed leaves them on: the next one doesn't know them, and would take each line end as Return.
    /// </summary>
    private bool TakesMarks => _screen.TakesBracketedPaste && _marksAreOf > 0 && _marksAreOf == _process.ForegroundGroup;

    public void LimitScrollback(int lines) => Do(() => _screen.LimitScrollback(lines));

    public void UseColours(ShellColours colours) => Do(() => _screen.UseColours(colours));

    public void Resize(ShellSize size)
    {
        _columns = Math.Clamp(size.Columns, ShellLimits.LeastColumns, ShellLimits.MostColumns);
        Do(
            () =>
            {
                if (IsRunning)
                {
                    KeepPrompt();
                }

                _screen.Resize(size);
                if (IsRunning)
                {
                    _process.Resize(_screen.Size);
                }
            },
            Merge.Size);
    }

    public void SetFocus(bool focused) => Do(() => Report(_screen.FocusBytes(focused)), Merge.Focus);

    public void SendKey(ShellKey key) => Do(() =>
    {
        // On the ordinary screen it is never the program's, also with nothing to scroll.
        if (key.Scrolls && !_screen.IsAlternate)
        {
            _screen.Scroll(key.Name);
            return;
        }

        _screen.ScrollToEnd();
        Type(_screen.KeyBytes(key));
    });

    public void SendText(string text) => Do(() =>
    {
        _screen.ScrollToEnd();
        Type(ShellScreen.Typed(text));
    });

    public void SendMouse(ShellMouse mouse) => Do(() => Tell(_screen.MouseBytes(mouse)), mouse.Action == ShellMouseAction.Move ? Merge.Move : Merge.None);

    public void SendWheel(int lines, int column, int row, ShellModifiers modifiers) => Do(() => Tell(_screen.Wheel(lines, column, row, modifiers) ?? string.Empty));

    public void ScrollBy(int lines) => Do(() => _screen.ScrollBy(lines));

    public void ScrollToLine(long layout, long line) => Do(() =>
    {
        if (layout == _screen.Layout)
        {
            _screen.ScrollTo(line);
        }
    });

    public void ScrollToEnd() => Do(_screen.ScrollToEnd);

    public void BeginSelection(ShellPoint at, ShellSelectionUnit unit) => Do(() => _screen.Select(at, unit));

    public void ExtendSelection(ShellPoint until) => Do(() => _screen.SelectUntil(until));

    public void SelectAll() => Do(_screen.SelectAll);

    public void ClearSelection() => Do(_screen.ClearSelection);

    public Task<ShellSelectionText?> ReadSelectionAsync(long selection, ShellTextFor use, CancellationToken cancellationToken) => Ask(
        () => _screen.ReadSelection(selection) is not { Length: > 0 } text ? null
            : new ShellSelectionText(use == ShellTextFor.Message ? CommandRules.ForDisplay(text) : Rows.ForClipboard(text)),
        ifOver: null, cancellationToken);

    public Task<ShellPasteResult> PasteAsync(string text, CancellationToken cancellationToken)
    {
        // Looked at before anything is made of it: the clipboard can hold any amount.
        if (text.Length > ShellLimits.MostPasteCharacters)
        {
            return Task.FromResult<ShellPasteResult>(Refused(ShellPasteRefusal.TooLong));
        }

        string cleaned = ShellText.CleanPaste(text);
        return Ask<ShellPasteResult>(() => Paste(cleaned), Refused(ShellPasteRefusal.Ended), cancellationToken);
    }

    public Task<ShellPasteResult> ConfirmPasteAsync(string question, CancellationToken cancellationToken) =>
        Ask<ShellPasteResult>(() => ConfirmPaste(question), Refused(ShellPasteRefusal.Ended), cancellationToken);

    public Task<ShellPlaced> PlaceAsync(ShellPlacing placing, CancellationToken cancellationToken)
    {
        Placing asked = new(placing, placing.WaitsUpTo is TimeSpan limit ? _time.GetTimestamp() + (long)(limit.TotalSeconds * _time.TimestampFrequency) : 0);
        asked.StopWith(cancellationToken);
        if (!Do(() => Place(asked)))
        {
            asked.Answer(new ShellPlaced(ShellPlaceOutcome.NotAtPrompt, 0));
        }

        return asked.Task;
    }

    public async IAsyncEnumerable<ShellFrame> ObserveAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long seen = -1;
        while (await NextFrameAsync(seen, isSpoken: false, cancellationToken).ConfigureAwait(false) is { } next)
        {
            seen = next.Of;
            yield return next.Frame!;
        }
    }

    public async IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long seen = -1;
        while (await NextFrameAsync(seen, isSpoken: true, cancellationToken).ConfigureAwait(false) is { } next)
        {
            seen = next.Of;
            yield return next.Spoken!;
            await Task.Delay(ShellSpoken.LeastInterval, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <exception cref="TimeoutException">Its thread didn't come back in <see cref="LongestClose"/>. It lets everything go if it ever does; closing again waits for it again.</exception>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _isClosing = true;
        }

        _process.Wake();
        await _running.WaitAsync(LongestClose, _time).ConfigureAwait(false);
    }

    private async Task<Shown?> NextFrameAsync(long seen, bool isSpoken, CancellationToken cancellationToken)
    {
        FrameAsk ask = new(seen, isSpoken);
        using CancellationTokenRegistration stop = cancellationToken.Register(() => ask.Answer.TrySetCanceled(cancellationToken));
        return !Do(() => _asks.Add(ask)) ? null : await ask.Answer.Task.ConfigureAwait(false);
    }

    /// <summary>Puts an act in the queue. False: the tab is closing, and it won't be done.</summary>
    private bool Do(Action act, Merge merge = Merge.None)
    {
        lock (_gate)
        {
            if (_isClosing)
            {
                return false;
            }

            // Only beside each other: what came between keeps its place.
            if (merge != Merge.None && _acts.Count > 0 && _acts[^1].Merge == merge)
            {
                _acts[^1] = new Act(act, merge);
                return true;
            }

            _acts.Add(new Act(act, merge));
        }

        _process.Wake();
        return true;
    }

    private Task<T> Ask<T>(Func<T> read, T ifOver, CancellationToken cancellationToken)
    {
        TaskCompletionSource<T> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool isAsked = Do(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                answer.TrySetCanceled(cancellationToken);
                return;
            }

            T value = ifOver;
            try
            {
                value = _hasFailed ? ifOver : read();
            }
            finally
            {
                // Also when that broke, which then ends the shell.
                answer.TrySetResult(value);
            }
        });
        if (!isAsked)
        {
            answer.TrySetResult(ifOver);
        }

        return answer.Task;
    }

    // From here on, all of it is the shell's own thread.

    private void Run()
    {
        while (DoActs())
        {
            Try(Turn);
            AnswerAsks();
            Try(Wait);
        }

        foreach (FrameAsk ask in _asks)
        {
            ask.Answer.TrySetResult(null);
        }

        AnswerPlacings(new ShellPlaced(ShellPlaceOutcome.NotAtPrompt, 0));
        _process.Dispose();
        _screen.Dispose();
    }

    /// <summary>False: the tab is closing, and these were the last. What was asked before the close is answered all the same.</summary>
    private bool DoActs()
    {
        List<Act> acts;
        bool isLast;
        lock (_gate)
        {
            acts = _acts;
            _acts = [];
            isLast = _isClosing;
        }

        foreach (Act act in acts)
        {
            Try(act.Do);
        }

        return !isLast;
    }

    /// <summary>
    /// Whatever the engine throws ends this shell, with a sentence, and never Saffron (AC-7a). What it was is not kept: an exception's text could hold what was printed.
    /// </summary>
    private void Try(Action act)
    {
        try
        {
            act();
        }
        catch (Exception)
        {
            Fail();
        }
    }

    private void Fail()
    {
        _hasFailed = true;
        if (IsRunning)
        {
            End(new ShellExit(ShellEndKind.TerminalFailed, null));
        }
    }

    /// <summary>One turn: write what there is room for, read one piece, and see what became of the shell.</summary>
    private void Turn()
    {
        if (_ended is not null)
        {
            return;
        }

        Flush();
        ReadPiece();
        Flush();
        TryPlacings();
        if (_screen.IsScrollbackCut != _wasCut)
        {
            _isCut = _wasCut = _screen.IsScrollbackCut;
            _changed();
        }

        // Its last words are read first: the terminal is empty, or nobody has it any more.
        if (_process.ReadExit() is ShellExit exit)
        {
            ReadAll();
            End(exit);
        }
    }

    private void ReadAll()
    {
        for (int reads = 0; reads < MostReadsInARow && ReadPiece(); reads++)
        {
        }
    }

    private bool ReadPiece()
    {
        int read = _process.Read(_read);

        // Nobody has the terminal now; a program that still knows it can open it again.
        _isHungUp = read < 0;
        if (read <= 0)
        {
            return false;
        }

        _screen.Print(_read.AsSpan(0, read));
        return true;
    }

    private void Flush()
    {
        while (!_out.IsEmpty)
        {
            if (_out.NextIsFor is int group && group != _process.ForegroundGroup)
            {
                _out.Skip();
                continue;
            }

            int written = _process.Write(_out.Next);
            if (written < 0)
            {
                _out.Clear();
                return;
            }

            if (written == 0)
            {
                return;
            }

            _out.Wrote(written);
        }
    }

    private void End(ShellExit exit)
    {
        _ended = new StrongBox<ShellExit>(exit);
        _question = null;
        _out.Clear();
        AnswerPlacings(new ShellPlaced(ShellPlaceOutcome.NotAtPrompt, 0));
        _lastFrameOf = -1;
        _changed();
    }

    private void Wait()
    {
        TimeSpan? limit = !IsRunning ? null
            : !_out.IsEmpty || _placings.Count > 0 ? LookAgain
            : _isHungUp ? LookAgainHungUp
            : null;

        // Only for someone who waits for what is drawn already. Whoever has seen all there is waits for the next change, however long the program says that it draws.
        if (_drawingSince is long since && _asks.Exists(ask => ask.Seen != _screen.Changes))
        {
            TimeSpan left = LongestDrawing - _time.GetElapsedTime(since);
            limit = left < (limit ?? TimeSpan.MaxValue) ? TimeSpan.FromTicks(Math.Max(left.Ticks, 0)) : limit;
        }

        _process.Wait(!_out.IsEmpty && !_isHungUp, IsRunning, limit);
    }

    private void Type(string bytes)
    {
        // A wheel that only scrolls the view, a key that sends nothing: the shell isn't given anything, and what is known of its line stays as it is.
        if (IsRunning && bytes.Length > 0)
        {
            if (bytes.EndsWith(PromptWatch.Interrupt))
            {
                // Taken back, whatever the dialog still says.
                _question = null;
            }

            Note(bytes);
            _out.Give(bytes);
        }
    }

    /// <summary>The mouse and the wheel: input to the program, but nothing it misses when it isn't reading.</summary>
    private void Tell(string bytes)
    {
        if (_out.TakesReports)
        {
            Type(bytes);
        }
    }

    private void Report(string bytes)
    {
        if (IsRunning && _out.TakesReports)
        {
            _out.Give(bytes);
        }
    }

    private ShellPasteResult Paste(string cleaned)
    {
        if (!IsRunning)
        {
            return Refused(ShellPasteRefusal.Ended);
        }

        if (cleaned.Length == 0)
        {
            return Refused(ShellPasteRefusal.Empty);
        }

        if (!TakesMarks && cleaned.Contains('\n', StringComparison.Ordinal))
        {
            _question = new PasteQuestion(Guid.NewGuid().ToString("N"), cleaned, _process.ForegroundGroup);
            return new ShellPasteAsks(_question.Id, cleaned);
        }

        return GivePaste(cleaned);
    }

    private ShellPasteResult ConfirmPaste(string id)
    {
        PasteQuestion? question = _question;
        if (!IsRunning)
        {
            return Refused(ShellPasteRefusal.Ended);
        }

        if (question is null || question.Id != id)
        {
            return Refused(ShellPasteRefusal.ProgramChanged);
        }

        _question = null;
        return _process.ForegroundGroup is int group && group != 0 && group == question.ForegroundGroup ? GivePaste(question.Text) : Refused(ShellPasteRefusal.ProgramChanged);
    }

    private ShellPasteResult GivePaste(string cleaned)
    {
        if (_out.PasteCharacters + cleaned.Length > ShellLimits.MostWaitingPasteCharacters)
        {
            return Refused(ShellPasteRefusal.TooMuchWaiting);
        }

        _screen.ScrollToEnd();
        GiveMarked(cleaned, cleaned.Length);
        return new ShellPasted();
    }

    /// <summary>As every terminal sends a paste: each line end as Return, which inside the marks is only a line end.</summary>
    private void GiveMarked(string cleaned, int pasteCharacters)
    {
        string sent = cleaned.Replace('\n', '\r');
        bool hasMarks = TakesMarks;

        // What waits goes to no other program than this one. Only lines agreed to at the shell's own prompt go on: each command they start has the terminal for a while.
        int group = _process.ForegroundGroup;
        int? onlyFor = group > 0 && (hasMarks || !_process.ReadPrompt().ShellHasTerminal) ? group : null;
        if (hasMarks)
        {
            LookAtPrompt();
            _prompt.Typed();
        }
        else
        {
            Note(sent);
        }

        _out.Give(hasMarks ? PasteStart + sent + PasteEnd : sent, pasteCharacters, onlyFor);
    }

    private static ShellPasteRefused Refused(ShellPasteRefusal reason) => new ShellPasteRefused(reason);

    /// <summary>
    /// Before anything is given to the shell: is it at its prompt, with nothing on the line and nothing on its way? Then the line that begins now can be followed (<see cref="PromptWatch"/>). What was
    /// written but not read, by the shell or by Saffron, and a shell that is awake, may each be a command to come; one that the shell has read is drawn before it sleeps again, and all it drew is read
    /// here first. A new shell's first prompt is what it is known by later (AC-15): a shell that wasn't at it, neither when it was measured nor now, is never used again.
    /// </summary>
    private void LookAtPrompt()
    {
        if (_process.Kind != ShellKind.Other && (!_isUsed || _prompt.WantsLook) && IsResting() && IsFirstPrompt())
        {
            SeePrompt();
        }

        _isUsed = true;
    }

    /// <summary>What the user gives as it is, which may end a line: noted before it goes to the shell.</summary>
    private void Note(string bytes)
    {
        LookAtPrompt();
        if (_prompt.WantsRest(bytes) && IsResting())
        {
            // It may have come to rest since the look above: this one says as much of the prompt, so an empty line isn't taken for one with something on it.
            if (_prompt.WantsLook && IsFirstPrompt())
            {
                _prompt.Saw();
            }
            else
            {
                _prompt.SawRest();
            }
        }

        // The system is asked for a Ctrl+C only, not at each key. In another mode than the line editor's the terminal makes a signal of it, and fish never reads it.
        _prompt.Given(bytes, _process.Kind == ShellKind.Fish && bytes is [PromptWatch.Interrupt] && _process.ReadPrompt() is { ShellHasTerminal: true, IsLineEditor: true });
    }

    /// <summary>The shell waits at its line's editor, nothing is on its way to it, and it doesn't run a function of a key that turned the marks off. Asked first, then read: what it drew before it slept counts.</summary>
    private bool IsResting()
    {
        ShellPromptFacts facts = _process.ReadPrompt();
        ReadAll();
        return _out.IsEmpty && IsAtLineEditor(facts) && !facts.IsBusy && TakesMarks;
    }

    /// <summary>The shell is at its prompt, at rest, with nothing on its line and nothing on its way.</summary>
    private void SeePrompt()
    {
        if (!_isUsed)
        {
            _firstPrompt = _screen.ReadPrompt();
        }

        _prompt.Saw();
    }

    /// <summary>
    /// The window is about to change. A narrower one cuts off a prompt on the right, and fish draws it whole only with its next prompt: so the prompt of a shell that nothing was given to is kept as it is before.
    /// It is read at the first key too, as its rows may be others then, or have no room for that part. Awake just now, it is kept as it was measured, if it was.
    /// </summary>
    private void KeepPrompt()
    {
        if (!_isUsed)
        {
            _keptPrompt ??= IsResting() ? _screen.ReadPrompt() : _firstPrompt;
        }
    }

    /// <summary>
    /// The shell leaves its line's editor, or begins there anew, which a new size alone never makes it do. Before the first key, what was read there may so have been a question that is gone, not the prompt.
    /// </summary>
    private void ForgetPrompt()
    {
        if (!_isUsed)
        {
            _firstPrompt = null;
            _keptPrompt = null;
        }
    }

    /// <summary>
    /// fish 3 turns bracketed paste on, then sleeps while its prompt's programs run, and draws the prompt after that: until it has, all else says that it is at its prompt. bash and fish 4 turn it
    /// on once the prompt is worked out, and bash prints nothing after it for an empty one.
    /// </summary>
    private bool IsAtLineEditor(ShellPromptFacts facts) =>
        facts is { ShellHasTerminal: true, IsStartedProgram: true, IsLineEditor: true, HasUnreadInput: false } && !_screen.IsAlternate
        && (_process.Kind != ShellKind.Fish || _screen.HasPrintedSinceMarks);

    /// <summary>
    /// The prompt is the one the shell first showed, on all its rows: bash asks for the rest of a line, and <c>read -e</c> for anything, with the same editor, in the same process and with the same
    /// marks. All after the cursor counts too: a line typed ahead, with the cursor back at its start, reads as the prompt up to there. So a prompt on the right that changes, as with one on the left, always
    /// gets a new shell. A first prompt that is empty or ends in a row of only <c>&gt;</c> reads as bash's question for more, so it is never known again. Nothing was given to a new shell, so it asks nothing yet.
    /// </summary>
    private bool IsFirstPrompt() =>
        !_isUsed || (_screen.ReadPrompt() is { Before: string now } prompt && now[(now.LastIndexOf('\n') + 1)..].Trim() is not ("" or ">") && (prompt == _firstPrompt || prompt == _keptPrompt));

    private void Place(Placing placing)
    {
        // Among the rest first: if this breaks, it is answered with them.
        _placings.Add(placing);

        // Everything printed so far comes first: it may say that the prompt was left.
        if (IsRunning)
        {
            ReadAll();
        }

        TryPlacings();
    }

    private void TryPlacings()
    {
        if (_placings.Count > 0)
        {
            _placings.RemoveAll(TryPlace);
        }
    }

    private void AnswerPlacings(ShellPlaced answer)
    {
        foreach (Placing placing in _placings)
        {
            placing.Answer(answer);
        }

        _placings.Clear();
    }

    /// <summary>AC-15's six conditions, together. True when it is decided: the text written, or refused.</summary>
    private bool TryPlace(Placing placing)
    {
        if (placing.IsOver)
        {
            return true;
        }

        if (!IsRunning || _hasFailed)
        {
            return placing.Answer(new ShellPlaced(ShellPlaceOutcome.NotAtPrompt, 0));
        }

        if (_process.Kind == ShellKind.Other)
        {
            return placing.Answer(new ShellPlaced(ShellPlaceOutcome.ShellNotKnown, 0));
        }

        Flush();
        ShellPromptFacts facts = _process.ReadPrompt();

        // The shell says bracketed paste before it draws its prompt. One that slept has drawn all of it, and it is all read here, so the room in the row is what the prompt leaves.
        ReadAll();
        bool isAtPrompt = _out.IsEmpty
            && IsAtLineEditor(facts)
            && facts.Folder == placing.Asked.Folder
            && _prompt.IsEmptyLine;
        bool isMeasuring = placing.Asked.Text is null;
        bool takesMarks = TakesMarks;
        if (isAtPrompt && takesMarks && !(isMeasuring && facts.IsBusy) && IsFirstPrompt())
        {
            int room = _screen.Size.Columns - _screen.Cursor.Column;
            if (placing.Claim())
            {
                ShellPlaced answer = new(ShellPlaceOutcome.NotAtPrompt, 0);
                try
                {
                    if (!facts.IsBusy)
                    {
                        SeePrompt();
                    }

                    if (placing.Asked.Text is string text)
                    {
                        _screen.ScrollToEnd();
                        GiveMarked(text, pasteCharacters: 0);
                        Flush();
                    }

                    answer = new ShellPlaced(ShellPlaceOutcome.Passed, room);
                }
                finally
                {
                    // Nobody else can answer it now.
                    placing.Set(answer);
                }
            }

            return true;
        }

        // Waited for only when waiting can change it: a shell that starts or a command that ends, not a line the user has begun.
        bool isWaitedFor = placing.Asked.WaitsUpTo is not null && _prompt.MayBeEmptySoon && _time.GetTimestamp() < placing.Until;
        return !isWaitedFor && placing.Answer(new ShellPlaced(isAtPrompt && !takesMarks ? ShellPlaceOutcome.NoBracketedPaste : ShellPlaceOutcome.NotAtPrompt, 0));
    }

    private void AnswerAsks()
    {
        _asks.RemoveAll(ask => ask.Answer.Task.IsCompleted);
        if (_asks.Count == 0)
        {
            return;
        }

        _drawingSince = !_hasFailed && IsRunning && _screen.IsDrawing ? _drawingSince ?? _time.GetTimestamp() : null;
        if (_drawingSince is long since && _time.GetElapsedTime(since) < LongestDrawing)
        {
            return;
        }

        try
        {
            _asks.RemoveAll(AnswerAsk);
        }
        catch (Exception)
        {
            // The last whole frame is what stays.
            Fail();
            _asks.RemoveAll(AnswerAsk);
        }
    }

    private bool AnswerAsk(FrameAsk ask)
    {
        long now = _hasFailed ? long.MaxValue : _screen.Changes;
        if (ask.Seen == now)
        {
            return false;
        }

        if (_hasFailed)
        {
            ShellFrame last = _lastFrame ?? Empty(_screen.Size);
            return ask.Answer.TrySetResult(ask.IsSpoken ? new Shown(now, null, new ShellSpoken(string.Empty, 0)) : new Shown(now, last with { Selection = null }, null));
        }

        if (ask.IsSpoken)
        {
            (string text, int caret) = _screen.ReadScreen();
            return ask.Answer.TrySetResult(new Shown(now, null, new ShellSpoken(text, caret)));
        }

        if (_lastFrame is null || _lastFrameOf != now)
        {
            _lastFrame = _screen.Draw();
            _lastFrameOf = now;
        }

        return ask.Answer.TrySetResult(new Shown(now, _lastFrame, null));
    }

    private static ShellFrame Empty(ShellSize size) => new(size, 0, 0, 0, size.Rows, [.. Enumerable.Repeat(ShellRow.Blank, size.Rows)], null, null);

    /// <summary>Which acts beside each other are one: the last counts.</summary>
    private enum Merge { None, Size, Focus, Move }

    private readonly record struct Act(Action Do, Merge Merge);

    /// <param name="Of">The <see cref="ShellScreen.Changes"/> it shows.</param>
    private sealed record Shown(long Of, ShellFrame? Frame, ShellSpoken? Spoken);

    private sealed record FrameAsk(long Seen, bool IsSpoken)
    {
        public TaskCompletionSource<Shown?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record PasteQuestion(string Id, string Text, int ForegroundGroup);

    /// <summary>
    /// One "Run again" on its way. It is decided once, by whichever comes first: this thread, which then writes, or the caller's cancelling, after which nothing is written.
    /// </summary>
    private sealed class Placing(ShellPlacing asked, long until)
    {
        private readonly TaskCompletionSource<ShellPlaced> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenRegistration _stop;
        private int _claimed;

        public ShellPlacing Asked { get; } = asked;

        public long Until { get; } = until;

        public Task<ShellPlaced> Task => _answer.Task;

        public bool IsOver => Volatile.Read(ref _claimed) != 0;

        public void StopWith(CancellationToken cancellationToken) => _stop = cancellationToken.Register(() =>
        {
            if (Claim())
            {
                _answer.TrySetCanceled(cancellationToken);
            }
        });

        public bool Claim() => Interlocked.Exchange(ref _claimed, 1) == 0;

        public void Set(ShellPlaced answer)
        {
            _answer.TrySetResult(answer);
            _stop.Dispose();
        }

        /// <summary>Always true, for a decision made.</summary>
        public bool Answer(ShellPlaced answer)
        {
            if (Claim())
            {
                Set(answer);
            }

            return true;
        }
    }
}
