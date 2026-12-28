using Saffron.Contracts.Input;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Tests.Support;

// Compiled into Saffron.Engine.Tests as well, whose integrated tests run these view models on the real engine: nothing here knows the fakes.

/// <summary>
/// Stands in for the UI thread: a post runs at once, one at a time, and is counted. A test waits for a
/// condition that a post makes true, so nothing is polled and nothing sleeps.
/// </summary>
public sealed class TestDispatcher : IUiDispatcher
{
    /// <summary>How long a test waits for a definite signal before it fails rather than hangs.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<(Func<bool> Condition, TaskCompletionSource Done)> _waiters = [];

    public int Posts { get; private set; }

    /// <summary>True while a posted action runs: what a view model changes then, it changes on the UI thread.</summary>
    public bool IsPosting { get; private set; }

    private List<Action>? _held;

    /// <summary>
    /// Until the returned handle is disposed, posts wait in order instead of running: as on the real UI thread, where a
    /// post runs later, after whatever the posting code does next. Disposing runs them.
    /// </summary>
    public IDisposable Hold()
    {
        lock (_gate)
        {
            _held = [];
        }

        return new Release(this);
    }

    /// <summary>
    /// While held (see <see cref="Hold"/>), the posts that wait are to run last first: what the panel would see were its results posted
    /// out of the order they came to be (issue #64). Gives back how many wait.
    /// </summary>
    public int ReverseHeld()
    {
        lock (_gate)
        {
            List<Action> held = _held ?? throw new InvalidOperationException("The dispatcher is not held.");
            held.Reverse();
            return held.Count;
        }
    }

    /// <summary>Called by each post on the thread that makes it, before it runs or waits.</summary>
    public Action? Posting { get; set; }

    private sealed class Release(TestDispatcher dispatcher) : IDisposable
    {
        public void Dispose()
        {
            List<Action> held;
            lock (dispatcher._gate)
            {
                held = dispatcher._held ?? [];
                dispatcher._held = null;
            }

            foreach (Action action in held)
            {
                dispatcher.Post(action);
            }
        }
    }

    private TaskCompletionSource? _queued;

    /// <summary>
    /// Completes when the next post is made while the dispatcher is held (see <see cref="Hold"/>): the moment that post
    /// waits in the queue (feature 0014). Fails after ten seconds.
    /// </summary>
    public Task QueuedAsync()
    {
        lock (_gate)
        {
            _queued ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _queued.Task.WaitAsync(Patience);
        }
    }

    public void Post(Action action)
    {
        Posting?.Invoke();
        lock (_gate)
        {
            if (_held is not null)
            {
                _held.Add(action);
                _queued?.TrySetResult();
                _queued = null;
                return;
            }

            IsPosting = true;
            try
            {
                action();
            }
            finally
            {
                IsPosting = false;
            }

            Posts++;
            foreach ((Func<bool> condition, TaskCompletionSource done) in _waiters.ToArray())
            {
                if (condition())
                {
                    done.TrySetResult();
                    _waiters.RemoveAll(waiter => waiter.Done == done);
                }
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="act"/> as the UI thread would, through the dispatcher, and gives back what it returned (feature
    /// 0014). A test that acts on a view model from its own thread could do so at the same time as a post from a
    /// background read; on the real UI thread the two never overlap, and here they do not either. Not inside
    /// <see cref="Hold"/>, where a post waits: the act could not return its value then.
    /// </summary>
    public T Run<T>(Func<T> act)
    {
        ArgumentNullException.ThrowIfNull(act);
        T result = default!;
        bool ran = false;
        Post(() =>
        {
            result = act();
            ran = true;
        });
        return ran ? result : throw new InvalidOperationException("The dispatcher is held: act through Post inside Hold.");
    }

    /// <summary>Starts <paramref name="act"/> as the UI thread would (see <see cref="Run{T}"/>); the task is what it started.</summary>
    public Task RunAsync(Func<Task> act) => Run(act);

    /// <summary>Completes when <paramref name="condition"/> holds after a post, or fails after ten seconds.</summary>
    public Task Until(Func<bool> condition)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (condition())
            {
                return Task.CompletedTask;
            }

            _waiters.Add((condition, done));
        }

        return done.Task.WaitAsync(Patience);
    }
}

/// <summary>Records what is listening for each chord; <see cref="Press"/> offers a chord to its handlers, newest first, as the platform does.</summary>
public sealed class TestKeyboard : IKeyboardService
{
    private readonly Lock _gate = new();
    private readonly List<(KeyChord Chord, Func<bool> Handler)> _handlers = [];

    /// <summary>Called on the thread that registers or lets go of a chord, before it takes effect: a moment inside a view's making or its disposal.</summary>
    public Action<KeyChord, bool>? Changing { get; set; }

    public IDisposable Register(KeyChord chord, Func<bool> handler)
    {
        Changing?.Invoke(chord, true);
        (KeyChord, Func<bool>) entry = (chord, handler);
        lock (_gate)
        {
            _handlers.Add(entry);
        }

        return new Registration(() =>
        {
            Changing?.Invoke(chord, false);
            lock (_gate)
            {
                _handlers.Remove(entry);
            }
        });
    }

    private readonly List<(KeyChord Chord, Func<bool> Handler)> _first = [];
    private readonly List<Action> _shiftUp = [];

    public IDisposable RegisterFirst(KeyChord chord, Func<bool> handler)
    {
        (KeyChord, Func<bool>) entry = (chord, handler);
        lock (_gate)
        {
            _first.Add(entry);
        }

        return new Registration(() =>
        {
            lock (_gate)
            {
                _first.Remove(entry);
            }
        });
    }

    public void WhenShiftIsUp(Action released) => _shiftUp.Add(released);

    /// <summary>The user lets go of Shift.</summary>
    public void ReleaseShift()
    {
        Action[] waiting = [.. _shiftUp];
        _shiftUp.Clear();
        foreach (Action released in waiting)
        {
            released();
        }
    }

    /// <summary>What <see cref="Press"/> is from now on: a key pressed, or one still held.</summary>
    public bool IsRepeat { get; set; }

    /// <summary>How long ago what the test presses from now on was made.</summary>
    public TimeSpan PressAge { get; set; }

    private readonly List<Action> _unpainted = [];

    /// <summary>The window paints nothing until <see cref="Paint"/>; otherwise a frame is painted at once.</summary>
    public bool HoldsFrames { get; set; }

    public void AfterPaint(Action painted)
    {
        // One asked for by what a frame began is of the next frame, which only a test that paints has.
        if (HoldsFrames || _paints)
        {
            _unpainted.Add(painted);
            return;
        }

        _paints = true;
        try
        {
            painted();
        }
        finally
        {
            _paints = false;
        }
    }

    private bool _paints;

    /// <summary>The time from one frame to the next.</summary>
    public static readonly TimeSpan FrameLength = TimeSpan.FromMilliseconds(16);

    /// <summary>A frame's time goes by before the next is painted: the harness moves its clock.</summary>
    public Action? FramePassed { get; set; }

    public bool WaitsForPaint => _unpainted.Count > 0;

    /// <summary>A frame that holds everything there is now was painted.</summary>
    public void Paint()
    {
        FramePassed?.Invoke();
        Action[] painted = [.. _unpainted];
        _unpainted.Clear();
        foreach (Action one in painted)
        {
            one();
        }
    }

    /// <summary>Called on the thread that asks for a chord's words, as a view does while it is made.</summary>
    public Action<KeyChord>? Describing { get; set; }

    public string Describe(KeyChord chord)
    {
        Describing?.Invoke(chord);
        return chord.Modifiers == KeyModifiers.None ? chord.Key : $"{chord.Modifiers} {chord.Key}";
    }

    /// <summary>How many handlers listen for <paramref name="chord"/> now.</summary>
    public int Listening(KeyChord chord)
    {
        lock (_gate)
        {
            return _handlers.Count(entry => entry.Chord == chord);
        }
    }

    /// <summary>Returns true when a handler consumed the chord.</summary>
    public bool Press(KeyChord chord)
    {
        Func<bool>[] handlers;
        lock (_gate)
        {
            handlers =
            [
                .. _first.Where(entry => entry.Chord == chord).Select(entry => entry.Handler).Reverse(),
                .. _handlers.Where(entry => entry.Chord == chord).Select(entry => entry.Handler).Reverse(),
            ];
        }

        return handlers.Any(handler => handler());
    }

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose()
        {
            _remove?.Invoke();
            _remove = null;
        }
    }
}

/// <summary>The OS folder chooser with the user's answer set in advance. Null is Cancel.</summary>
public sealed class TestFolderPicker : Saffron.Contracts.Workspace.IFolderPicker, Saffron.Contracts.Workspace.IFileChooser
{
    private int _opened;

    public string? Answer { get; set; }

    /// <summary>What a file pick answers (feature 0012).</summary>
    public string? FileAnswer { get; set; }

    /// <summary>What a save pick answers.</summary>
    public string? SaveAnswer { get; set; }

    /// <summary>Every name a save pick suggested.</summary>
    public List<string> Suggested { get; } = [];

    public int Opened => Volatile.Read(ref _opened);

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _opened);
        return Task.FromResult(Answer);
    }

    public Task<string?> PickFileAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _opened);
        return Task.FromResult(FileAnswer);
    }

    public Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _opened);
        Suggested.Add(suggestedName);
        return Task.FromResult(SaveAnswer);
    }
}
