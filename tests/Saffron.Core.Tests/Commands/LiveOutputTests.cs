using Saffron.Core.Commands;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0022, AC-1, AC-2 and AC-5: a running command's output, held in memory only, cleaned, and handed on at most every
/// 100 ms.
/// </summary>
public sealed class LiveOutputTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly List<string> _published = [];

    private LiveOutput Make() => new(_time, live => _published.Add(live.Text));

    [Fact]
    public void The_first_output_is_handed_on_at_once()
    {
        using LiveOutput live = Make();
        live.Append("line one\n");

        _published.ShouldBe(["line one\n"]);
    }

    [Fact]
    public void Output_within_100_ms_of_the_last_is_handed_on_when_the_100_ms_are_up()
    {
        using LiveOutput live = Make();
        live.Append("one\n");
        live.Append("two\n");
        live.Append("three\n");
        _published.ShouldBe(["one\n"]);

        _time.Advance(TimeSpan.FromMilliseconds(99));
        _published.Count.ShouldBe(1);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        _published.ShouldBe(["one\n", "one\ntwo\nthree\n"]);
    }

    [Fact]
    public void Output_after_a_quiet_100_ms_is_handed_on_at_once()
    {
        using LiveOutput live = Make();
        live.Append("one\n");
        _time.Advance(TimeSpan.FromMilliseconds(150));
        live.Append("two\n");

        _published.ShouldBe(["one\n", "one\ntwo\n"]);
    }

    [Fact]
    public void Nothing_is_handed_on_once_the_call_has_ended()
    {
        LiveOutput live = Make();
        live.Append("one\n");
        live.Append("two\n");
        live.Dispose();
        _time.Advance(TimeSpan.FromSeconds(1));
        live.Append("three\n");

        _published.ShouldBe(["one\n"]);
    }

    [Fact]
    public void A_sequence_cut_across_two_chunks_is_removed_whole()
    {
        using LiveOutput live = Make();
        live.Append("a\u001b[3");
        _time.Advance(TimeSpan.FromMilliseconds(100));
        live.Append("1mred\u001b[0m\n");
        _time.Advance(TimeSpan.FromMilliseconds(100));

        _published.ShouldBe(["a", "ared\n"]);
    }

    [Fact]
    public void It_holds_at_most_the_last_64_Ki_characters_as_whole_lines_and_counts_those_let_go()
    {
        LiveText? held = null;
        using LiveOutput live = new(_time, text => held = text);
        live.Append(string.Concat(Enumerable.Range(0, 1000).Select(number => new string('x', 95) + $"{number:D4}\n")));

        held.ShouldNotBeNull();
        held.Text.Length.ShouldBe(65_500);
        held.Output.FirstLine.ShouldBe(345);
        held.Text.ShouldStartWith(new string('x', 95) + "0345\n");
        held.Text.ShouldEndWith("0999\n");
    }

    [Fact]
    public void One_line_longer_than_what_is_held_is_shown_cut()
    {
        // Feature 0044: nothing was shown while such a line was printed before.
        using LiveOutput live = Make();
        live.Append(new string('x', 70_000));

        _published.ShouldBe([new string('x', 2000) + "…68,000 more characters"]);
    }

    [Fact]
    public void Each_handing_on_says_how_many_characters_were_written_in_all()
    {
        // Re-check of 476eff0, n3: the screen bounds its search for lines pushed out of the window by this.
        List<long> written = [];
        using LiveOutput live = new(_time, text => written.Add(text.Appended));
        live.Append("one\n");
        live.Append("two\n");
        _time.Advance(LiveOutput.Interval);

        written.ShouldBe([4, 8]);
    }
}
