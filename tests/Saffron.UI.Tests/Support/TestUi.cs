using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Support;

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

/// <summary>A clock a test moves by hand. Timers fire, in order, as time passes them.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        DateTimeOffset target = GetUtcNow() + by;
        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers.Where(timer => timer.Due is { } due && due <= target).OrderBy(timer => timer.Due).FirstOrDefault();
                _now = next?.Due is { } at && at > _now ? at : _now;
                if (next is null)
                {
                    _now = target;
                    return;
                }
            }

            next.Fire();
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _period = period;
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner.GetUtcNow() + dueTime;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : Due + _period;
            callback(state);
        }

        public void Dispose()
        {
            Due = null;
            lock (owner._gate)
            {
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Records what is listening for each chord; <see cref="Press"/> offers a chord to its handlers, newest first, as the platform does.</summary>
public sealed class TestKeyboard : IKeyboardService
{
    private readonly Lock _gate = new();
    private readonly List<(KeyChord Chord, Func<bool> Handler)> _handlers = [];

    public IDisposable Register(KeyChord chord, Func<bool> handler)
    {
        (KeyChord, Func<bool>) entry = (chord, handler);
        lock (_gate)
        {
            _handlers.Add(entry);
        }

        return new Registration(() =>
        {
            lock (_gate)
            {
                _handlers.Remove(entry);
            }
        });
    }

    public string Describe(KeyChord chord) => chord.Modifiers == KeyModifiers.None ? chord.Key : $"{chord.Modifiers} {chord.Key}";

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
            handlers = [.. _handlers.Where(entry => entry.Chord == chord).Select(entry => entry.Handler).Reverse()];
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

/// <summary>The fakes and what view models are built from, for one test.</summary>
public sealed class Harness : IDisposable
{
    public Harness(FakeWorld? world = null)
    {
        World = world ?? new FakeWorld(Time);
        Providers = new ProviderDirectory(World.Providers, Ui);
        Providers.Apply(World.Providers.Cards);
        Dialogs = new DialogPresenter(Keyboard);
        Services = new ThreadServices(World.Threads, Ui, Keyboard, Providers, Time, () => ProvidersOpened++, World.Changes, Dialogs, World.Stages, World.Files)
        {
            Commits = World.Commits,
            CommitDrafts = World.CommitDrafts,
            ReviewRules = World.ReviewRules,
            PullRequests = World.PullRequests,
        };
    }

    /// <summary>The window's dialog: what it shows, and the button a test chooses.</summary>
    public DialogPresenter Dialogs { get; }

    public TestKeyboard Keyboard { get; } = new();

    /// <summary>The folder chooser the side panel's Open folder uses; its answer is set by the test.</summary>
    public TestFolderPicker Folders { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public TestDispatcher Ui { get; } = new();

    public FakeWorld World { get; }

    public ProviderDirectory Providers { get; }

    public ThreadServices Services { get; }

    public int ProvidersOpened { get; private set; }

    public void Dispose()
    {
        World.Stop();
        Providers.Dispose();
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
