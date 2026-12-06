using Saffron.UI.Agents;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-88: the lines of the Markdown view that differ from the file as saved, which the gutter marks with the accent bar.</summary>
public sealed class ChangedLinesTests
{
    [Fact]
    public void The_same_text_has_no_changed_line()
    {
        ChangedLines.Of("a\nb\nc\n", "a\nb\nc\n").ShouldBeEmpty();
    }

    [Fact]
    public void An_edited_line_is_marked_by_its_number_counted_from_one()
    {
        ChangedLines.Of("a\nb\nc\n", "a\nB\nc\n").ShouldBe([2]);
    }

    [Fact]
    public void Inserted_lines_are_marked_and_the_lines_after_them_are_not()
    {
        ChangedLines.Of("a\nb\nc\n", "a\nx\ny\nb\nc\n").ShouldBe([2, 3]);
    }

    [Fact]
    public void A_removed_line_marks_nothing_that_is_still_there()
    {
        ChangedLines.Of("a\nb\nc\n", "a\nc\n").ShouldBeEmpty();
    }

    [Fact]
    public void Two_edits_apart_are_marked_and_the_line_between_them_is_not()
    {
        ChangedLines.Of("a\nb\nc\nd\ne\n", "a\nB\nc\nD\ne\n").ShouldBe([2, 4]);
    }

    [Fact]
    public void A_file_larger_than_the_exact_comparison_marks_the_middle_between_the_first_and_last_difference()
    {
        string saved = string.Join('\n', Enumerable.Range(0, 3000).Select(index => $"line {index}"));
        string edited = string.Join('\n', Enumerable.Range(0, 3000).Select(index => index is 10 or 2990 ? $"edited {index}" : $"line {index}"));

        IReadOnlyList<int> changed = ChangedLines.Of(saved, edited);

        (changed[0], changed[^1], changed.Count).ShouldBe((11, 2991, 2981));
    }
}
