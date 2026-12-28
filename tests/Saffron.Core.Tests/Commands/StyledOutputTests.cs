using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>Feature 0044, AC-9 and AC-10: a command's output as styled lines that keep their numbers, read once as it arrives.</summary>
public sealed class StyledOutputTests
{
    private const string Esc = "\u001b";

    private static OutputSnapshot Read(string raw, bool complete = true, int window = int.MaxValue)
    {
        StyledOutput output = new(window);
        output.Append(raw);
        return output.Read(complete);
    }

    private static StyledLine Line(string raw) => Read(raw).Lines.ShouldHaveSingleItem();

    [Fact]
    public void A_plain_line_has_no_runs()
    {
        StyledLine line = Line("plain\n");

        (line.Text, line.Runs.Count).ShouldBe(("plain", 0));
    }

    [Theory]
    [InlineData("31", OutputColor.Red)]
    [InlineData("32", OutputColor.Green)]
    [InlineData("33", OutputColor.Yellow)]
    [InlineData("34", OutputColor.Blue)]
    [InlineData("35", OutputColor.Magenta)]
    [InlineData("36", OutputColor.Cyan)]
    [InlineData("91", OutputColor.BrightRed)]
    [InlineData("92", OutputColor.BrightGreen)]
    [InlineData("93", OutputColor.BrightYellow)]
    [InlineData("94", OutputColor.BrightBlue)]
    [InlineData("95", OutputColor.BrightMagenta)]
    [InlineData("96", OutputColor.BrightCyan)]
    [InlineData("97", OutputColor.BrightWhite)]
    [InlineData("4;31;44", OutputColor.Red)]
    [InlineData("48;5;1;32", OutputColor.Green)]
    [InlineData("48;2;1;2;3;32", OutputColor.Green)]
    [InlineData("48:2::1:2:3;32", OutputColor.Green)]
    [InlineData("58;5;31;32", OutputColor.Green)]
    public void A_colour_of_the_palette_marks_its_part_of_the_line(string code, OutputColor colour)
    {
        StyledLine line = Line($"ab{Esc}[{code}mcd{Esc}[0mef");

        line.Text.ShouldBe("abcdef");
        line.Runs.ShouldBe([new StyledRun(2, 2, colour, Bold: false)]);
    }

    [Theory]
    [InlineData("30")]
    [InlineData("37")]
    [InlineData("90")]
    [InlineData("38;5;196")]
    [InlineData("38;2;255;0;0")]
    [InlineData("38:5:196")]
    [InlineData("38:2::255:0:0")]
    [InlineData("39")]
    [InlineData("0")]
    [InlineData("")]
    public void Black_white_and_colours_outside_the_palette_are_the_plain_text_colour(string code) =>
        Line($"{Esc}[31m{Esc}[{code}mtext").Runs.ShouldBeEmpty();

    [Theory]
    [InlineData("41")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4:3")]
    [InlineData("5")]
    [InlineData("7")]
    [InlineData("8")]
    [InlineData("9")]
    [InlineData("99999999999")]
    [InlineData("?31")]
    [InlineData("31 ")]
    public void Every_other_style_is_dropped(string code)
    {
        StyledLine line = Line($"{Esc}[{code}mtext");

        (line.Text, line.Runs.Count).ShouldBe(("text", 0));
    }

    [Fact]
    public void Bold_is_kept_with_and_without_a_colour()
    {
        Line($"{Esc}[1ma{Esc}[31mb{Esc}[22mc{Esc}[1;39md").Runs.ShouldBe(
        [
            new StyledRun(0, 1, OutputColor.Default, Bold: true),
            new StyledRun(1, 1, OutputColor.Red, Bold: true),
            new StyledRun(2, 1, OutputColor.Red, Bold: false),
            new StyledRun(3, 1, OutputColor.Default, Bold: true),
        ]);
    }

    [Fact]
    public void A_colour_goes_on_over_a_line_end()
    {
        OutputSnapshot read = Read($"{Esc}[31mone\ntwo{Esc}[m\nthree");

        read.Lines.Select(line => (line.Text, line.Runs.Count)).ShouldBe([("one", 1), ("two", 1), ("three", 0)]);
    }

    [Fact]
    public void A_run_counts_the_codes_hidden_characters_are_drawn_as()
    {
        StyledLine line = Line($"\u200b{Esc}[31mx\u202ey{Esc}[0m\u200bz");

        line.Text.ShouldBe("\\u{200B}x\\u{202E}y\\u{200B}z");
        StyledRun run = line.Runs.ShouldHaveSingleItem();
        line.Text.Substring(run.Start, run.Length).ShouldBe("x\\u{202E}y");
    }

    [Fact]
    public void A_long_line_is_cut_and_its_marker_is_plain()
    {
        StyledLine line = Line($"{Esc}[31m{new string('x', 2500)}");

        line.Text.ShouldBe(new string('x', 2000) + "…500 more characters");
        line.Runs.ShouldBe([new StyledRun(0, 2000, OutputColor.Red, Bold: false)]);
    }

    [Fact]
    public void What_a_carriage_return_wrote_over_takes_its_colours_with_it()
    {
        StyledLine line = Line($"{Esc}[31m10%{Esc}[0m\rdone");

        (line.Text, line.Runs.Count).ShouldBe(("done", 0));
    }

    [Fact]
    public void However_the_output_is_cut_into_chunks_it_reads_the_same()
    {
        string raw = $"a{Esc}[1;31mred{Esc}[0m\r\nb\rc\u200b{Esc}]0;t{Esc}\\d{Esc}]x\n{Esc}[38;5;9me{Esc}(Bf\n\ud83d\ude00{Esc}[32mg";
        OutputSnapshot whole = Read(raw);
        for (int size = 1; size < raw.Length; size++)
        {
            StyledOutput output = new(int.MaxValue);
            foreach (char[] chunk in raw.Chunk(size))
            {
                output.Append(chunk);
                output.Read(complete: false);
            }

            OutputSnapshot read = output.Read(complete: true);
            read.ToText().ShouldBe(whole.ToText());
            read.Lines.SelectMany((line, index) => line.Runs.Select(run => (index, run))).ShouldBe(whole.Lines.SelectMany((line, index) => line.Runs.Select(run => (index, run))));
        }
    }

    [Fact]
    public void Lines_let_go_at_the_start_are_counted_and_the_rest_keep_their_numbers()
    {
        StyledOutput output = new(100);
        long first = 0;
        for (int number = 0; number < 200; number++)
        {
            output.Append($"line {number}\n");
            OutputSnapshot read = output.Read(complete: false);
            read.FirstLine.ShouldBeGreaterThanOrEqualTo(first);
            first = read.FirstLine;
            read.ToText().Length.ShouldBeLessThanOrEqualTo(100);
            read.Lines.Select(line => line.Text).ShouldBe(Enumerable.Range((int)first, read.Lines.Count).Select(index => $"line {index}"));
            read.Lines[^1].Text.ShouldBe($"line {number}");
        }

        first.ShouldBeGreaterThan(150);
    }

    [Fact]
    public void A_colour_set_in_a_line_that_was_let_go_still_holds()
    {
        OutputSnapshot read = Read($"{Esc}[32m" + string.Concat(Enumerable.Repeat("green line\n", 100)), window: 50);

        read.FirstLine.ShouldBeGreaterThan(0);
        read.Lines.ShouldAllBe(line => line.Runs.Count == 1 && line.Runs[0].Color == OutputColor.Green);
    }

    [Fact]
    public void A_line_that_shrinks_again_does_not_bring_back_what_was_let_go()
    {
        StyledOutput output = new(20);
        output.Append("one\ntwo\nthree\n" + new string('x', 18));
        long first = output.Read(complete: false).FirstLine;
        output.Append("\ry");

        first.ShouldBeGreaterThan(0);
        output.Read(complete: false).FirstLine.ShouldBe(first);
    }

    [Theory]
    [InlineData("a\nb\n", 2, false)]
    [InlineData("a\nb", 2, false)]
    [InlineData("a\nb\nc", 2, true)]
    [InlineData("a\nb\n\n", 2, true)]
    [InlineData("a\nb\n\u001b[0m", 2, false)]
    [InlineData("a\nb\n\u001b[0m\r", 2, false)]
    [InlineData("a\nb\n\u001b[0m\n", 2, true)]
    [InlineData("a\nb\n\u001b[0mc\nd", 2, true)]
    [InlineData("a\nb\n\u001b[0", 2, true)]
    [InlineData("a\nb\n\u001b[0\nc", 2, true)]
    public void No_more_lines_than_there_is_room_for_are_read_and_it_says_so(string raw, int lines, bool cut)
    {
        StyledOutput output = new(int.MaxValue, mostLines: 2);
        output.Append(raw);
        OutputSnapshot read = output.Read(complete: true);

        (read.Lines.Count, read.FirstLine, output.IsCut).ShouldBe((lines, 0, cut));
        read.Lines.Select(line => line.Text).ShouldBe(["a", "b"]);
        new LineTexts(read.Lines).ShouldBe(["a", "b"]);
        new LineTexts(read.Lines)[1].ShouldBeSameAs(read.Lines[1].Text);
    }

    /// <summary>ToolOutputChanged's comment: the newest line isn't always there the next time.</summary>
    [Fact]
    public void The_newest_line_goes_away_when_it_is_written_over_with_nothing()
    {
        StyledOutput output = new(int.MaxValue);
        output.Append("a\n50%");
        output.Read(complete: false).Lines.Count.ShouldBe(2);
        output.Append($"\r{Esc}[K");

        output.Read(complete: false).Lines.Select(line => line.Text).ShouldBe(["a"]);
    }

    /// <summary>What is drawn is drawn the same again, so the engine can tell lines Saffron drew from any other (infosec, L-4).</summary>
    [Fact]
    public void Drawn_lines_are_drawn_the_same_again()
    {
        string raw = "a\tb \u200b\u0301c\n\u0301start\n\ud800 e\u0301 \U0001F600\ufe0f\n" + new string('\u202e', 3000) + $"\n{Esc}[31mred{Esc}[0m\r\n{Esc}]unfinished";
        string drawn = string.Join('\n', Read(raw).Lines.Select(line => line.Text));

        Saffron.Core.Permissions.CommandRules.ForDisplay(drawn).ShouldBe(drawn);
    }

    [Fact]
    public void A_finished_line_is_not_made_again_for_each_reading()
    {
        StyledOutput output = new(int.MaxValue);
        output.Append("finished\nnew");

        ReferenceEquals(output.Read(complete: false).Lines[0].Text, output.Read(complete: false).Lines[0].Text).ShouldBeTrue();
    }
}
