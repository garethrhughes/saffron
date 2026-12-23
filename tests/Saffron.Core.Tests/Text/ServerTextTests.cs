using System.Text.Json;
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
    public void A_run_of_blank_lines_is_one_marked_line(string text, string shown) => ServerText.ForCard(text).ShouldBe(shown);

    [Fact]
    public void A_long_run_of_spaces_and_tabs_is_marked()
    {
        ServerText.ForCard("a" + new string(' ', 100) + "b").ShouldBe("a" + new string(' ', 100) + "b");
        ServerText.ForCard("a" + new string(' ', 3000) + "\tb").ShouldBe("a [3,001 spaces] b");
    }

    [Fact]
    public void Hidden_characters_are_codes_and_make_no_blank_line() =>
        ServerText.ForCard("a\r\n\u200B\n\u2028\nb").ShouldBe("a\\u{000D}\n\\u{200B}\n\\u{2028}\nb");

    [Fact]
    public void A_schema_is_laid_out_to_be_read()
    {
        string shown = ServerText.Schema(JsonElement.Parse("""{"type":"object","required":["a"],"x":"one\n\n\n\ntwo"}"""));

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

        ServerText.Schema(JsonElement.Parse(json)).ShouldBe(json);
    }
}
