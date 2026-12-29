using Saffron.Engine.Testing;
using Saffron.Providers.ClaudeCode.Bridge;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The turn's clock by itself (feature 0003, section 5.4; feature 0049, AC-1 to AC-3): each open call has one ceiling, its counted
/// time only adds up, and a change after a reading makes that reading stale at once.
/// </summary>
public sealed class TurnClockTests
{
    private static readonly TimeSpan Ceiling = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(5);
    private static readonly Task NeverLost = new TaskCompletionSource().Task;

    private readonly ManualTimeProvider _time = new();
    private readonly TurnClock _clock;

    public TurnClockTests() => _clock = new TurnClock(_time);

    /// <summary>How long until the deadline as it is read now.</summary>
    private TimeSpan Left => TimeSpan.FromTicks(Read().Deadline - _time.GetTimestamp());

    private TurnClock.Reading Read() => _clock.Read(Idle, Ceiling, NeverLost);

    private void Pass(double minutes) => _time.Advance(TimeSpan.FromMinutes(minutes));

    [Fact]
    public void There_is_no_deadline_while_a_request_waits_and_none_of_that_time_is_the_calls()
    {
        _clock.Opened("c1");
        Pass(1);
        _clock.RequestStarted();
        Read().Deadline.ShouldBe(TurnClock.Never);
        _time.Advance(TimeSpan.FromHours(24));
        Task changed = _clock.Changed;

        _clock.RequestEnded("c1", allowed: true);

        changed.IsCompleted.ShouldBeTrue();
        Left.ShouldBe(TimeSpan.FromMinutes(29));
    }

    /// <summary>AC-2 (a): it was counted from when it arrived, so a refusal after a long wait ended the turn before its result was read.</summary>
    [Fact]
    public void A_refused_calls_wait_is_not_counted_either()
    {
        _clock.Opened("c1");
        _clock.RequestStarted();
        _time.Advance(TimeSpan.FromHours(3));

        _clock.RequestEnded("c1", allowed: false);

        Left.ShouldBe(Ceiling);
        Pass(10);
        Left.ShouldBe(TimeSpan.FromMinutes(20));
    }

    /// <summary>AC-2 (c): a call allowed before another's long wait, still open after it.</summary>
    [Fact]
    public void A_call_allowed_before_anothers_wait_keeps_the_time_it_had()
    {
        _clock.Opened("c1");
        _clock.Opened("c2");
        Answer("c2", allowed: true);
        Pass(10);
        _clock.RequestStarted();
        _time.Advance(TimeSpan.FromHours(3));

        _clock.RequestEnded("c1", allowed: true);

        Left.ShouldBe(TimeSpan.FromMinutes(20));
    }

    [Fact]
    public void A_call_in_line_spends_nothing_while_an_allowed_one_runs_and_goes_on_from_there()
    {
        _clock.Opened("c1");
        _clock.Opened("c2");
        Pass(5);
        Answer("c1", allowed: true);
        Pass(20);
        Left.ShouldBe(TimeSpan.FromMinutes(5), "the running call's own ceiling");

        _clock.Finished("c1");

        Left.ShouldBe(TimeSpan.FromMinutes(25), "the five minutes before are not given back");
    }

    /// <summary>
    /// AC-1: the deadline is that of a call whose time counts. One in line, with more time spent than the one that runs, ends no turn meanwhile; and the time before a call
    /// was open is none of its own.
    /// </summary>
    [Fact]
    public void A_call_in_line_with_more_time_spent_does_not_shorten_the_running_ones_ceiling()
    {
        _clock.Opened("in line");
        Pass(20);
        _clock.Opened("runs");
        Answer("runs", allowed: true);
        Left.ShouldBe(Ceiling);

        Pass(29);
        Left.ShouldBe(TimeSpan.FromMinutes(1));

        _clock.Finished("runs");
        Left.ShouldBe(TimeSpan.FromMinutes(10));
    }

    /// <summary>AC-1: only a call Core was not asked about is in line. A refused one whose result is still to come spends its time beside the one that runs.</summary>
    [Fact]
    public void A_refused_call_that_is_still_open_spends_its_time_while_another_runs()
    {
        _clock.Opened("refused");
        _clock.Opened("runs");
        Answer("refused", allowed: false);
        Answer("runs", allowed: true);
        Pass(10);
        _clock.Finished("runs");

        Left.ShouldBe(TimeSpan.FromMinutes(20));
    }

    /// <summary>AC-3: hidden, while the runtime opens and refuses others by itself, writes text and gets results.</summary>
    [Fact]
    public void Nothing_that_is_written_gives_a_call_the_hub_never_sees_more_time()
    {
        _clock.Opened("hidden");
        for (int round = 1; round <= 5; round++)
        {
            _clock.Opened("other");
            Pass(5);
            _clock.Finished("other");
            _clock.Heard();
            Left.ShouldBe(TimeSpan.FromMinutes(30 - (5 * round)));
        }
    }

    /// <summary>AC-3: nor do requests that Core refuses, beyond the time it held them.</summary>
    [Fact]
    public void Refused_requests_give_a_call_the_hub_never_sees_no_more_than_their_own_wait()
    {
        _clock.Opened("hidden");
        _clock.Opened("asked");
        Pass(10);
        _clock.RequestStarted();
        Pass(60);
        _clock.RequestEnded("asked", allowed: false);
        Pass(10);

        Left.ShouldBe(TimeSpan.FromMinutes(10));
    }

    /// <summary>AC-1 and AC-3: an id Core allowed that is not open in the stream stops nobody's time.</summary>
    [Fact]
    public void An_allowed_id_that_is_never_open_stops_nobodys_time()
    {
        _clock.Opened("hidden");
        Answer("never in the stream", allowed: true);
        Pass(29);

        Left.ShouldBe(TimeSpan.FromMinutes(1));
    }

    /// <summary>The runtime's ask can reach Core before its line is read: the call is allowed from the moment it is open.</summary>
    [Fact]
    public void An_answer_that_came_before_the_line_holds_for_the_call_once_it_is_open()
    {
        _clock.Opened("in line");
        Answer("c1", allowed: true);
        _clock.Opened("c1");
        Pass(10);
        _clock.Finished("c1");

        Left.ShouldBe(Ceiling);
    }

    [Fact]
    public void The_idle_limit_runs_from_the_last_line_and_counts_no_time_while_core_holds_a_request()
    {
        Pass(3);
        _clock.Heard();
        Pass(1);
        _clock.RequestStarted();
        _time.Advance(TimeSpan.FromHours(3));
        _clock.RequestEnded("c1", allowed: false);
        Left.ShouldBe(TimeSpan.FromMinutes(4));

        _clock.Heard();

        Left.ShouldBe(Idle);
    }

    /// <summary>
    /// CI runs 47789864042 and 47792803214, and the reviewer of 360bd11: a deadline read before a request started is known stale
    /// the moment it starts, with nothing scheduled in between, so a timer that fires after the start is never taken for the turn's.
    /// </summary>
    [Fact]
    public void A_deadline_read_before_a_request_started_is_stale_as_soon_as_it_starts()
    {
        _clock.Opened("c1");
        TurnClock.Reading reading = Read();
        reading.Stale.ShouldBeFalse();

        _clock.RequestStarted();

        reading.Stale.ShouldBeTrue();
        reading.Deadline.ShouldBe(_time.GetTimestamp() + Ceiling.Ticks);
    }

    /// <summary>
    /// Reviewer of 360bd11: the reading carries the clock's own change task, never a task built on it. A built one (the
    /// old <c>WhenAny(changed, lost)</c>) completes only when a queued continuation runs, so whether it is complete when a
    /// timer fires is a race; the test above cannot catch it every time, as the pool often wins.
    /// </summary>
    [Fact]
    public void A_reading_carries_the_clocks_own_change_task()
    {
        Task signal = _clock.Changed;

        Read().Changed.ShouldBeSameAs(signal);
    }

    /// <summary>
    /// Reviewer of 360bd11: the deadline and the change task are one reading. A request that starts while the deadline is
    /// being worked out (here, as the clock looks at the time) is either in the deadline or completes the task.
    /// </summary>
    [Fact]
    public void A_request_that_starts_while_the_deadline_is_read_is_never_missed()
    {
        InterruptingTime time = new();
        TurnClock clock = new(time);
        clock.Opened("c1");
        time.OnTimestamp = clock.RequestStarted;

        TurnClock.Reading reading = clock.Read(Idle, Ceiling, NeverLost);

        (reading.Deadline == TurnClock.Never || reading.Stale).ShouldBeTrue();
        time.OnTimestamp.ShouldBeNull();
    }

    private void Answer(string id, bool allowed)
    {
        _clock.RequestStarted();
        _clock.RequestEnded(id, allowed);
    }

    /// <summary>A clock that does one thing the next time it is looked at.</summary>
    private sealed class InterruptingTime : TimeProvider
    {
        public Action? OnTimestamp { get; set; }

        public override long GetTimestamp()
        {
            Action? once = OnTimestamp;
            OnTimestamp = null;
            once?.Invoke();
            return 0;
        }
    }
}
