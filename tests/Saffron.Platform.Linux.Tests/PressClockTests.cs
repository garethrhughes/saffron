using Saffron.Platform.Linux.Input;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0041, D-37: a press is as old as the display says, however late the window handles it.</summary>
public sealed class PressClockTests
{
    private static readonly double Unknown = TimeSpan.MaxValue.TotalMilliseconds;

    private long _now = 5_000_000;

    private static double Age(PressClock clock, uint eventTime)
    {
        clock.Handling(eventTime);
        return clock.Age.TotalMilliseconds;
    }

    [Fact]
    public void An_event_handled_late_is_as_old_as_that_the_first_one_too()
    {
        PressClock clock = new(() => _now);

        Age(clock, 4_999_700).ShouldBe(300);
        _now += 50;
        clock.Age.TotalMilliseconds.ShouldBe(350, "it is still being handled");
        Age(clock, 5_000_048).ShouldBe(2);
    }

    /// <summary>An assistive technology's press has no event: the one before it says nothing of it.</summary>
    [Fact]
    public void Outside_of_an_event_and_for_one_with_no_time_there_is_no_age()
    {
        PressClock clock = new(() => _now);
        clock.Age.ShouldBe(TimeSpan.Zero);
        Age(clock, 4_999_700).ShouldBe(300);
        clock.Handled();
        clock.Age.ShouldBe(TimeSpan.Zero);

        Age(clock, 4_999_700).ShouldBe(300);
        Age(clock, 0).ShouldBe(0);
    }

    [Fact]
    public void A_display_with_a_clock_of_its_own_is_measured_by_its_soonest_event()
    {
        PressClock clock = new(() => _now);
        Age(clock, 1_000).ShouldBe(Unknown, "nothing says how old the first is");
        _now += 1_000;
        Age(clock, 1_700).ShouldBe(300);
        _now += 1_000;
        Age(clock, 3_010).ShouldBe(0, "this one came sooner than the first");
        _now += 1_000;
        Age(clock, 3_710).ShouldBe(300);
    }

    [Fact]
    public void A_display_whose_clock_has_changed_holds_one_press_back_and_not_the_next()
    {
        PressClock clock = new(() => _now);
        Age(clock, 4_999_999).ShouldBe(1);
        _now += 1_000;
        Age(clock, 1_000).ShouldBe(Unknown);
        _now += 1_000;
        Age(clock, 1_800).ShouldBe(200);
    }

    /// <summary>Infosec L-1: it was taken for a new one. What the window gets to after it is as old as it is.</summary>
    [Fact]
    public void A_press_older_than_a_minute_is_not_taken_for_a_new_one()
    {
        PressClock clock = new(() => _now);
        Age(clock, 4_999_999).ShouldBe(1);
        _now += 70_000;

        Age(clock, 5_000_500).ShouldBe(Unknown);
        Age(clock, 5_069_800).ShouldBe(200);
        Age(clock, 5_070_000).ShouldBe(0);
    }

    [Fact]
    public void A_display_clock_that_goes_back_to_ours_is_read_at_once()
    {
        PressClock clock = new(() => _now);
        Age(clock, 1_000).ShouldBe(Unknown);

        Age(clock, 4_999_700).ShouldBe(300);
    }

    /// <summary>Code review of the links, F6: a display's clock that fell behind made every press look too old, for good.</summary>
    [Theory]
    [InlineData(5_000_000)]
    [InlineData(1_000)]
    public void A_clock_that_falls_behind_mends_itself_and_every_press_until_then_is_old(int display)
    {
        PressClock clock = new(() => _now);
        long behind = _now - display;
        Age(clock, (uint)display);
        _now += 2_000;
        Age(clock, (uint)(_now - behind)).ShouldBe(0);

        behind += 5_000;
        foreach (int late in (int[])[0, 20, 5])
        {
            _now += 1_000;
            Age(clock, (uint)(_now - behind - late)).ShouldBe(5_000 + late);
        }

        _now += 1_000;
        Age(clock, (uint)(_now - behind)).ShouldBe(0);
        _now += 1_000;
        Age(clock, (uint)(_now - behind - 700)).ShouldBe(700);
    }

    /// <summary>What a window handles after it stood still is old, however much of it there is, and however often that happens.</summary>
    [Fact]
    public void Late_events_of_one_moment_or_as_late_as_no_other_are_not_taken_for_a_clock()
    {
        PressClock clock = new(() => _now);
        Age(clock, (uint)_now);

        foreach (int late in (int[])[900, 900, 900, 900, 880])
        {
            Age(clock, (uint)(_now - late)).ShouldBe(late);
        }

        foreach (int late in (int[])[600, 900, 600, 900, 1_400])
        {
            _now += 2_000;
            Age(clock, (uint)(_now - late)).ShouldBe(late);
        }

        // One in time between them says that the clock is as it was.
        foreach (int late in (int[])[900, 900, 0, 900, 900])
        {
            _now += 2_000;
            Age(clock, (uint)(_now - late)).ShouldBe(late);
        }
    }

    /// <summary>What begins the clock anew can be late itself, and so can what the window had to handle with it.</summary>
    [Fact]
    public void What_comes_in_the_moment_the_clock_is_begun_in_does_not_count()
    {
        PressClock clock = new(() => _now);
        Age(clock, 1_000).ShouldBe(Unknown);
        Age(clock, 1_010).ShouldBe(Unknown);

        _now += 1_000;
        Age(clock, 2_200).ShouldBe(0, "the soonest there was");
        _now += 1_000;
        Age(clock, 2_800).ShouldBe(400);
    }

    [Fact]
    public void A_clock_that_jumps_ahead_holds_one_press_back()
    {
        PressClock clock = new(() => _now);
        Age(clock, 5_000_000).ShouldBe(0);
        _now += 2_000;
        Age(clock, 5_009_000).ShouldBe(Unknown);
        _now += 1_000;
        Age(clock, 5_010_000).ShouldBe(0);
    }

    [Fact]
    public void The_clocks_can_wrap()
    {
        _now = (1L << 32) + 100;
        PressClock clock = new(() => _now);

        Age(clock, uint.MaxValue - 99).ShouldBe(200);
    }

    [Fact]
    public void An_event_a_little_ahead_of_our_clock_is_new()
    {
        PressClock clock = new(() => _now);
        Age(clock, 5_000_003).ShouldBe(0);
        _now += 1_000;
        Age(clock, 5_000_703).ShouldBe(300);
    }
}
