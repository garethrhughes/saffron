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
    public void Added_removed_and_plain_lines_are_pooled_apart_and_the_secondary_ones_together()
    {
        static object Key(DiffLineKind kind) => DiffLineRowTemplate.Instance.KeyOf(DiffLineRow.From(new DiffLine(kind, "text")));

        object[] keys = [Key(DiffLineKind.Added), Key(DiffLineKind.Removed), Key(DiffLineKind.Context), Key(DiffLineKind.Hunk)];

        keys.Distinct().Count().ShouldBe(4);
        Key(DiffLineKind.Note).ShouldBeSameAs(Key(DiffLineKind.Hunk));
        DiffLineRowTemplate.Instance.KeyOf(DiffLineRow.FileHeader("a.txt")).ShouldBeSameAs(Key(DiffLineKind.Hunk));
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
