using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// AgentsMarkdown.dc.html colours an agent file's front matter: the <c>---</c> lines in text-secondary and each key, a
/// nested one too, in accent; nothing in the Markdown body. Only the front matter is read, and never more than
/// <see cref="FrontMatterColouring.MaxLines"/> lines.
/// </summary>
public sealed class FrontMatterColouringTests
{
    private static IReadOnlyList<FrontMatterSpan> Spans(params string[] lines) =>
        FrontMatterColouring.Spans(line => line < lines.Length ? lines[line] : null);

    [Fact]
    public void The_frames_file_colours_its_fences_and_every_key_with_its_indent()
    {
        IReadOnlyList<FrontMatterSpan> spans = Spans(
            "---", "name: developer", "returns:", "  summary: text", "---", "", "You implement the plan.");

        spans.ShouldBe(
        [
            new FrontMatterSpan(0, 0, 3, FrontMatterPart.Fence),
            new FrontMatterSpan(1, 0, 4, FrontMatterPart.Key),
            new FrontMatterSpan(2, 0, 7, FrontMatterPart.Key),
            new FrontMatterSpan(3, 0, 9, FrontMatterPart.Key),
            new FrontMatterSpan(4, 0, 3, FrontMatterPart.Fence),
        ]);
    }

    [Fact]
    public void A_file_that_does_not_start_with_a_fence_is_not_coloured()
    {
        Spans("name: developer", "---").ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_after_the_closing_fence_is_coloured()
    {
        Spans("---", "---", "key: value", "---").Count.ShouldBe(2);
    }

    [Fact]
    public void Only_the_key_is_coloured_when_its_value_has_a_colon()
    {
        Spans("---", "description: Use it: always.").ShouldContain(new FrontMatterSpan(1, 0, 11, FrontMatterPart.Key));
    }

    [Theory]
    [InlineData("  - Read")]
    [InlineData("  continued text of a value")]
    [InlineData("# a comment: here")]
    [InlineData("url:http")]
    public void A_line_that_is_not_a_key_is_not_coloured(string line)
    {
        Spans("---", line, "---").Select(span => span.Part).ShouldBe([FrontMatterPart.Fence, FrontMatterPart.Fence]);
    }

    [Fact]
    public void Windows_line_ends_and_a_byte_order_mark_still_make_a_fence()
    {
        Spans("﻿---\r", "name: a\r", "---\r").ShouldBe(
        [
            new FrontMatterSpan(0, 0, 4, FrontMatterPart.Fence),
            new FrontMatterSpan(1, 0, 4, FrontMatterPart.Key),
            new FrontMatterSpan(2, 0, 3, FrontMatterPart.Fence),
        ]);
    }

    [Fact]
    public void An_unclosed_block_is_read_no_further_than_the_bound()
    {
        int asked = 0;

        IReadOnlyList<FrontMatterSpan> spans = FrontMatterColouring.Spans(line =>
        {
            asked = Math.Max(asked, line + 1);
            return line == 0 ? "---" : "key: value";
        });

        (asked, spans.Count).ShouldBe((FrontMatterColouring.MaxLines, FrontMatterColouring.MaxLines));
    }

    // Infosec L-1 (2026-12-07): a line is read only as far as colouring needs, so a huge line costs no more than a short one.
    [Fact]
    public void A_long_line_is_read_only_to_its_start_and_a_cut_fence_is_not_a_fence()
    {
        string fenceThenText = "---" + new string(' ', 200) + "body";
        FrontMatterColouring.LineStart(fenceThenText).Length.ShouldBe(FrontMatterColouring.MostCharsRead + 1);
        IReadOnlyList<FrontMatterSpan> spans = Spans(
            "---", "name: developer", FrontMatterColouring.LineStart(fenceThenText), "model: sonnet", "---");

        spans.Count(span => span.Part == FrontMatterPart.Fence).ShouldBe(2);
        spans.ShouldContain(new FrontMatterSpan(3, 0, 5, FrontMatterPart.Key));
    }

    [Fact]
    public void A_line_within_the_read_is_read_whole()
    {
        FrontMatterColouring.LineStart("name: developer").ShouldBe("name: developer");
        FrontMatterColouring.LineStart("---  ").ShouldBe("---  ");
    }
}
