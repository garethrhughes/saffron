using Saffron.Core.Timing;

namespace Saffron.Providers.ClaudeCode.Bridge;

/// <summary>
/// The turn's deadline (feature 0003, section 5.4; D-12; feature 0049, AC-1), shared by the stream loop and the permission tool.
/// Each call open in the stream has one ceiling, and its counted time only adds up: nothing sets it back, so nothing the runtime
/// writes can give a call more. No time counts while a request waits for Core. A call Core has not been asked about yet is in line,
/// and its time doesn't count either while a call that is open in the stream and that Core allowed is running. With no call open, the
/// idle limit runs from the last line. Every answer completes <see cref="Changed"/>, so a wait is woken to compute its deadline again.
/// </summary>
public sealed class TurnClock(TimeProvider time)
{
    private readonly Lock _gate = new();

    /// <summary>The counted time of each call that is open in the stream, up to <see cref="_countedTo"/>.</summary>
    private readonly Dictionary<string, long> _spent = new(StringComparer.Ordinal);

    /// <summary>What Core answered, by call id: true for allowed. An id here need not be open: the answer can come before its line is read.</summary>
    private readonly Dictionary<string, bool> _answered = new(StringComparer.Ordinal);
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _countedTo = time.GetTimestamp();
    private long _idleSpent;
    private int _waiting;

    /// <summary>A deadline that never comes.</summary>
    public const long Never = long.MaxValue;

    /// <summary>Requests waiting for an answer from Core now.</summary>
    public int Waiting
    {
        get
        {
            lock (_gate)
            {
                return _waiting;
            }
        }
    }

    /// <summary>Completes at the next change.</summary>
    public Task Changed
    {
        get
        {
            lock (_gate)
            {
                return _changed.Task;
            }
        }
    }

    /// <summary>A request was handed to Core: no time counts until it is answered.</summary>
    public void RequestStarted()
    {
        lock (_gate)
        {
            Count();
            _waiting++;
            Signal();
        }
    }

    /// <summary>A request was answered (or given up): time counts again.</summary>
    public void RequestEnded(string callId, bool allowed)
    {
        lock (_gate)
        {
            Count();
            _waiting--;
            _answered[callId] = allowed;
            Signal();
        }
    }

    /// <summary>The stream loop read the line that carries the call.</summary>
    public void Opened(string callId)
    {
        lock (_gate)
        {
            Count();
            _spent.TryAdd(callId, 0);
        }
    }

    /// <summary>The call's result arrived.</summary>
    public void Finished(string callId)
    {
        lock (_gate)
        {
            Count();
            _spent.Remove(callId);
            _answered.Remove(callId);
        }
    }

    /// <summary>The stream loop read a line: the idle limit begins again. It gives no call more time.</summary>
    public void Heard()
    {
        lock (_gate)
        {
            Count();
            _idleSpent = 0;
        }
    }

    /// <summary>
    /// The deadline now, and the change signal that makes it stale, read together under one lock: any change not in the deadline
    /// completes the returned task, and it is complete by the time the change returns (only its continuations run later). The deadline
    /// is <see cref="Never"/> while a request waits; with calls open, when the first of those whose time counts reaches
    /// <paramref name="ceiling"/>; otherwise when <paramref name="idle"/> has passed since the last line. A waiter whose timer fires asks
    /// <see cref="Reading.Stale"/> to tell a deadline that has passed from one that went stale first.
    /// </summary>
    public Reading Read(TimeSpan idle, TimeSpan ceiling, Task? lost)
    {
        lock (_gate)
        {
            // The change task is taken first: a change made while the deadline is worked out (on this thread, as the
            // lock lets it in again) completes it, so it is never missed.
            Task changed = _changed.Task;
            Count();
            return new Reading(DeadlineHeld(idle, ceiling), changed, lost);
        }
    }

    /// <summary>
    /// A deadline with the signals that make it stale: <paramref name="Changed"/>, the clock's own change task taken with
    /// the deadline, and <paramref name="Lost"/>, the bridge's loss. Null signals are for a turn without the bridge.
    /// </summary>
    public readonly record struct Reading(long Deadline, Task? Changed, Task? Lost)
    {
        /// <summary>
        /// A timer that fired at <see cref="Deadline"/> is stale: the clock changed after the read (a request that started
        /// stops every timer) or the bridge was lost, so the caller computes the deadline again. The signals themselves
        /// are checked, never a task built on them: that one completes only when a queued continuation runs, which can be
        /// after the timer's (CI runs 47789864042 and 47792803214).
        /// </summary>
        public bool Stale => Changed is { IsCompleted: true } || Lost is { IsCompleted: true };
    }

    /// <summary>Called under the lock, with the time counted up to now.</summary>
    private long DeadlineHeld(TimeSpan idle, TimeSpan ceiling)
    {
        if (_waiting > 0)
        {
            return Never;
        }

        if (_spent.Count == 0)
        {
            return _countedTo + Core.Timing.Deadline.Ticks(time, idle) - _idleSpent;
        }

        // One counts at least: the allowed one that runs, or, with none, every one.
        bool running = IsRunning();
        long most = _spent.Where(call => Counts(call.Key, running)).Max(call => call.Value);
        return _countedTo + Core.Timing.Deadline.Ticks(time, ceiling) - most;
    }

    /// <summary>Called under the lock before anything changes: the time since the last change goes to those whose time counted in it.</summary>
    private void Count()
    {
        long now = time.GetTimestamp();
        long passed = now - _countedTo;
        _countedTo = now;
        if (_waiting > 0 || passed <= 0)
        {
            return;
        }

        _idleSpent += passed;
        bool running = IsRunning();
        foreach (string id in _spent.Keys.Where(id => Counts(id, running)).ToList())
        {
            _spent[id] += passed;
        }
    }

    /// <summary>A call that is open in the stream and that Core allowed: an allowed id that is not open stops nobody's time.</summary>
    private bool IsRunning() => _spent.Keys.Any(id => _answered.GetValueOrDefault(id));

    /// <summary>A call Core has answered counts; one it has not been asked about is in line while another runs.</summary>
    private bool Counts(string id, bool running) => !running || _answered.ContainsKey(id);

    /// <summary>Called under the lock.</summary>
    private void Signal()
    {
        TaskCompletionSource previous = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}
