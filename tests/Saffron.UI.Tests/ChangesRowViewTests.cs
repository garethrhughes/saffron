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

    private static readonly DiffLook Panel = new(isWhole: false) { Seen = (400, 0) };
    private static readonly DiffLook Whole = new(isWhole: true) { Seen = (1000, 0) };

    private static View Line(DiffLineRow row, DiffLook? look = null)
    {
        DiffLineRowTemplate template = new(look ?? Panel);
        View view = template.Create(template.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static DiffFileRow FileRow(ChangeKind kind = ChangeKind.Modified, string path = "src/a.ts", Action<DiffFileRow>? toggle = null, Action<DiffFileRow>? retry = null) =>
        new(new ChangedFile("a:b:0", kind, path), 0, toggle ?? (_ => { }), retry ?? (_ => { }));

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
        DiffLineRowTemplate template = new(Panel);
        object Key(DiffLineKind kind) => template.KeyOf(DiffLineRow.From(new DiffLine(kind, "text", 1, 1)));

        object[] keys =
        [
            Key(DiffLineKind.Added), Key(DiffLineKind.Removed), Key(DiffLineKind.Context), Key(DiffLineKind.Hunk), Key(DiffLineKind.Note),
            template.KeyOf(FileRow()), template.KeyOf(DiffLineRow.Space(FileRow())), template.KeyOf(DiffLineRow.Pending(FileRow(), 1)), template.KeyOf(DiffLineRow.Failed(FileRow())),
        ];

        keys.Distinct().Count().ShouldBe(9);
    }

    /// <summary>ChangesWindow: 12.5 px on 21.25, 20 at each side; the gap, the header and the space are the same in the panel.</summary>
    [Fact]
    public void The_whole_windows_lines_are_larger_and_every_rows_height_is_known()
    {
        DiffLineRow line = DiffLineRow.From(new DiffLine(DiffLineKind.Added, "one", NewNumber: 1));
        View view = Line(line, Whole);

        Tree(view).OfType<Label>().Single().Margin.ShouldBe(new Thickness(20, 0, 0, 0));
        DiffFileRow first = FileRow();
        DiffFileRow later = FileRow();
        later.First = 9;
        foreach ((DiffLook look, double height) in new[] { (Panel, 20.4), (Whole, 21.25) })
        {
            look.HeightOf(line).ShouldBe(height, Tolerance);
            look.HeightOf(DiffLineRow.From(new DiffLine(DiffLineKind.Hunk, "@@ -1 +214 @@", 1, 214))).ShouldBe(26.7, Tolerance);
            (look.HeightOf(first), look.HeightOf(later), look.HeightOf(DiffLineRow.Space(first))).ShouldBe((33, 34, 8));
            look.HeightOf(DiffLineRow.Pending(first, 10)).ShouldBe(16 + (10 * height), Tolerance);
        }
    }

    [Fact]
    public void A_files_header_is_one_button_that_folds_it_and_says_its_state_as_it_changes()
    {
        List<DiffFileRow> pressed = [];
        DiffFileRow file = FileRow(toggle: pressed.Add);
        (file.State, file.Length) = (DiffFileState.Read, 1204);
        View view = Line(file);
        ContentButton button = Tree(view).OfType<ContentButton>().Single();
        Microsoft.Maui.Controls.Shapes.Path chevron = Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Path>().Single();
        Says().ShouldBe(["M", "src/a.ts", ""]);
        (SemanticProperties.GetDescription(button), Icon.GetData(chevron)).ShouldBe(("Modified, src/a.ts, open", IconPaths.Chevron));

        button.Activate();
        file.IsFolded = true;

        pressed.ShouldBe([file]);
        Says().ShouldBe(["M", "src/a.ts", "Folded, 1,204 lines"]);
        (SemanticProperties.GetDescription(button), Icon.GetData(chevron)).ShouldBe(("Modified, src/a.ts, folded, 1,204 lines", IconPaths.ChevronRight));

        // The view goes to another file: the one it left no longer reaches it.
        view.BindingContext = null;
        view.BindingContext = FileRow(ChangeKind.Deleted, "src/b.ts");
        file.IsFolded = false;
        Says().ShouldBe(["D", "src/b.ts", "Deleted, folded, not read yet"]);

        string?[] Says() => [.. Tree(view).OfType<Label>().Select(static label => label.Text)];
    }

    [Fact]
    public void A_path_too_long_for_its_header_is_cut_in_its_middle_and_what_is_said_after_it_is_whole()
    {
        DiffFileRow file = FileRow(ChangeKind.Deleted, "src/a/very/long/way/down/in/the/repository/where/nobody/looks/file.ts");
        file.Length = 88;
        View view = Line(file, new DiffLook(isWhole: false) { Seen = (380, 0) });

        string?[] says = [.. Tree(view).OfType<Label>().Select(static label => label.Text)];
        says[1]!.ShouldStartWith("src/");
        says[1]!.ShouldEndWith("file.ts");
        says[1]!.Length.ShouldBeLessThan(file.Path.Length);
        says[2].ShouldBe("Deleted, folded, 88 lines");
        SemanticProperties.GetDescription(Tree(view).OfType<ContentButton>().Single()).ShouldBe("Deleted, " + file.Path + ", folded, 88 lines");
    }

    [Fact]
    public void In_place_of_a_file_that_is_not_there_the_row_says_so_and_a_failed_one_has_try_again()
    {
        DiffFileRow file = FileRow();
        View pending = Line(DiffLineRow.Pending(file, 10));
        Tree(pending).OfType<Label>().Single().Text.ShouldBe("Not read yet.");
        file.State = DiffFileState.Reading;
        Tree(pending).OfType<Label>().Single().Text.ShouldBe("Reading\u2026");
        SemanticProperties.GetDescription(pending).ShouldBe("Reading\u2026");

        List<DiffFileRow> again = [];
        DiffFileRow bad = FileRow(retry: again.Add);
        View failed = Line(DiffLineRow.Failed(bad));
        ContentButton button = Tree(failed).OfType<ContentButton>().Single();
        button.Activate();
        again.ShouldBe([bad]);
        SemanticProperties.GetDescription(button).ShouldBe("Try again to read src/a.ts");
        Tree(failed).OfType<Label>().Select(static label => label.Text).ShouldBe([ChangesSentences.Unreadable, "Try again"]);
    }

    /// <summary>While long lines are scrolled sideways, a header stays where it is seen, and as wide as that.</summary>
    [Fact]
    public void A_header_goes_with_what_is_seen_of_the_diff_sideways()
    {
        DiffLook look = new(isWhole: false) { Seen = (400, 0) };
        View view = Line(FileRow(), look);
        Grid place = Tree(view).OfType<Grid>().First();

        look.Seen = (380, 120);

        (place.WidthRequest, place.Margin).ShouldBe((380, new Thickness(120, 0, 0, 0)));
    }

    [Fact]
    public void A_later_hunk_draws_its_line_number_between_two_dashed_lines()
    {
        View view = Line(DiffLineRow.From(new DiffLine(DiffLineKind.Hunk, "@@ -210,4 +214,6 @@", 210, 214)));

        Tree(view).OfType<Label>().Single().Text.ShouldBe("Line 214");
        Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Line>().Count().ShouldBe(2);
        Tree(view).OfType<Microsoft.Maui.Controls.Shapes.Line>().ShouldAllBe(line => line.StrokeDashArray.Count == 2);
        view.HeightRequest.ShouldBe(26.7, Tolerance);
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
