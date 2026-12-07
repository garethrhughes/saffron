using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// A base branch's age in the base list (delta 2026-12-07, popover and menus): "now" under a minute, "12 min", "3 h",
/// "2 d", "5 w", then the date ("12 Oct"), with the year when it is another year's.
/// </summary>
public sealed class BranchAgeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);

    private static string Age(TimeSpan ago) => PlaceSentences.Age(Now - ago, Now, TimeZoneInfo.Utc);

    [Fact]
    public void Under_a_minute_is_now() => Age(TimeSpan.FromSeconds(40)).ShouldBe("now");

    [Fact]
    public void Under_an_hour_is_minutes() => Age(TimeSpan.FromMinutes(12)).ShouldBe("12 min");

    [Fact]
    public void Under_a_day_is_hours() => Age(TimeSpan.FromHours(3)).ShouldBe("3 h");

    [Fact]
    public void Under_a_week_is_days() => Age(TimeSpan.FromDays(2)).ShouldBe("2 d");

    [Fact]
    public void Weeks_are_counted_up_to_eight() => Age(TimeSpan.FromDays(5 * 7)).ShouldBe("5 w");

    /// <summary>DQ-103: the last count is "7 w".</summary>
    [Fact]
    public void The_last_week_counted_is_the_seventh() => Age(TimeSpan.FromDays((8 * 7) - 1)).ShouldBe("7 w");

    [Fact]
    public void Older_than_eight_weeks_is_the_date() => Age(TimeSpan.FromDays(56)).ShouldBe("12 Oct");

    [Fact]
    public void Another_years_date_carries_the_year() => Age(TimeSpan.FromDays(400)).ShouldBe("2 Nov 2025");

    [Fact]
    public void The_date_is_in_the_users_time_zone()
    {
        TimeZoneInfo ahead = TimeZoneInfo.CreateCustomTimeZone("ahead", TimeSpan.FromHours(11), "ahead", "ahead");
        DateTimeOffset lateOnTheEleventh = new(2026, 10, 11, 20, 0, 0, TimeSpan.Zero);

        PlaceSentences.Age(lateOnTheEleventh, Now, ahead).ShouldBe("12 Oct");
    }

    [Fact]
    public void An_unknown_commit_time_shows_nothing() => PlaceSentences.Age(null, Now, TimeZoneInfo.Utc).ShouldBe(string.Empty);
}
