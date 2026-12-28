using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>The lines of a file and of a text to read in a dialog (feature 0048, AC-14, AC-23 and AC-24): what is copied of them is what they were, line for line.</summary>
public sealed class FileLineRowTests
{
    private static readonly RowSelection All = new(TextPlace.Start, TextPlace.End);

    private static PlainSelection CopyOf(IReadOnlyList<FileLine> lines) =>
        PlainText.Of([.. lines.Select(static line => new SelectedRow(new FileLineRow(line).TextAt(0)!, All, FollowsTheLast: true))])!;

    /// <summary>Place 7: a line over 1,000 characters is several rows, and an empty one has a row that says nothing.</summary>
    [Fact]
    public void A_long_line_is_copied_as_one_and_an_empty_one_is_kept()
    {
        string text = new string('x', 2_500) + "\n\n  after";

        DialogText dialog = DialogText.Of(text);

        dialog.Rows.Count.ShouldBe(5);
        CopyOf(dialog.Rows).Text.ShouldBe(text);
    }

    [Fact]
    public void A_line_cut_in_the_file_view_is_copied_with_its_marker()
    {
        IReadOnlyList<FileLine> lines = FileViewSentences.LinesOf("a\n" + new string('b', FileViewSentences.MaxLineCharacters + 5));

        CopyOf(lines).Text.ShouldBe("a\n" + lines[1].Text);
        lines[1].Text.ShouldEndWith("characters");
    }

    [Fact]
    public void Only_a_line_with_a_code_of_Saffrons_says_that_there_is_one()
    {
        CopyOf(DialogText.Of("rm\u200b x").Rows).ShouldSatisfyAllConditions(
            copy => copy.Text.ShouldBe("rm\\u{200B} x"), copy => copy.HoldsCodes.ShouldBeTrue());
        CopyOf(DialogText.Of(@"printf '\u{200B}'").Rows).HoldsCodes.ShouldBeFalse();
    }

    [Fact]
    public void A_row_says_nothing_of_its_text() => new FileLineRow(new FileLine("s3cret")).ToString().ShouldBe(nameof(FileLineRow));

    /// <summary>Ctrl+A in the longest file there is, 2 MiB of short lines: each line once, not each for each.</summary>
    [Fact]
    public void A_file_of_very_many_lines_is_taken_whole()
    {
        FileLine[] lines = [.. Enumerable.Range(0, 200_000).Select(static number => new FileLine("line"))];

        CopyOf(lines).Lines.ShouldBe(200_000);
    }
}
