using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0039, security over 87db6154: a server's text on a card is all there, and nothing in it can push the rest out of sight.</summary>
public sealed class ServerTextTests
{
    [Theory]
    [InlineData("a\n\n\nb", "a\n\n\nb")]
    [InlineData("a\n\n\n\nb", "a\n[3 blank lines]\nb")]
    [InlineData("a\n \n\t\n \t \n  b", "a\n[3 blank lines]\n  b")]
    [InlineData("\n\n\na", "[3 blank lines]\na")]
    [InlineData("a\n\n\n", "a\n[3 blank lines]")]
    [InlineData("a\n\n\n\nb\n\n\n\nc", "a\n[3 blank lines]\nb\n[3 blank lines]\nc")]
    [InlineData("", "")]
    [InlineData("one line", "one line")]
    public void A_run_of_blank_lines_is_one_marked_line(string text, string shown) => ServerText.ForCard(text).Text.ShouldBe(shown);

    [Fact]
    public void A_long_run_of_spaces_and_tabs_is_marked()
    {
        ServerText.ForCard("a" + new string(' ', 100) + "b").Text.ShouldBe("a" + new string(' ', 100) + "b");
        ServerText.ForCard("a" + new string(' ', 3000) + "\tb").Text.ShouldBe("a [3,001 spaces] b");
    }

    [Fact]
    public void Hidden_characters_are_codes_and_make_no_blank_line() =>
        ServerText.ForCard("a\r\n\u200B\n\u2028\nb").Text.ShouldBe("a\\u{000D}\n\\u{200B}\n\\u{2028}\nb");

    /// <summary>Review 0003 of feature 0047, answer 1: a mark is known by its place, so words of the server's that look like one aren't.</summary>
    [Fact]
    public void The_places_of_the_marks_are_told_and_the_same_words_in_the_text_are_none()
    {
        string text = "[3 blank lines]\u200B [101 spaces]\n\n\n\n\u202Ea" + new string(' ', 101) + "b\n\n\n\n" + new string(' ', 200) + "c\n\n\n\n";

        (string shown, IReadOnlyList<TextMark> marks) = ServerText.ForCard(text);

        shown.ShouldStartWith("[3 blank lines]\\u{200B} [101 spaces]\n[3 blank lines]\n\\u{202E}a [101 spaces] b\n");
        marks.Select(mark => shown.Substring(mark.Start, mark.Length)).ShouldBe(["[3 blank lines]", "[101 spaces]", "[3 blank lines]", "[200 spaces]", "[4 blank lines]"]);
        marks[0].Start.ShouldBe(shown.IndexOf('\n') + 1);
        marks.Zip(marks.Skip(1), (one, next) => next.Start - one.Start - one.Length).ShouldAllBe(between => between > 0);
        ServerText.ForCard("[3 blank lines]").Marks.ShouldBeEmpty();
    }

    [Fact]
    public void A_schema_is_laid_out_to_be_read()
    {
        string shown = ServerText.Schema(JsonElement.Parse("""{"type":"object","required":["a"],"x":"one\n\n\n\ntwo"}""")).Text;

        shown.ShouldBe("""
            {
              "type": "object",
              "required": [
                "a"
              ],
              "x": "one\n\n\n\ntwo"
            }
            """.ReplaceLineEndings("\n"));
    }

    /// <summary>32 KB of nested small values is a megabyte once laid out; it is shown as it came.</summary>
    [Fact]
    public void A_schema_that_would_grow_too_long_is_shown_on_one_line()
    {
        string deep = string.Concat(Enumerable.Repeat("[", 30)) + string.Join(',', Enumerable.Repeat("0", 15_000)) + string.Concat(Enumerable.Repeat("]", 30));
        string json = "{\"type\":\"object\",\"x\":" + deep + "}";

        ServerText.Schema(JsonElement.Parse(json)).Text.ShouldBe(json);
    }
}
