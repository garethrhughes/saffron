using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>Feature 0022, AC-5: a command's output is cleaned in Core before it is drawn.</summary>
public sealed class OutputTextTests
{
    [Fact]
    public void Colour_and_cursor_sequences_are_removed()
    {
        OutputText.Clean("\u001b[1;31merror\u001b[0m: failed\u001b[2K\n").ShouldBe("error: failed\n");
    }

    [Fact]
    public void A_title_sequence_is_removed_whichever_way_it_ends()
    {
        OutputText.Clean("\u001b]0;my title\u0007build\u001b]8;;https://x\u001b\\link\u001b]8;;\u001b\\").ShouldBe("buildlink");
    }

    [Fact]
    public void A_character_set_sequence_is_removed()
    {
        OutputText.Clean("\u001b(Bplain").ShouldBe("plain");
    }

    [Fact]
    public void A_carriage_return_keeps_only_what_was_written_after_it_on_the_line()
    {
        OutputText.Clean("first\n 10%\r 50%\r100% done\nlast").ShouldBe("first\n100% done\nlast");
    }

    [Fact]
    public void A_carriage_return_before_a_line_end_is_a_line_end()
    {
        OutputText.Clean("one\r\ntwo\r\n").ShouldBe("one\ntwo\n");
    }

    [Fact]
    public void A_carriage_return_at_the_very_end_keeps_its_line_until_more_arrives()
    {
        OutputText.Clean("50%\r").ShouldBe("50%");
    }

    [Fact]
    public void Hidden_and_direction_changing_characters_are_drawn_as_escapes()
    {
        OutputText.Clean("a‮b​c\u0007d\te\n").ShouldBe("a\\u{202E}b\\u{200B}c\\u{0007}d\te\n");
    }

    [Fact]
    public void A_sequence_not_yet_ended_is_dropped()
    {
        OutputText.Clean("text\u001b[3").ShouldBe("text");
        OutputText.Clean("text\u001b]0;tit").ShouldBe("text");
    }

    [Fact]
    public void The_last_two_non_empty_lines_are_the_tail()
    {
        OutputText.TailOf("a\n\nb\n  \nc\n").ShouldBe("b\nc");
        OutputText.TailOf("\n \n").ShouldBeNull();
    }

    [Fact]
    public void Lines_split_at_line_ends_and_drop_the_last_empty_one()
    {
        OutputText.Lines("a\nb\n").ShouldBe(["a", "b"]);
        OutputText.Lines("a\n\nb").ShouldBe(["a", string.Empty, "b"]);
        OutputText.Lines(string.Empty).ShouldBeEmpty();
    }

    /// <summary>Infosec over c90393f, L-1: a sequence never ended does not swallow what follows it.</summary>
    [Fact]
    public void Text_after_a_title_sequence_never_ended_is_shown_after_a_marker()
    {
        OutputText.Clean("a\u001b]0;title\nsecret line\n").ShouldBe("a" + OutputText.UnfinishedMarker + "\nsecret line\n");
    }

    [Fact]
    public void A_title_sequence_ends_after_4_KiB()
    {
        string cleaned = OutputText.Clean("\u001b]" + new string('x', 5000) + "after");

        cleaned.ShouldBe(OutputText.UnfinishedMarker + new string('x', 5000 - OutputText.MaxStringSequence) + "after");
    }

    [Theory]
    [InlineData("\u001b[31\nnext", "\nnext")]
    [InlineData("\u001b[31édone", "édone")]
    [InlineData("\u001b[31\u001b[0mok", "ok")]
    public void A_colour_sequence_ends_at_a_character_outside_its_grammar(string raw, string after) =>
        OutputText.Clean(raw).ShouldBe(OutputText.UnfinishedMarker + after);

    [Fact]
    public void A_colour_sequence_ends_after_64_characters()
    {
        string cleaned = OutputText.Clean("\u001b[" + new string('1', 100) + "m");

        cleaned.ShouldBe(OutputText.UnfinishedMarker + new string('1', 100 - OutputText.MaxControlSequence + 2) + "m");
    }

    [Theory]
    [InlineData('P')]
    [InlineData('_')]
    [InlineData('^')]
    [InlineData('X')]
    public void Device_and_application_strings_are_removed_as_a_title_is(char kind) =>
        OutputText.Clean("a\u001b" + kind + "payload\u001b\\b").ShouldBe("ab");

    /// <summary>Infosec over c90393f, L-3: a line's hidden characters are expanded only after it is cut.</summary>
    [Fact]
    public void A_long_line_is_cut_before_its_hidden_characters_are_drawn_as_escapes()
    {
        string cleaned = OutputText.Clean(new string('\u200b', OutputText.MaxLineCharacters + 10));

        cleaned.ShouldBe(string.Concat(Enumerable.Repeat("\\u{200B}", OutputText.MaxLineCharacters)) + "…10 more characters");
    }

    [Theory]
    [InlineData("x\u001b")]
    [InlineData("x\u001b[31")]
    [InlineData("x\u001b]0;title")]
    [InlineData("x\u001bP1$r")]
    [InlineData("x\u001b(")]
    public void A_sequence_open_at_the_end_of_finished_output_is_drawn_as_the_marker(string raw)
    {
        // Re-check of 476eff0, infosec N-1: nothing more will arrive, so the sequence is shown as unfinished; live, it is dropped.
        (OutputText.Clean(raw, complete: true), OutputText.Clean(raw)).ShouldBe(("x" + OutputText.UnfinishedMarker, "x"));
    }
}
