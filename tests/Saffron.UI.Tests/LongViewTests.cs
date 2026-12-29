using System.Globalization;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// All the changed files under each other (feature 0050, AC-13; DQ-545), in the view model: what each file says of itself, which are read, what is folded, and what stays as
/// the list is read again. The view is in <c>LongViewDrawnTests</c>.
/// </summary>
public sealed class LongViewTests : IDisposable
{
    private static readonly ThreadId Thread = Fixtures.MainThread;

    private readonly Harness _harness = new();
    private readonly ChangesViewModel _panel;

    public LongViewTests() => _panel = new ChangesViewModel(Changes, _harness.Ui, _harness.Time, Thread);

    public void Dispose()
    {
        Do(_panel.Dispose);
        _harness.Dispose();
    }

    private FakeChangesService Changes => _harness.World.Changes;

    private static string Path(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"src/file-{ordinal:D2}.ts");

    private static ChangedFile File(int ordinal, string snapshot = "a:b", ChangeKind kind = ChangeKind.Modified) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{snapshot}:{ordinal}"), kind, Path(ordinal));

    private void Has(ChangedFile file, int lines, string says = "line", FileDiffKind kind = FileDiffKind.Text) => Changes.SetFile(
        new FileDiffHeader(file.Id, file.Path, file.Kind, kind, 10, 12, IsLink: false, "100644", "100644", Lines: kind == FileDiffKind.Text ? lines : 0),
        kind != FileDiffKind.Text ? [] :
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@", 1, 1),
            .. Enumerable.Range(1, lines).Select(number => new DiffLine(DiffLineKind.Added, string.Create(CultureInfo.InvariantCulture, $"{says} {number} of {file.Path}"), NewNumber: number)),
        ]);

    private ChangedFile[] Files(int count, int lines = 3, string snapshot = "a:b", string says = "line")
    {
        ChangedFile[] files = [.. Enumerable.Range(0, count).Select(ordinal => File(ordinal, snapshot))];
        foreach (ChangedFile file in files)
        {
            Has(file, lines, says);
        }

        return files;
    }

    private void Lists(params ChangedFile[] files) => Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, files));

    private void Do(Action act) => _harness.Ui.Run(() =>
    {
        act();
        return true;
    });

    private T Of<T>(Func<T> read) => _harness.Ui.Run(read);

    private async Task OpensAsync()
    {
        Do(_panel.Open);
        await ReadAsync();
    }

    private Task ReadAsync() => _harness.Ui.Until(() => _panel.IsLoaded && !_panel.IsFileLoading);

    /// <summary>The view shows from the first row of one file to the last of another.</summary>
    private void Shows(int first, int last, int? top = null, int row = 0, double over = 0) => Do(() =>
    {
        DiffFileRow from = _panel.Sections[first];
        DiffFileRow to = _panel.Sections[last];
        _panel.ShowsRows(from.First, to.First + to.Count - 1, _panel.Sections[top ?? first].First + row, over);
    });

    private string[] Texts() => Of(() => _panel.Lines.Rows.Where(static row => row.Kind != DiffRowKind.Space).Select(static row => row.Text).ToArray());

    private string[] TextsOf(int ordinal) => Of(() => _panel.Lines.Rows.Where(row => ReferenceEquals(row.File, _panel.Sections[ordinal]) && row.Kind != DiffRowKind.Space).Select(static row => row.Text).ToArray());

    private DiffFileRow Header(int ordinal) => Of(() => _panel.Sections[ordinal]);

    [Fact]
    public async Task Every_file_of_the_list_has_a_header_and_only_what_is_near_is_read()
    {
        Lists(Files(40));

        await OpensAsync();
        Shows(0, 2);
        await ReadAsync();

        Of(() => _panel.Lines.Rows.OfType<DiffFileRow>().Select(static file => file.Path).ToArray()).ShouldBe([.. Enumerable.Range(0, 40).Select(Path)]);
        Changes.Opened.Select(static call => call.FileId).ShouldBe(["a:b:0", "a:b:1", "a:b:2"]);
        TextsOf(1).ShouldBe([Path(1), "+ line 1 of " + Path(1), "+ line 2 of " + Path(1), "+ line 3 of " + Path(1)]);
        TextsOf(3).ShouldBe([Path(3), ChangesSentences.NotReadYet]);
        Header(3).State.ShouldBe(DiffFileState.NotRead);
        Header(3).AccessibleName.ShouldBe($"Modified, {Path(3)}, not read yet");
        Header(1).AccessibleName.ShouldBe($"Modified, {Path(1)}, open");
    }

    [Fact]
    public async Task A_file_being_read_says_so_and_shows_none_of_its_lines()
    {
        Lists(Files(2));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;

        Do(_panel.Open);
        await _harness.Ui.Until(() => _panel.IsLoaded);

        TextsOf(0).ShouldBe([Path(0), ChangesSentences.ReadingFile]);
        (Header(0).State, Header(0).AccessibleName).ShouldBe((DiffFileState.Reading, $"Modified, {Path(0)}, being read"));
        hold.SetResult();
        await ReadAsync();
        TextsOf(0).Length.ShouldBe(4);
    }

    [Theory]
    [InlineData(ChangeKind.Modified, ChangesViewModel.MostOpenLines, false, "Modified, src/file-00.ts, open")]
    [InlineData(ChangeKind.Modified, ChangesViewModel.MostOpenLines + 204, true, "Modified, src/file-00.ts, folded, 1,204 lines")]
    [InlineData(ChangeKind.Deleted, 88, true, "Deleted, src/file-00.ts, folded, 88 lines")]
    [InlineData(ChangeKind.Deleted, 1, true, "Deleted, src/file-00.ts, folded, 1 line")]
    public async Task A_deleted_file_and_a_long_one_start_folded_with_how_much_that_hides(ChangeKind kind, int lines, bool folded, string name)
    {
        ChangedFile file = File(0, kind: kind);
        Has(file, lines);
        Lists(file, File(1));

        await OpensAsync();

        (Header(0).IsFolded, Header(0).AccessibleName).ShouldBe((folded, name));
        TextsOf(0).Length.ShouldBe(folded ? 1 : lines + 1);
        Header(0).Says.ShouldBe(!folded ? string.Empty : kind == ChangeKind.Deleted ? $"Deleted, folded, {(lines == 1 ? "1 line" : "88 lines")}" : "Folded, 1,204 lines");
    }

    [Fact]
    public async Task A_folded_file_opens_and_folds_again_and_the_header_always_says_which()
    {
        ChangedFile file = File(0, kind: ChangeKind.Deleted);
        Has(file, 5);
        Lists(file);
        await OpensAsync();
        List<string> announced = [];
        _panel.Announced += announced.Add;

        Do(() => Header(0).ToggleCommand.Execute(null));
        await ReadAsync();
        (Header(0).IsFolded, TextsOf(0).Length, Header(0).Says).ShouldBe((false, 6, "Deleted"));

        Do(() => Header(0).ToggleCommand.Execute(null));
        (Header(0).IsFolded, TextsOf(0).Length).ShouldBe((true, 1));

        // Read already: nothing is asked for again.
        int opened = Changes.Opened.Count;
        Do(() => Header(0).ToggleCommand.Execute(null));
        (Of(() => _panel.IsFileLoading), TextsOf(0).Length, Changes.Opened.Count).ShouldBe((false, 6, opened));
        announced.ShouldBe(["Deleted, src/file-00.ts, being read", "Deleted, src/file-00.ts, folded, 5 lines", "Deleted, src/file-00.ts, open"], ignoreOrder: false);
    }

    [Fact]
    public async Task A_file_that_failed_between_two_that_were_read_says_so_in_its_place_and_can_be_tried_again()
    {
        ChangedFile[] files = Files(3);
        ChangedFile gone = files[1] with { Id = "a:b:gone" };
        Lists(files[0], gone, files[2]);

        await OpensAsync();
        Shows(0, 2);
        await ReadAsync();

        TextsOf(0).Length.ShouldBe(4);
        TextsOf(1).ShouldBe([Path(1), ChangesSentences.Unreadable]);
        TextsOf(2).Length.ShouldBe(4);
        (Header(1).State, Header(1).Says, Header(1).AccessibleName).ShouldBe((DiffFileState.Failed, ChangesSentences.CouldNotBeRead, $"Modified, {Path(1)}, couldn't be read"));

        // It is asked for again only when the user asks.
        Shows(0, 2);
        Of(() => _panel.IsFileLoading).ShouldBeFalse();
        Changes.Opened.Count(call => call.FileId == gone.Id).ShouldBe(1);

        Has(gone, 2);
        Do(() => Header(1).RetryCommand.Execute(null));
        await ReadAsync();
        (Header(1).State, TextsOf(1).Length, Header(1).Says).ShouldBe((DiffFileState.Read, 3, string.Empty));
    }

    [Theory]
    [InlineData(FileDiffKind.Binary, "Binary file. 12 bytes, was 10 bytes.")]
    [InlineData(FileDiffKind.TooLarge, "Too large to show: 12 bytes.")]
    [InlineData(FileDiffKind.NestedRepository, "A nested repository. Saffron doesn't record inside it.")]
    [InlineData(FileDiffKind.Empty, "Empty file.")]
    public async Task A_file_with_no_lines_to_show_says_why_under_its_header(FileDiffKind kind, string says)
    {
        ChangedFile file = File(0);
        Has(file, 0, kind: kind);
        Lists(file);

        await OpensAsync();

        TextsOf(0).ShouldBe([Path(0), says]);
    }

    [Fact]
    public async Task A_list_that_was_cut_says_at_its_end_that_there_are_more()
    {
        Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, Files(2)) with { MoreFiles = 312 });

        await OpensAsync();

        Texts()[^1].ShouldBe("and 312 more files changed. They aren't listed or shown here.");
    }

    [Fact]
    public async Task A_press_on_a_file_that_is_not_read_goes_to_it_and_reads_it()
    {
        Lists(Files(40));
        await OpensAsync();
        int asked = 0;
        _panel.PlaceWanted += () => asked++;

        Do(() => _panel.Select(_panel.Files[30]));
        await ReadAsync();

        asked.ShouldBe(1);
        Of(() => (_panel.Place, _panel.HoldsPlace)).ShouldBe((new DiffPlace(Path(30), 0, 0), true));
        Header(30).State.ShouldBe(DiffFileState.Read);
        Changes.Opened.Select(static call => call.FileId).ShouldBe(["a:b:0", "a:b:30"]);
    }

    [Fact]
    public async Task The_list_marks_the_file_in_view_and_a_pressed_one_until_the_user_scrolls()
    {
        Lists(Files(10));
        await OpensAsync();
        Do(() => _panel.Select(_panel.Files[8]));

        // The last files can't come to the top: the pressed one stays the marked one.
        Shows(5, 9, top: 6);
        Of(() => _panel.Selected!.Path).ShouldBe(Path(8));
        await ReadAsync();

        Do(_panel.UserMoved);
        Shows(4, 8, top: 5, row: 2, over: 3);
        Of(() => (_panel.Selected!.Path, _panel.Place)).ShouldBe((Path(5), new DiffPlace(Path(5), 2, 3)));
        Of(() => _panel.Files.Rows.Count(static file => file.IsSelected)).ShouldBe(1);
    }

    [Fact]
    public async Task What_is_no_longer_near_is_not_read_to_its_end()
    {
        Lists(Files(40));
        await OpensAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;
        Do(_panel.UserMoved);
        Shows(10, 11);
        Header(10).State.ShouldBe(DiffFileState.Reading);

        Changes.OpenWaitsFor = null;
        Shows(20, 21);
        await ReadAsync();

        Header(10).State.ShouldBe(DiffFileState.NotRead);
        (Header(20).State, Header(21).State).ShouldBe((DiffFileState.Read, DiffFileState.Read));
        hold.SetResult();
    }

    /// <summary>All diffs are of the snapshots the list is of: a new list takes every line of the one before with it, and the reader stays where they were.</summary>
    [Fact]
    public async Task Changes_that_move_on_during_a_scroll_leave_nothing_of_the_old_ones_and_keep_the_file_in_view()
    {
        Lists(Files(12, lines: 6, says: "old"));
        await OpensAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(_panel.UserMoved);
        Shows(4, 5, top: 5, row: 3, over: 7);
        await ReadAsync();
        Changes.OpenWaitsFor = hold.Task;
        Shows(4, 7, top: 5, row: 3, over: 7);
        Header(6).State.ShouldBe(DiffFileState.Reading);

        // Another file came first, so each is at another place in the list.
        ChangedFile[] files = [new ChangedFile("b:c:new", ChangeKind.Added, "README.md"), .. Files(12, lines: 6, snapshot: "b:c", says: "new")];
        Has(files[0], 1);
        Lists(files);
        await _harness.Ui.Until(() => _panel.Files.Count == 13);
        hold.SetResult();
        await ReadAsync();

        Texts().ShouldNotContain(text => text.Contains("old", StringComparison.Ordinal));
        Of(() => (_panel.Selected!.Path, _panel.Place, _panel.HoldsPlace)).ShouldBe((Path(5), new DiffPlace(Path(5), 3, 7), true));
        TextsOf(6).Length.ShouldBe(7);
        TextsOf(6)[1].ShouldBe("+ new 1 of " + Path(5));
    }

    [Fact]
    public async Task The_same_list_told_again_reads_nothing_again()
    {
        ChangedFile[] files = Files(5);
        Lists(files);
        await OpensAsync();
        DiffFileRow header = Header(0);

        Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, files) with { ThreadIsWorking = true, Round = 1 });
        await _harness.Ui.Until(() => _panel.HasNotes);

        Header(0).ShouldBeSameAs(header);
        Changes.Opened.Count.ShouldBe(1);
    }

    [Fact]
    public async Task What_the_user_folded_or_opened_stays_so_in_the_next_round_the_other_scope_and_when_the_panel_comes_back()
    {
        ChangedFile deleted = File(1, kind: ChangeKind.Deleted);
        Has(File(0), 3);
        Has(deleted, 3);
        Lists(File(0), deleted);
        Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.WholeThread, File(0), deleted));
        await OpensAsync();
        Do(() => _panel.Sections[0].ToggleCommand.Execute(null));
        Do(() => _panel.Sections[1].ToggleCommand.Execute(null));

        ChangedFile again = File(1, "b:c", ChangeKind.Deleted);
        Has(File(0, "b:c"), 3);
        Has(again, 3);
        Lists(File(0, "b:c"), again);
        await _harness.Ui.Until(() => _panel.Sections[0].Id == "b:c:0");
        Folds().ShouldBe([true, false]);

        Do(() => _panel.SelectScope(ChangesScope.WholeThread));
        await ReadAsync();
        Folds().ShouldBe([true, false]);

        Do(_panel.Close);
        await OpensAsync();
        Folds().ShouldBe([true, false]);

        bool[] Folds() => Of(() => _panel.Sections.Select(static file => file.IsFolded).ToArray());
    }

    [Fact]
    public async Task Space_and_enter_fold_the_marked_file_in_both_lists_and_try_a_failed_one_again()
    {
        ChangedFile[] files = Files(2);
        Lists(files[0], files[1] with { Id = "a:b:gone" });
        await OpensAsync();
        KeyChord space = new(KeyModifiers.None, KeyboardStop.Space);
        KeyChord enter = new(KeyModifiers.None, KeyNames.Enter);

        Of(() => ChangesKeys.ForFiles(_panel, space)).ShouldBeTrue();
        Header(0).IsFolded.ShouldBeTrue();
        Of(() => ChangesKeys.IsFold(enter) && _panel.ActOnMarked()).ShouldBeTrue();
        Header(0).IsFolded.ShouldBeFalse();

        Do(() => _panel.Select(_panel.Files[1]));
        await ReadAsync();
        Header(1).State.ShouldBe(DiffFileState.Failed);
        Has(files[1] with { Id = "a:b:gone" }, 1);
        Of(() => ChangesKeys.ForFiles(_panel, enter)).ShouldBeTrue();
        await ReadAsync();
        (Header(1).State, Header(1).IsFolded).ShouldBe((DiffFileState.Read, false));
    }

    [Fact]
    public async Task Files_far_away_are_let_go_when_a_great_many_lines_are_kept_and_say_that_they_are_not_read()
    {
        const int lines = ChangesViewModel.MostOpenLines;
        int files = (ChangesViewModel.MostKeptLines / lines) + 3;
        Lists(Files(files, lines));
        await OpensAsync();
        Do(_panel.UserMoved);

        for (int first = 0; first + 1 < files; first += 2)
        {
            Shows(first, first + 1);
            await ReadAsync();
        }

        Of(() => _panel.Sections.Sum(static file => file.Body.Count)).ShouldBeLessThanOrEqualTo(ChangesViewModel.MostKeptLines + (3 * lines));
        TextsOf(0).ShouldBe([Path(0), ChangesSentences.NotReadYet]);
        Header(files - 2).State.ShouldBe(DiffFileState.Read);

        Shows(0, 1);
        await ReadAsync();
        TextsOf(0).Length.ShouldBe(lines + 1);
    }

    /// <summary>What is selected isn't taken from under the user, however much is kept.</summary>
    [Fact]
    public async Task Files_under_a_selection_are_not_let_go()
    {
        const int lines = ChangesViewModel.MostOpenLines;
        const int files = (ChangesViewModel.MostKeptLines / lines) + 3;
        Lists(Files(files, lines));
        using ThreadViewModel thread = new(_harness.Services, Thread);
        ChangesViewModel panel = thread.Changes;
        ThreadSelection selection = panel.Selectable!.Selection;
        Do(panel.Open);
        await Read();
        Do(panel.UserMoved);
        await _harness.Ui.RunAsync(selection.SelectAllAsync);

        for (int ordinal = 0; ordinal < files; ordinal++)
        {
            await Goes(ordinal);
        }

        Of(() => selection.Exists).ShouldBeTrue();
        Of(() => panel.Sections.Count(static file => file.State == DiffFileState.Read)).ShouldBe(files);

        async Task Goes(int ordinal)
        {
            Do(() => panel.ShowsRows(panel.Sections[ordinal].First, panel.Sections[ordinal].First, panel.Sections[ordinal].First, 0));
            await Read();
        }

        Task Read() => _harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
    }

    /// <summary>A deleted file is folded and being counted; opened meanwhile, its lines are wanted, and the count that was on its way doesn't fold it again.</summary>
    [Fact]
    public async Task A_deleted_file_opened_while_it_is_counted_shows_its_lines()
    {
        ChangedFile gone = File(0, kind: ChangeKind.Deleted);
        Has(gone, 3);
        Lists(gone);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changes.OpenWaitsFor = hold.Task;
        Do(_panel.Open);
        await _harness.Ui.Until(() => _panel.IsLoaded && _panel.Sections[0].State == DiffFileState.Reading);

        Do(() => Header(0).ToggleCommand.Execute(null));
        hold.SetResult();
        await ReadAsync();

        (Header(0).State, Header(0).IsFolded).ShouldBe((DiffFileState.Read, false));
        TextsOf(0).ShouldBe([Path(0), "+ line 1 of " + Path(0), "+ line 2 of " + Path(0), "+ line 3 of " + Path(0)]);
    }

    /// <summary>A line of a file can't pass for a header: a header is a row of its own kind, whatever the text says.</summary>
    [Fact]
    public async Task Text_in_a_file_that_looks_like_a_header_is_a_line()
    {
        ChangedFile file = File(0);
        Changes.SetFile(new FileDiffHeader(file.Id, file.Path, file.Kind, FileDiffKind.Text, 1, 1, false, "100644", "100644", Lines: 1),
            [new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@"), new DiffLine(DiffLineKind.Context, "M  src/other.ts", 1, 1)]);
        Lists(file);
        await OpensAsync();

        Of(() => _panel.Lines.Rows.Where(static row => row.Text.Contains("other", StringComparison.Ordinal)).Select(static row => (row.Kind, row.Text)).ToArray())
            .ShouldBe([(DiffRowKind.Context, "  M  src/other.ts")]);
    }
}
