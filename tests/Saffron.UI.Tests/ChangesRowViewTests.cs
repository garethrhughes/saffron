using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The Changes panel's row views, built as the lists build them, for what a view model test cannot see (feature 0005,
/// sections 10.1 and 10.4): the names assistive technology reads, what a pooled view keeps of the row before, and the
/// sizes the rows are given. The accessibility tree itself is checked on Linux by scripts/fidelity/drive_slice2d.py.
/// </summary>
public sealed class ChangesRowViewTests
{
    private const double Tolerance = 1e-9;

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static View Line(DiffLineRow row)
    {
        View view = DiffLineRowTemplate.Instance.Create(DiffLineRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static View File(ChangedFileRow row)
    {
        View view = ChangedFileRowTemplate.Instance.Create(ChangedFileRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static ChangedFileRow Row(ChangeKind kind, string path, Action<ChangedFileRow>? select = null) =>
        new(new ChangedFile("a:b:0", kind, path), select ?? (_ => { }));

    private static Border SelectionOf(View view) => Tree(view).OfType<Border>().Single();

    [Fact]
    public void A_diff_line_draws_its_text_and_is_named_with_its_kind_first()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Added, "  provider: Provider,", NewNumber: 6)));

        Tree(view).OfType<Label>().Single().Text.ShouldBe("+   provider: Provider,");
        SemanticProperties.GetDescription(view).ShouldBe("Added: provider: Provider,");
        AutomationProperties.GetIsInAccessibleTree(view).ShouldBe(true);
    }

    [Fact]
    public void A_diff_line_is_one_fixed_height_and_is_cut_at_its_edge()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Context, new string('x', 5000), 1, 1)));

        view.HeightRequest.ShouldBe(20.4, Tolerance);
        ((ContentView)view).IsClippedToBounds.ShouldBeTrue();
        Tree(view).OfType<Label>().Single().Margin.ShouldBe(new Thickness(16, 0, 0, 0));
    }

    [Fact]
    public void A_pooled_line_view_takes_the_next_rows_text_and_name()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Added, "one", NewNumber: 1)));

        view.BindingContext = DiffLineRow.From(new DiffLine(DiffLineKind.Added, "two", NewNumber: 2));

        Tree(view).OfType<Label>().Single().Text.ShouldBe("+ two");
        SemanticProperties.GetDescription(view).ShouldBe("Added: two");
    }

    [Fact]
    public void Each_look_of_a_diff_line_is_pooled_apart()
    {
        static object Key(DiffLineKind kind) => DiffLineRowTemplate.Instance.KeyOf(DiffLineRow.From(new DiffLine(kind, "text", 1, 1)));

        object[] keys =
        [
            Key(DiffLineKind.Added), Key(DiffLineKind.Removed), Key(DiffLineKind.Context), Key(DiffLineKind.Hunk), Key(DiffLineKind.Note),
            DiffLineRowTemplate.Instance.KeyOf(DiffLineRow.FileHeader("a.txt")),
        ];

        keys.Distinct().Count().ShouldBe(6);
    }

    [Fact]
    public void A_later_hunk_draws_its_line_number_between_two_dashed_lines()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Hunk, "@@ -210,4 +214,6 @@", 210, 214)));

        Tree(view).OfType<Label>().Single().Text.ShouldBe("Line 214");
        Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Line>().Count().ShouldBe(2);
        Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Line>().ShouldAllBe(line => line.StrokeDashArray.Count == 2);
        view.HeightRequest.ShouldBe(Metrics.DiffPanel.DiffLineHeight, Tolerance);
    }

    [Fact]
    public void A_line_with_hidden_characters_draws_each_as_a_tag_and_a_pooled_view_drops_them()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Added, "a\uFFFDb", NewNumber: 1, Hidden: [new HiddenCharacter(1, 0x202E)])));

        Tree(view).OfType<Border>().Single().Content.ShouldBeOfType<SelectableLabel>().Text.ShouldBe("U+202E");
        Tree(view).OfType<Label>().Where(label => label.IsVisible && label.Parent is not Border).Select(label => label.Text).ShouldBe(["+ a", "b"]);

        view.BindingContext = DiffLineRow.From(new DiffLine(DiffLineKind.Added, "plain", NewNumber: 2));

        Tree(view).OfType<Border>().ShouldBeEmpty();
        Tree(view).OfType<Label>().Single(label => label.IsVisible).Text.ShouldBe("+ plain");
    }

    [Fact]
    public void A_renamed_rows_mark_is_r_and_its_path_names_both()
    {
        View view = File(new ChangedFileRow(new ChangedFile("a:b:0", ChangeKind.Renamed, "src/b.ts", "src/a.ts"), _ => { }));

        Tree(view).OfType<Label>().Select(label => label.Text).ShouldBe(["R", "src/{a.ts \u2192 b.ts}"]);
    }

    [Fact]
    public void A_file_row_is_a_button_named_with_its_kind_that_selects_its_file()
    {
        List<ChangedFileRow> selected = [];
        ChangedFileRow row = Row(ChangeKind.Modified, "src/core/session.ts", selected.Add);
        View view = File(row);

        ContentButton button = Tree(view).OfType<ContentButton>().Single();
        button.Activate();

        SemanticProperties.GetDescription(button).ShouldBe("Modified, src/core/session.ts");
        button.Variant.ShouldBe(ButtonVariant.FileRow);
        selected.ShouldBe([row]);
        Tree(view).OfType<Label>().Select(label => label.Text).ShouldBe(["M", "src/core/session.ts"]);
        view.HeightRequest.ShouldBe(Metrics.DiffPanel.FileRowSlot, Tolerance);
    }

    [Fact]
    public void The_selected_rows_fill_follows_the_row_and_a_pooled_view_never_keeps_it()
    {
        ChangedFileRow row = Row(ChangeKind.Modified, "a.txt");
        View view = File(row);
        SelectionOf(view).IsVisible.ShouldBeFalse();

        row.IsSelected = true;
        SelectionOf(view).IsVisible.ShouldBeTrue();

        // The view goes back to the pool and comes out for a row that is not selected.
        view.BindingContext = null;
        view.BindingContext = Row(ChangeKind.Added, "b.txt");
        SelectionOf(view).IsVisible.ShouldBeFalse();

        // The row it left no longer reaches it.
        row.IsSelected = false;
        row.IsSelected = true;
        SelectionOf(view).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_row_that_counts_the_files_not_listed_is_text_and_not_a_button()
    {
        View view = File(new ChangedFileRow(312));

        Tree(view).OfType<ContentButton>().ShouldBeEmpty();
        Tree(view).OfType<Label>().Single().Text.ShouldBe("and 312 more files");
        view.HeightRequest.ShouldBe(Metrics.DiffPanel.FileRowSlot, Tolerance);
    }
}
