using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-14, AC-17, AC-18 and AC-25: what a card, a divider, a header and a returned block give is what they draw, all of it and nothing else.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class SaidRowsTests : IDisposable
{
    static SaidRowsTests() => PopoverHeightTests.Prepare();

    public void Dispose() => KeyboardStop.Reset();

    public static TheoryData<string, double> Rows
    {
        get
        {
            TheoryData<string, double> rows = [];
            foreach (string row in SaidRows.Makers.Keys)
            {
                foreach (double width in new[] { 420.0, 760, 1300 })
                {
                    rows.Add(row, width);
                }
            }

            return rows;
        }
    }

    /// <summary>Found by walking the view, which the selection never does: a label that a row has and doesn't give, or gives and doesn't show, is in one list alone.</summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_gives_each_text_it_draws_in_the_order_it_is_read(string kind, double width)
    {
        TranscriptRow row = SaidRows.Makers[kind]();
        View view = Laid(row, width);

        row.HasText.ShouldBeTrue();
        RowText text = row.TextAt(width)!;
        PartLabel[] labels = [.. ((IDrawsSelection)view).Texts];
        labels.Select(label => (label.Part, TextOf(label.Label))).ShouldBe(text.Parts.Select(part => (part.Id, part.Text)));
        labels.Select(label => label.Length).ShouldBe(text.Parts.Select(part => part.Text.Length));
        labels.ShouldAllBe(label => label.Label.IsPartOfSelection);
        labels.Select(label => label.Label).ShouldBe(Drawn(view), ignoreOrder: true);
        text.Parts.Select(part => part.Id).ShouldBeInOrder(SortDirection.Ascending);
        text.Parts.Select(part => part.Id).ShouldBeUnique();
    }

    [Theory]
    [InlineData("long commit", "…")]
    [InlineData("long push", "…")]
    [InlineData("returned that opens files", "…")]
    [InlineData("gate that opens files", "…")]
    [InlineData("long step", "…")]
    [InlineData("long running step", "…")]
    [InlineData("step", null)]
    [InlineData("commit", null)]
    public void What_does_not_fit_is_cut_in_the_content(string kind, string? cut)
    {
        string text = string.Concat(SaidRows.Makers[kind]().TextAt(760)!.Parts.Select(part => part.Text));

        text.Contains(DrawnCells.Cut, StringComparison.Ordinal).ShouldBe(cut is not null);
    }

    /// <summary>A branch that is cut takes all the room a branch may have, and the message's first line what is left (CommitRowLong): whole letters are a little less.</summary>
    [Theory]
    [InlineData("long commit", Metrics.CommitRow.BranchMostWidth)]
    [InlineData("commit", -1)]
    public void A_branch_that_is_cut_takes_all_its_room(string kind, double room)
    {
        SelectableLabel branch = ((IDrawsSelection)Laid(SaidRows.Makers[kind](), 760)).Texts.Single(text => text.Part == DividerTexts.Third).Label;

        branch.WidthRequest.ShouldBe(room);
    }

    /// <summary>With the branch's whole room, or the label would cut the first line again, and draw what isn't copied. A cut is to whole letters: at some of these widths no pixel is to spare.</summary>
    [Fact]
    public void A_commits_first_line_has_room_beside_a_branch_that_is_cut()
    {
        CommitRow row = (CommitRow)SaidRows.Makers["long commit"]();

        Enumerable.Range(600, 40).Where(width =>
        {
            RowText text = row.TextAt(width)!;
            double words = DrawnLetters.WidthOf(text.Find(DividerTexts.Words)!.Text, 12) + DrawnLetters.WidthOf(text.Find(DividerTexts.More)!.Text, 12);
            double time = DrawnCells.Of(text.Find(DividerTexts.Time)!.Text) * 11 * Metrics.ToolBox.MonoAdvanceEm;
            return words + Metrics.CommitRow.BranchMostWidth + time + Metrics.RetriedRow.IconSize + (4 * Metrics.RetriedRow.Gap) > width - (2 * Metrics.Transcript.PaddingHorizontal);
        }).ShouldBeEmpty();
    }

    /// <summary>An agent's name of the most letters there may be: what is beside it is still on the row, in the narrowest window as well.</summary>
    [Theory]
    [InlineData("long step", 420)]
    [InlineData("long step", 760)]
    [InlineData("long running step", 420)]
    public void The_parts_of_a_step_have_room_beside_each_other(string kind, double width)
    {
        StepHeaderRow row = (StepHeaderRow)SaidRows.Makers[kind]();
        RowText text = row.TextAt(width)!;
        string Of(int part) => text.Find(part)?.Text ?? string.Empty;

        double names = DrawnLetters.WidthOf(Of(DividerTexts.Words), 10, isBold: true) + DrawnLetters.WidthOf(Of(DividerTexts.More), 13, isBold: true) + (DrawnCells.Of(Of(DividerTexts.Third)) * 11 * Metrics.ToolBox.MonoAdvanceEm);
        double outcome = DrawnLetters.WidthOf(Of(DividerTexts.Outcome) + Of(DividerTexts.LoopEnd) + Of(DividerTexts.Working), 12);

        (names + outcome + (3 * Metrics.StepHeader.Gap)).ShouldBeLessThan(width - (2 * Metrics.Transcript.PaddingHorizontal));
        Of(DividerTexts.More).ShouldStartWith("age");
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_draws_what_of_it_is_selected_and_nothing_once_the_view_has_another(string kind, double width)
    {
        TranscriptRow row = SaidRows.Makers[kind]();
        View view = Laid(row, width);

        row.Selected = new RowSelection(TextPlace.Start, TextPlace.End);

        ((IDrawsSelection)view).Texts.ShouldAllBe(text => text.Length == 0 ? text.Label.SelectedPart == null : text.Label.SelectedPart!.Value.Length == text.Length);
        view.BindingContext = SaidRows.Makers[kind]();
        ((IDrawsSelection)view).Texts.ShouldAllBe(text => text.Label.SelectedPart == null);
    }

    /// <summary>Tab goes where it went: what became text didn't become a stop of the keyboard.</summary>
    [Theory]
    [InlineData("command", 1)]
    [InlineData("network", 1)]
    [InlineData("connection", 1)]
    [InlineData("connection with much to read", 0)]
    [InlineData("gate of commands", 0)]
    [InlineData("gate of a check with its line", 2)]
    [InlineData("search that found none", 0)]
    [InlineData("rounds", 0)]
    [InlineData("failure", 0)]
    [InlineData("commit", 0)]
    [InlineData("step", 0)]
    [InlineData("retried with a note", 0)]
    public void What_became_text_is_no_stop_of_the_keyboard(string kind, int stops)
    {
        View view = Laid(SaidRows.Makers[kind](), 760);

        ((IDrawsSelection)view).Texts.Count(text => text.Label.StyleClass?.Contains(ControlClasses.NoStop) != true).ShouldBe(stops);
    }

    /// <summary>AC-8a: a new row's text is in no name of it.</summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public void No_text_is_in_a_name(string kind, double width)
    {
        RowText text = SaidRows.Makers[kind]().TextAt(width)!;

        text.ToString().ShouldBe(nameof(RowText));
        text.Parts.ShouldAllBe(part => part.ToString() == nameof(RowPart));
    }

    private static View Laid(TranscriptRow row, double width)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        SeenCard.Lay(view, width);
        SeenCard.Lay(view, width);
        return view;
    }

    private static string TextOf(Label label) => label.FormattedText is { } styled ? string.Concat(styled.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;

    // The labels that show, but for a button's name. A path that opens is a button and what it opens in one.
    private static List<Label> Drawn(View view) => [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Where(label => IsDrawn(label, view))];

    private static bool IsDrawn(Label label, View view)
    {
        for (Element? at = label; at is not null; at = at.Parent)
        {
            if (at is VisualElement { IsVisible: false } || (at is ContentButton button && DesignId.GetId(button)?.StartsWith("a:", StringComparison.Ordinal) != true))
            {
                return false;
            }

            if (ReferenceEquals(at, view))
            {
                return true;
            }
        }

        return false;
    }
}
