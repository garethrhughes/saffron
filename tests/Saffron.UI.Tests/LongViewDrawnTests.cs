using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// All the changed files under each other (feature 0050, AC-13), as they are drawn: the header at the top is that of the file under it, what the reader sees stays where it is
/// as files are read, folded and opened, and a copy says what isn't in it. On the desktop <c>check-scrolling.sh</c> does the same with the wheel and the keys.
/// </summary>
public sealed class LongViewDrawnTests : IDisposable
{
    private const int LinesInAFile = 30;

    private readonly Harness _harness = new();
    private readonly ThreadViewModel _thread;
    private readonly ChangesView _view;
    private readonly VirtualList _diff;
    private readonly ShownPlace _shown;

    static LongViewDrawnTests() => PopoverHeightTests.Prepare();

    public LongViewDrawnTests()
    {
        _thread = new ThreadViewModel(_harness.Services, Fixtures.MainThread);
        ChangesView view = null!;
        Do(() => view = new ChangesView { BindingContext = _thread.Changes });
        _view = view;
        _diff = (VirtualList)view.FindByName("DiffList");
        _shown = new ShownPlace(_harness, view, () => view.TextSurface, 420, 700);
    }

    public void Dispose()
    {
        Do(_thread.Dispose);
        _harness.Dispose();
    }

    private ChangesViewModel Panel => _thread.Changes;

    private FakeChangesService Changes => _harness.World.Changes;

    private void Do(Action act) => _harness.Ui.Run(() =>
    {
        act();
        return true;
    });

    private T Of<T>(Func<T> read) => _harness.Ui.Run(read);

    private static string Path(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"src/file-{ordinal:D2}.ts");

    private static string Line(int ordinal, int number) => string.Create(CultureInfo.InvariantCulture, $"line {number:D2} of file {ordinal:D2}");

    private void Lists(int count, string snapshot = "a:b", ChangesScope scope = ChangesScope.ThisRound, int more = 0)
    {
        ChangedFile[] files = [.. Enumerable.Range(0, count).Select(ordinal => new ChangedFile(string.Create(CultureInfo.InvariantCulture, $"{snapshot}:{ordinal}"), ChangeKind.Modified, Path(ordinal)))];
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            ChangedFile file = files[ordinal];
            Changes.SetFile(
                new FileDiffHeader(file.Id, file.Path, file.Kind, FileDiffKind.Text, 1, 1, IsLink: false, "100644", "100644"),
                [new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@"), .. Enumerable.Range(1, LinesInAFile).Select(number => new DiffLine(DiffLineKind.Added, Line(ordinal, number), NewNumber: number))]);
        }

        Changes.Set(Fixtures.MainThread, FakeChangesService.Listing(scope, files) with { MoreFiles = more });
    }

    private async Task OpensAsync()
    {
        Do(Panel.Open);
        await ReadAsync();
    }

    /// <summary>Everything near the view is read, and drawn: a file that came in may have brought another near, also while the view was being laid out.</summary>
    private async Task ReadAsync(ShownPlace? place = null)
    {
        await _harness.Ui.Until(() => Panel.IsLoaded);
        int opened;
        do
        {
            await _harness.Ui.Until(() => !Panel.IsFileLoading);
            opened = Changes.Opened.Count;
            (place ?? _shown).Settle();
        }
        while (Changes.Opened.Count != opened || Of(() => Panel.IsFileLoading));
    }

    /// <summary>The wheel, as far as the list goes.</summary>
    private void Scrolls(double to)
    {
        Do(() =>
        {
            Panel.UserMoved();
            ((IScrollViewController)_diff).SetScrolledPosition(_diff.ScrollX, Math.Clamp(to, 0, Math.Max(0, _diff.Extent - _diff.Height)));
        });
        _shown.Settle();
    }

    private bool Press(string key) => Of(() => KeyboardStop.GetKeys((View)_view.FindByName("DiffStop"))!(new KeyChord(KeyModifiers.None, key)));

    /// <summary>The row at the diff's top edge and how much of it is above.</summary>
    private (string Text, double Over) Top() => Of(() =>
    {
        int top = _diff.IndexAt(0);
        return (Panel.Lines[top].Text, Math.Round(-_diff.ShownTopOf(top), 1));
    });

    /// <summary>The lines with nothing over them: neither the panel's edges nor the header that stays at the top.</summary>
    private string[] WhollySeen()
    {
        double under = AtTheTop()?.Height ?? 0;
        return Of(() => Enumerable.Range(Math.Max(0, _diff.IndexAt(0)), _diff.IndexAt(_diff.Height) - Math.Max(0, _diff.IndexAt(0)) + 1)
            .Where(row => _diff.ShownTopOf(row) >= under - 0.01 && _diff.ShownTopOf(row) + Metrics.DiffPanel.DiffLineHeight <= _diff.Height + 0.01).Select(row => Panel.Lines[row].Text.TrimStart('+', ' ')).ToArray());
    }

    private double TopOf(int ordinal) => Of(() => _diff.ShownTopOf(Panel.Sections[ordinal].First));

    /// <summary>The header that stays at the top, when it does: its file and its height.</summary>
    private (string Path, double Height)? AtTheTop() => Of(() =>
    {
        ContentView header = (ContentView)_view.FindByName("TopHeader");
        return header.IsVisible ? (((DiffFileRow)header.Content!.BindingContext).Path, header.HeightRequest) : ((string, double)?)null;
    });

    [Fact]
    public async Task The_header_at_the_top_is_always_the_one_of_the_file_under_it()
    {
        Lists(8);
        await OpensAsync();
        AtTheTop().ShouldBeNull();

        // By steps smaller than a header, and by leaps over many files, down and up.
        double end = Of(() => _diff.Extent);
        double[] stops = [.. Enumerable.Range(0, 200).Select(static step => step * 7d), end, 3, end / 2, 11, end / 3, 1500];
        foreach (double stop in stops)
        {
            Scrolls(stop);
            await ReadAsync();
            (int File, double Top, double Next) at = Of(() =>
            {
                DiffFileRow file = Panel.Sections.Last(file => _diff.ShownTopOf(file.First) <= 0);
                return (file.Ordinal, _diff.ShownTopOf(file.First), file.Ordinal + 1 < Panel.Sections.Count ? _diff.ShownTopOf(file.First + file.Count) : double.MaxValue);
            });
            (string, double)? expected = at.Top == 0 || at.Next < 1 ? null : (Path(at.File), Math.Min(34, Math.Floor(at.Next)));
            AtTheTop().ShouldBe(expected, string.Create(CultureInfo.InvariantCulture, $"at {stop}"));
            Of(() => Panel.Selected!.Path).ShouldBe(Path(at.File));
        }
    }

    [Fact]
    public async Task What_is_seen_stays_where_it_is_as_a_file_above_is_read()
    {
        Lists(12);
        await OpensAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() => Panel.Select(Panel.Files[6]));
        await ReadAsync();
        Changes.OpenWaitsFor = hold.Task;

        // A leap back to a file whose neighbours above aren't read, and on into its lines.
        Do(() => Panel.Select(Panel.Files[10]));
        _shown.Settle();
        Scrolls(Of(() => _diff.ScrollY) + 1);
        (string Text, double Over) before = Top();
        double next = TopOf(11);
        Of(() => Panel.Sections[9].State).ShouldNotBe(DiffFileState.Read);

        hold.SetResult();
        await ReadAsync();

        Of(() => Panel.Sections[9].State).ShouldBe(DiffFileState.Read);
        Top().ShouldBe(before);
        TopOf(11).ShouldBeGreaterThan(next);
    }

    [Fact]
    public async Task Come_to_from_below_a_file_is_read_with_its_last_lines_over_the_next_ones_header()
    {
        Lists(12);
        await OpensAsync();
        Do(() => Panel.Select(Panel.Files[8]));
        await ReadAsync();
        // The first of those read around it: the one over it isn't.
        int first = Of(() => Panel.Sections.Last(file => file.Ordinal < 8 && file.State != DiffFileState.Read).Ordinal + 1);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;
        Scrolls(Of(() => _diff.ScrollY) + TopOf(first) - 100);
        double next = TopOf(first);
        next.ShouldBe(100, 1);
        Of(() => Panel.Sections[first - 1].State).ShouldNotBe(DiffFileState.Read);

        hold.SetResult();
        await ReadAsync();

        Of(() => Panel.Sections[first - 1].State).ShouldBe(DiffFileState.Read);
        TopOf(first).ShouldBe(next, 1);
        _shown.Drawn.ShouldContain(Line(first - 1, LinesInAFile));
    }

    /// <summary>AC-13a: the user is in the space kept for a file's lines as they come. Its header stays where it was over the view, so what is seen is as far into the file as before.</summary>
    [Fact]
    public async Task In_the_space_kept_for_a_file_the_place_stays_as_its_lines_come()
    {
        Lists(12);
        await OpensAsync();
        int next = Of(() => Panel.Sections.First(static file => file.State == DiffFileState.NotRead).Ordinal);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;
        Scrolls(Of(() => _diff.ScrollY) + TopOf(next) + 150);
        Top().Text.ShouldBe(ChangesSentences.ReadingFile);
        TopOf(next).ShouldBe(-150, 1);

        hold.SetResult();
        await ReadAsync();

        Of(() => Panel.Sections[next].State).ShouldBe(DiffFileState.Read);
        TopOf(next).ShouldBe(-150, 1);
        Top().Text.ShouldContain(string.Create(CultureInfo.InvariantCulture, $"of file {next:D2}"));
    }

    [Fact]
    public async Task Folding_the_file_in_view_brings_its_header_to_the_top_and_opening_it_goes_nowhere()
    {
        Lists(6);
        await OpensAsync();
        Scrolls(300);
        await ReadAsync();
        AtTheTop()!.Value.Path.ShouldBe(Path(0));

        // The header at the top is the same button.
        Do(() => ((IVisualTreeElement)_view.FindByName("TopHeader")).GetVisualTreeDescendants().OfType<ContentButton>().Single().Activate());
        await ReadAsync();
        Top().ShouldBe((Path(0), 0));
        TopOf(1).ShouldBe(33, 1);

        Press(KeyboardStop.Space).ShouldBeTrue();
        await ReadAsync();
        Top().ShouldBe((Path(0), 0));
        _shown.Drawn.ShouldContain(Line(0, 1));
    }

    [Fact]
    public async Task Folding_a_file_above_or_under_the_one_in_view_moves_nothing()
    {
        Lists(6);
        await OpensAsync();
        Scrolls(1000);
        await ReadAsync();
        (string Text, double Over) before = Top();
        before.Text.ShouldContain("file 01");

        Do(() => Panel.Sections[0].ToggleCommand.Execute(null));
        await ReadAsync();
        Top().ShouldBe(before);
        Do(() => Panel.Sections[2].ToggleCommand.Execute(null));
        await ReadAsync();
        Top().ShouldBe(before);
        Do(() => Panel.Sections[0].ToggleCommand.Execute(null));
        await ReadAsync();
        Top().ShouldBe(before);
    }

    /// <summary>The owner's case: 40 files, from the first line to the last with a key, none passed over; and in the other scope.</summary>
    [Theory]
    [InlineData(ChangesScope.ThisRound)]
    [InlineData(ChangesScope.WholeThread)]
    public async Task Forty_files_are_read_from_the_first_line_to_the_last_page_by_page(ChangesScope scope)
    {
        Lists(40, scope: scope);
        Do(() => Panel.SelectScope(scope));
        await OpensAsync();
        HashSet<string> seen = [];
        List<int> marked = [];

        for (int page = 0; page < 400; page++)
        {
            seen.UnionWith(WhollySeen());
            marked.Add(Of(() => Panel.Selected!.Path) is { } path ? int.Parse(path.AsSpan(9, 2), CultureInfo.InvariantCulture) : -1);
            double at = Of(() => _diff.ScrollY);
            Press(KeyboardStop.PageDown).ShouldBeTrue();
            _shown.Settle();
            await ReadAsync();
            if (Of(() => _diff.ScrollY) == at)
            {
                break;
            }
        }

        string[] all = [.. Enumerable.Range(0, 40).SelectMany(static ordinal => Enumerable.Range(1, LinesInAFile).Select(number => Line(ordinal, number)))];
        all.Where(line => !seen.Contains(line)).ShouldBeEmpty();
        marked.ShouldBe(marked.Order());
        Of(() => Panel.Sections.All(static file => file.State == DiffFileState.Read)).ShouldBeTrue();
    }

    [Fact]
    public async Task End_goes_to_the_last_line_also_when_the_last_files_are_read_only_then()
    {
        Lists(40);
        await OpensAsync();

        Press(KeyboardStop.End).ShouldBeTrue();
        await ReadAsync();

        _shown.Drawn.ShouldContain(Line(39, LinesInAFile));
        Of(() => _diff.Extent - _diff.Height - _diff.ScrollY).ShouldBe(0, 1);
        Changes.Opened.Count.ShouldBeLessThan(8);

        Press(KeyboardStop.Home).ShouldBeTrue();
        await ReadAsync();
        Top().ShouldBe((Path(0), 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task After_End_a_file_that_is_opened_stays_where_it_is_and_what_is_added_moves_nothing(int presses)
    {
        Lists(12);
        await OpensAsync();
        Do(() => Panel.Sections[11].ToggleCommand.Execute(null));
        for (int press = 0; press < presses; press++)
        {
            Press(KeyboardStop.End).ShouldBeTrue();
            await ReadAsync();
        }

        double header = TopOf(11);
        double at = Of(() => _diff.ScrollY);
        header.ShouldBeGreaterThan(300);

        Do(() => Panel.Sections[11].ToggleCommand.Execute(null));
        await ReadAsync();

        (Of(() => _diff.ScrollY), TopOf(11)).ShouldBe((at, header));
        _shown.Drawn.ShouldContain(Line(11, 1));
    }

    [Fact]
    public async Task The_place_and_the_folds_are_the_same_in_the_whole_window_and_back()
    {
        Lists(10);
        await OpensAsync();
        Do(() => Panel.Sections[0].ToggleCommand.Execute(null));
        await ReadAsync();
        Scrolls(1500);
        await ReadAsync();
        (string Text, double Over) before = Top();

        ShownPlace window = new(_harness, _view, () => _view.TextSurface, 1384, 856);
        Do(() => _view.Arrange(whole: true, narrow: false, hasRequest: false));
        window.Settle();
        await ReadAsync(window);
        Of(() => Panel.Sections[0].IsFolded).ShouldBeTrue();
        Top().Text.ShouldBe(before.Text);
        Sides().ShouldBe([Metrics.ChangesWindow.DiffLinePaddingHorizontal]);

        Do(() => _view.Arrange(whole: false, narrow: false, hasRequest: false));
        await ReadAsync();
        Top().ShouldBe(before);
        Sides().ShouldBe([Metrics.DiffPanel.DiffLinePaddingHorizontal]);
        Of(() => Panel.Sections[0].IsFolded).ShouldBeTrue();
    }

    /// <summary>The whole window is higher, so a line near the end can't be at its top; back in the panel it is again.</summary>
    [Fact]
    public async Task A_line_near_the_end_is_at_the_top_again_when_the_panel_comes_back()
    {
        Lists(4);
        await OpensAsync();
        Do(() => Panel.Select(Panel.Files[3]));
        await ReadAsync();
        Scrolls(Of(() => _diff.ScrollY) + 105);
        await ReadAsync();
        (string Text, double Over) before = Top();

        ShownPlace window = new(_harness, _view, () => _view.TextSurface, 1384, 1300);
        Do(() => _view.Arrange(whole: true, narrow: false, hasRequest: false));
        window.Settle();
        await ReadAsync(window);
        Top().Text.ShouldNotBe(before.Text);

        Do(() => _view.Arrange(whole: false, narrow: false, hasRequest: false));
        await ReadAsync();
        Top().ShouldBe(before);
    }

    /// <summary>A header, and the words of a gap in the middle, are as wide as what is seen of the diff, also once that is another width than they were first drawn at.</summary>
    [Fact]
    public async Task What_stays_in_view_is_as_wide_as_the_diff_after_it_changes_its_width()
    {
        Lists(2);
        await OpensAsync();
        ShownPlace window = new(_harness, _view, () => _view.TextSurface, 1384, 700);
        foreach (bool narrow in (bool[])[true, false, true])
        {
            Do(() => _view.Arrange(whole: true, narrow: narrow, hasRequest: false));
            window.Settle();
            await ReadAsync(window);
            Of(() => ((IVisualTreeElement)_diff).GetVisualTreeDescendants().OfType<ContentButton>().Where(static header => header.BindingContext is DiffFileRow && header.IsVisible)
                .Select(static header => header.Width).Distinct().ToArray()).ShouldBe([Of(() => _diff.Width)], $"narrow {narrow}");
        }
    }

    /// <summary>"Show it" in a narrow window closes the panel, which would lie on the card: opened again, it is where it was, with what was folded.</summary>
    [Fact]
    public async Task The_place_and_the_folds_are_the_same_after_show_it_and_back()
    {
        Lists(10);
        await OpensAsync();
        Do(() => _view.Arrange(whole: true, narrow: true, hasRequest: true));
        ShownPlace window = new(_harness, _view, () => _view.TextSurface, 904, 596);
        window.Settle();
        Do(() => Panel.Sections[0].ToggleCommand.Execute(null));
        await ReadAsync(window);
        Scrolls(1500);
        await ReadAsync(window);
        (string Text, double Over) before = Top();

        Do(() => _view.Arrange(whole: false, narrow: true, hasRequest: true));
        Do(() => _view.IsVisible = false);
        await _harness.Ui.Until(() => !Panel.Sections.Any(section => section.State == DiffFileState.Reading));
        Do(() => _view.IsVisible = true);
        Do(() => _view.Arrange(whole: true, narrow: true, hasRequest: false));
        window.Settle();
        await ReadAsync(window);

        Top().ShouldBe(before);
        Of(() => Panel.Sections.Select(section => section.IsFolded).ToArray()).ShouldBe([true, .. Enumerable.Repeat(false, 9)]);
    }

    /// <summary>How far from the left the lines in view begin: a line made for the panel is not one of the whole window's.</summary>
    private double[] Sides() => Of(() => ((IVisualTreeElement)_diff).GetVisualTreeDescendants().OfType<SelectableLabel>()
        .Where(label => label is { Parent: Grid { Parent: View { IsVisible: true, BindingContext: DiffLineRow { Kind: DiffRowKind.Added } } } }).Select(label => label.Margin.Left).Distinct().ToArray());

    [Fact]
    public async Task When_the_changes_are_read_again_the_line_in_view_is_still_in_view()
    {
        Lists(12);
        await OpensAsync();
        Do(() => Panel.Select(Panel.Files[7]));
        await ReadAsync();
        Scrolls(Of(() => _diff.ScrollY) + 205);
        await ReadAsync();
        (string Text, double Over) before = Top();
        before.Text.ShouldContain("file 07");

        Lists(12, "b:c");
        await _harness.Ui.Until(() => Panel.Sections[0].Id == "b:c:0");
        _shown.Settle();
        await ReadAsync();

        Top().ShouldBe(before);
        Of(() => Panel.Selected!.Path).ShouldBe(Path(7));
    }

    [Fact]
    public async Task A_copy_across_files_names_those_whose_lines_are_not_in_it_and_the_notice_says_so()
    {
        Lists(4);
        await OpensAsync();
        Do(() => Panel.Sections[1].ToggleCommand.Execute(null));
        await ReadAsync();

        Scrolls(400);
        await ReadAsync();
        _shown.Drag(_shown.PointOf(Line(0, 28)), _shown.PointOf(Line(2, 2), Line(2, 2).Length));
        string copied = await _shown.CopyAsync();

        copied.ShouldBe(string.Join('\n', Enumerable.Range(28, 3).Select(static number => Line(0, number))) + $"\n\n{Path(1)}\n(Folded: 30 lines not copied.)\n\n{Path(2)}\n{Line(2, 1)}\n{Line(2, 2)}");
        Of(() => Panel.Selectable!.Selection.Notice).ShouldContain(ChangesSentences.CopyLeavesOut);
    }

    /// <summary>The notice is of the copy: a file that is read after it, under what is selected, changes nothing of either.</summary>
    [Fact]
    public async Task The_notice_of_a_copy_stays_as_another_file_is_read()
    {
        Lists(12);
        await OpensAsync();
        Do(() => Panel.Sections[1].ToggleCommand.Execute(null));
        await ReadAsync();
        Scrolls(400);
        await ReadAsync();
        _shown.Drag(_shown.PointOf(Line(0, 28)), _shown.PointOf(Line(2, 2), 4));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;
        int far = Of(() => Panel.Sections.First(static file => file.State == DiffFileState.NotRead).Ordinal);
        Do(() => Panel.ShowsRows(0, Panel.Sections[far].First, 0, 0));
        await _shown.CopyAsync();
        string notice = Of(() => Panel.Selectable!.Selection.Notice);
        notice.ShouldContain(ChangesSentences.CopyLeavesOut);

        hold.SetResult();
        await _harness.Ui.Until(() => Panel.Sections[far].State == DiffFileState.Read);

        Of(() => (Panel.Selectable!.Selection.Exists, Panel.Selectable!.Selection.Notice)).ShouldBe((true, notice));
    }

    /// <summary>All of it is selected, and then the user goes to a file whose lines don't come: it is deleted or long, and is counted; or it can't be read.</summary>
    [Theory]
    [InlineData("deleted", 5)]
    [InlineData("deleted", 11)]
    [InlineData("long", 5)]
    [InlineData("long", 11)]
    [InlineData("fails", 5)]
    [InlineData("fails", 11)]
    public async Task All_of_it_stays_selected_as_a_file_is_counted_or_cannot_be_read(string what, int ordinal)
    {
        Lists(12);
        ChangedFile[] files = [.. Enumerable.Range(0, 12).Select(at => new ChangedFile(string.Create(CultureInfo.InvariantCulture, $"a:b:{at}"), ChangeKind.Modified, Path(at)))];
        const int lines = ChangesViewModel.MostOpenLines + 200;
        files[ordinal] = files[ordinal] with { Kind = what == "deleted" ? ChangeKind.Deleted : ChangeKind.Modified, Id = what == "fails" ? "a:b:gone" : files[ordinal].Id };
        if (what != "fails")
        {
            Changes.SetFile(
                new FileDiffHeader(files[ordinal].Id, Path(ordinal), files[ordinal].Kind, FileDiffKind.Text, 1, 1, IsLink: false, "100644", "100644", Lines: lines),
                [new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@"), .. Enumerable.Range(1, lines).Select(number => new DiffLine(DiffLineKind.Added, Line(ordinal, number), NewNumber: number))]);
        }

        Changes.Set(Fixtures.MainThread, FakeChangesService.Listing(ChangesScope.ThisRound, files));
        await OpensAsync();
        _shown.Press(_shown.PointOf(Line(0, 1)));
        _shown.Release();
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        Of(() => Panel.Sections[ordinal].State).ShouldBe(DiffFileState.NotRead);

        Do(() => Panel.Select(Panel.Files[ordinal]));
        await ReadAsync();

        Of(() => Panel.Sections[ordinal].State).ShouldBe(what == "fails" ? DiffFileState.Failed : DiffFileState.Counted);
        Of(() => Panel.Selectable!.Selection.Exists).ShouldBeTrue();
        string copied = await _shown.CopyAsync();
        copied.ShouldStartWith(Path(0) + "\n");
        copied.ShouldContain($"{Path(ordinal)}\n{(what == "fails" ? "(Couldn't be read: its lines aren't copied.)" : "(Folded: 1,200 lines not copied.)")}");
        copied.ShouldContain(Path(11));
        Of(() => Panel.Selectable!.Selection.Notice).ShouldContain(ChangesSentences.CopyLeavesOut);
    }

    /// <summary>All of it goes on to the lines of the last file, which are read only once the user comes to them (AC-13f).</summary>
    [Fact]
    public async Task All_of_it_has_the_last_files_lines_once_they_are_read()
    {
        Lists(12);
        await OpensAsync();
        _shown.Press(_shown.PointOf(Line(0, 1)));
        _shown.Release();
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        Of(() => Panel.Sections[11].State).ShouldBe(DiffFileState.NotRead);

        Do(() => Panel.Select(Panel.Files[11]));
        await ReadAsync();

        (await _shown.CopyAsync()).ShouldEndWith($"{Path(11)}\n{string.Join('\n', Enumerable.Range(1, LinesInAFile).Select(static number => Line(11, number)))}");
    }

    [Fact]
    public async Task All_of_it_has_every_file_and_says_which_were_not_read()
    {
        Lists(40, more: 3);
        await OpensAsync();
        _shown.Press(_shown.PointOf(Line(0, 1)));
        _shown.Release();
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();

        string copied = await _shown.CopyAsync();

        for (int ordinal = 0; ordinal < 40; ordinal++)
        {
            ("\n" + copied).ShouldContain("\n" + Path(ordinal) + "\n");
        }

        copied.ShouldContain($"{Path(39)}\n(Not read yet: its lines aren't copied.)");
        copied.ShouldEndWith(ChangesSentences.MoreFilesNotShown(3));
        Of(() => Panel.Selectable!.Selection.Notice).ShouldContain(ChangesSentences.CopyLeavesOut);
    }

    [Fact]
    public async Task A_copy_with_every_line_in_it_says_nothing_of_the_kind()
    {
        Lists(3);
        await OpensAsync();

        _shown.Drag(_shown.PointOf(Line(0, 3)), _shown.PointOf(Line(0, 5), 4));
        await _shown.CopyAsync();

        Of(() => Panel.Selectable!.Selection.Notice).ShouldNotContain(ChangesSentences.CopyLeavesOut);
    }

    [Fact]
    public async Task A_press_on_the_header_at_the_top_selects_nothing_of_the_line_under_it()
    {
        Lists(3);
        await OpensAsync();
        Scrolls(200);
        await ReadAsync();
        Point over = _shown.MiddleOf((VisualElement)_view.FindByName("TopHeader"));

        _shown.Press(over).ShouldBe(TextPress.Passed);
        _shown.Release();
        _shown.PressSecond(over).ShouldBeFalse();
        _shown.Press(over with { Y = over.Y + 60 }).ShouldNotBe(TextPress.Passed);
    }

    /// <summary>Infosec, 8: to go past a file is no review of it. What the engine makes of a file that was read is in <c>CommitTests</c>.</summary>
    [Fact]
    public async Task Going_past_every_file_leaves_commit_waiting_for_the_rule()
    {
        Lists(6);
        _harness.World.Commits.Set(new CommitState(
            Fixtures.MainThread, CommitUnavailable.None, new string('a', 40), [new ChangedFile("a:b:0", ChangeKind.Modified, Path(0))], MoreFiles: 0,
            new ReviewCheck(false, [new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)]), LastCommit: null));
        CommitViewModel commit = _thread.Commit;
        Do(() => commit.SetShown(true, open: true));
        await _harness.Ui.RunAsync(commit.RefreshAsync);
        await _harness.Ui.Until(() => commit.HasArrived && !commit.IsDrafting);
        Do(() => commit.Message = "Change them");
        (bool, bool, bool, string?) waits = (false, false, true, "Waiting for reviewer to pass these changes.");
        Of(() => (commit.RuleMet, commit.CanCommit, commit.CanCommitWithoutReview, commit.RuleLine)).ShouldBe(waits);
        await OpensAsync();
        int read = _harness.World.Commits.Reads;

        for (double at = 0; at < Of(() => _diff.Extent); at += 300)
        {
            Scrolls(at);
            await ReadAsync();
        }

        Press(KeyboardStop.End).ShouldBeTrue();
        await ReadAsync();
        Do(() => Panel.Sections[2].ToggleCommand.Execute(null));
        await ReadAsync();

        Changes.Opened.Distinct().Count().ShouldBe(6);
        Of(() => (commit.RuleMet, commit.CanCommit, commit.CanCommitWithoutReview, commit.RuleLine)).ShouldBe(waits);
        (_harness.World.Commits.Reads, _harness.World.Commits.Requests.Count).ShouldBe((read, 0));
    }
}
