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
}
