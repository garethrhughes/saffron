using Saffron.Contracts.Fakes;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Support;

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

    /// <summary>The timers that are still to fire.</summary>
    public int ArmedTimers
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count(timer => timer.Due is not null);
            }
        }
    }

    private readonly List<(TimeSpan In, TaskCompletionSource Done)> _awaited = [];

    /// <summary>Completes once a timer waits that is due in exactly this long from now: the code under test has come to that wait. Fails after ten seconds.</summary>
    public Task ArmedAsync(TimeSpan dueIn)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _awaited.Add((dueIn, done));
        }

        TellArmed();
        return done.Task.WaitAsync(TestDispatcher.Patience);
    }

    private void TellArmed()
    {
        lock (_gate)
        {
            foreach ((TimeSpan dueIn, TaskCompletionSource done) in _awaited)
            {
                if (_timers.Any(timer => timer.Due == _now + dueIn))
                {
                    done.TrySetResult();
                }
            }

            _awaited.RemoveAll(each => each.Done.Task.IsCompleted);
        }
    }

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
            owner.TellArmed();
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

/// <summary>The fakes and what view models are built from, for one test.</summary>
public sealed class Harness : IDisposable
{
    public Harness(FakeWorld? world = null)
    {
        World = world ?? new FakeWorld(Time);
        Providers = new ProviderDirectory(World.Providers, Ui);
        Providers.Apply(World.Providers.Cards);
        Keyboard.FramePassed = () => Time.Advance(TestKeyboard.FrameLength);
        Dialogs = new DialogPresenter(Keyboard, Time);
        Services = new ThreadServices(World.Threads, Ui, Keyboard, Providers, Time, () => ProvidersOpened++, World.Changes, Dialogs, World.Stages, World.Files)
        {
            Commits = World.Commits,
            CommitDrafts = World.CommitDrafts,
            Presence = Presence,
            ReviewRules = World.ReviewRules,
            PullRequests = World.PullRequests,
            Clipboard = new CopiedText(Copied),
            LinkOpener = Links,
            Failed = Failures.Add,
            Markdown = new Selecting.MarkdownDouble(),
            WindowSizes = World.WindowSizes,
            Shells = World.Shells,
            ShellScreens = World.Shells,
        };
        Dialogs.Selecting = Services.Selecting;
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

    /// <summary>What was put on the clipboard.</summary>
    public List<string> Copied { get; } = [];

    /// <summary>What the head's log is told of exceptions that ended in a view.</summary>
    public List<string> Failures { get; } = [];

    /// <summary>The browser: which addresses it was asked for, and whether it opens.</summary>
    public FakeReplyLinkOpener Links { get; } = new();

    /// <summary>What the window told of the user being there.</summary>
    public FakeUserPresence Presence { get; } = new();

    public ThreadServices Services { get; }

    public int ProvidersOpened { get; private set; }

    /// <summary>Whether <paramref name="accepts"/> takes a press handled now, and one handled now that was made as long ago as the guard's wait.</summary>
    public (bool New, bool Old) TakesPress(Func<bool> accepts) => Ui.Run(() =>
    {
        bool isNew = accepts();
        Keyboard.PressAge = Saffron.UI.Threads.CardPointerGuard.Length;
        bool isOld = accepts();
        Keyboard.PressAge = TimeSpan.Zero;
        return (isNew, isOld);
    });

    /// <summary>
    /// Lets go of a thread, then of the rest. On the UI's thread, as the app does it: something still to be posted there may draw rows of the lists this clears. That is inferred
    /// from one failure of <see cref="WholeWindowKeyboardTests"/> in a whole run; it couldn't be made to happen again.
    /// </summary>
    public void End(ThreadViewModel thread)
    {
        Ui.Post(thread.Dispose);
        Dispose();
    }

    public void Dispose()
    {
        World.Stop();
        Providers.Dispose();
    }
}

/// <summary>Stands in for the browser: no test opens a page.</summary>
public sealed class FakeReplyLinkOpener : IReplyLinkOpener
{
    public List<string> Opened { get; } = [];

    public bool Opens { get; set; } = true;

    public Task<bool> OpenAsync(string address, CancellationToken cancellationToken)
    {
        Opened.Add(address);
        return Task.FromResult(Opens);
    }
}

internal sealed class CopiedText(List<string> copied) : IClipboardWriter
{
    public void SetText(string text) => copied.Add(text);
}
