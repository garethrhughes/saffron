using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Text of the Changes panel (feature 0048, part 3; AC-18, AC-19, AC-24): its status, its files, its notes and the open file's diff are one selection.</summary>
public sealed class ChangesSelectionTests : IDisposable
{
    private const string LongPath = "src/a-very-long-folder/with-another-one-in-it/and-one-more/that-does-not-fit/in-the-panel/session-store.ts";

    private readonly Harness _harness = new();
    private readonly PrimaryDouble _primary = new();
    private readonly ThreadViewModel _thread;
    private readonly ShownPlace _panel;

    static ChangesSelectionTests() => PopoverHeightTests.Prepare();

    public ChangesSelectionTests()
    {
        _thread = new ThreadViewModel(_harness.Services with { Changes = new Listed(), PrimarySelection = _primary }, new ThreadId("changes"));
        ChangesView view = null!;
        _harness.Ui.Run(() =>
        {
            view = new ChangesView { BindingContext = _thread.Changes };
            _thread.Changes.Open();
            return true;
        });
        _panel = new ShownPlace(_harness, view, () => view.TextSurface, 420, 700);
    }

    public void Dispose()
    {
        _harness.Ui.Run(() =>
        {
            _thread.Dispose();
            return true;
        });
        _harness.Dispose();
    }

    private ThreadSelection Selection => _thread.Changes.Selectable!.Selection;

    private async Task ReadAsync()
    {
        await _harness.Ui.Until(() => _thread.Changes is { IsLoaded: true, IsFileLoading: false });
        _panel.Settle();
    }

    /// <summary>Two files, one more that isn't listed, a note, and a diff with a hidden character and a later hunk.</summary>
    private sealed class Listed : IChangesService
    {
        private static readonly ChangedFile[] Files = [new("0", ChangeKind.Modified, "src/a.cs"), new("1", ChangeKind.Added, LongPath)];

        public async IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ChangesNotes notes = new(RecordedFrom: null, OutsideChanges: true, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);
            yield return new ChangesBatch([new ChangesReset(new ChangesSnapshot(scope, ChangesEmpty.None, Files, 312, notes, RecordingState.Idle, ThreadIsWorking: false, SharedFolder: false))]);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public async IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ChangedFile file = Files.Single(file => file.Id == fileId);
            yield return new FileDiffBatch(
            [
                new FileDiffOpened(new FileDiffHeader(file.Id, file.Path, file.Kind, FileDiffKind.Text, 10, 12, IsLink: false, "100644", "100644")),
                new DiffLinesAppended(
                [
                    // The first hunk of a file draws no divider (DQ-69).
                    new DiffLine(DiffLineKind.Hunk, "@@ -1,3 +1,3 @@", 1, 1),
                    new DiffLine(DiffLineKind.Context, "  keep", 1, 1),
                    new DiffLine(DiffLineKind.Removed, "gone", OldNumber: 2),
                    new DiffLine(DiffLineKind.Added, "came\uFFFDhere", NewNumber: 2, Hidden: [new HiddenCharacter(4, 0x200B)]),
                    new DiffLine(DiffLineKind.Context, string.Empty, 3, 3),
                    new DiffLine(DiffLineKind.Hunk, "@@ -210,4 +214,6 @@", 210, 214),
                    new DiffLine(DiffLineKind.Added, "\u4E2D later", NewNumber: 214),
                ]),
                new FileDiffCompleted(6, 40, OmittedAtLeast: false, LineEndingsOnly: false),
            ]);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    [Fact]
    public async Task A_drag_over_the_diff_copies_its_lines_without_their_markers_and_a_hidden_character_as_its_tag()
    {
        await ReadAsync();

        _panel.Drag(_panel.PointOf("keep") with { X = 0 }, _panel.PointOf("later", 5));

        (await _panel.CopyAsync()).ShouldBe("  keep\ngone\ncameU+200Bhere\n\n@@ line 214\n\u4E2D later");
        _harness.Ui.Run(() => Selection.Notice).ShouldContain(SelectionSentences.TextHoldsCodes);
    }

    [Fact]
    public async Task As_Markdown_the_lines_of_a_diff_are_one_block_of_code()
    {
        await ReadAsync();

        _panel.Drag(_panel.PointOf("keep") with { X = 0 }, _panel.PointOf("later", 5));

        (await _panel.MarkdownAsync(Selection)).ShouldBe("lines:  keep\ngone\ncameU+200Bhere\n\n@@ line 214\n\u4E2D later");
        _harness.Ui.Run(() => Selection.Notice).ShouldContain(SelectionSentences.TextHoldsCodes);
    }

    [Fact]
    public async Task A_copy_with_no_tag_in_it_says_nothing_of_codes()
    {
        await ReadAsync();

        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));

        (await _panel.CopyAsync()).ShouldBe("keep\ngone");
        _harness.Ui.Run(() => Selection.Notice).ShouldNotContain(SelectionSentences.TextHoldsCodes);
    }

    [Fact]
    public async Task What_is_copied_of_all_of_the_diff_is_what_it_draws()
    {
        await ReadAsync();
        _panel.Press(_panel.PointOf("gone"));
        _panel.Release();

        _panel.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        string copied = await _panel.CopyAsync();

        // Each file's name line and its lines, to the one that says what was left out; and neither the list of files nor the note (DQ-488).
        string[] drawn = _panel.Drawn;
        copied.ShouldStartWith("src/a.cs\n  keep\n");
        copied.ShouldContain("\n" + LongPath + "\n");
        copied.ShouldEndWith("\n" + _thread.Changes.Lines[_thread.Changes.Lines.Count - 1].Text);
        copied.ShouldNotContain("M  src/a.cs");
        copied.ShouldNotContain(_thread.Changes.Notes.Single());
        foreach (string text in drawn.SkipWhile(static text => text != "  keep").Where(static text => text.Length > 0))
        {
            copied.ShouldContain(text);
        }

        // The divider between two hunks is drawn, and is a line of its own in the copy: an empty one would look like code that is all there (DQ-491).
        _harness.Ui.Run(() => ((IVisualTreeElement)_panel.View).GetVisualTreeDescendants().OfType<Label>().Select(static label => label.Text).ToArray()).ShouldContain("Line 214");
        copied.ShouldContain("\n@@ line 214\n\u4E2D later");
        copied.ShouldNotContain("Line 214", Case.Sensitive);
        await _harness.Ui.Run(() => Selection.Taking);
        _primary.Taken.ShouldBeEmpty();
    }

    /// <summary>DQ-488: the status, the list and the notes aren't in Select all, and can still be dragged over.</summary>
    [Fact]
    public async Task The_notes_can_be_dragged_over_and_go_on_into_the_diff()
    {
        await ReadAsync();
        string note = _thread.Changes.Notes.Single();

        _panel.Drag(_panel.PointOf(note), _panel.PointOf("keep", 4));

        (await _panel.CopyAsync()).ShouldBe($"{note}\n\nsrc/a.cs\n  keep");
    }

    /// <summary>DQ-491: the line is there only where the copy goes over the gap.</summary>
    [Fact]
    public async Task A_copy_that_ends_or_begins_at_a_gap_has_no_line_for_it()
    {
        await ReadAsync();
        _panel.Drag(_panel.PointOf("later"), _panel.PointOf("later", 5));
        (await _panel.CopyAsync()).ShouldBe("later");

        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        (await _panel.CopyAsync()).ShouldBe("keep\ngone");
    }

    [Fact]
    public async Task A_press_or_a_drag_that_begins_on_a_files_row_selects_nothing()
    {
        await ReadAsync();

        _panel.Press(_panel.PointOf("src/a.cs", 2)).ShouldBe(TextPress.Passed);
        _panel.Move(_panel.PointOf("later", 2)).ShouldBeFalse();
        _panel.Release();

        _harness.Ui.Run(() => Selection.Exists).ShouldBeFalse();
    }

    [Fact]
    public async Task One_place_of_the_window_has_a_selection_at_a_time()
    {
        await ReadAsync();
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        _harness.Ui.Run(() => Selection.Exists).ShouldBeTrue();

        // The thread's own begins.
        _harness.Ui.Run(() =>
        {
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
                new ThreadHeader(_thread.Id, "Thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
                [new UserMessageItem(1, "hello")], 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, [])))]));
            _ = _thread.Selection.SelectAllAsync();
            return (Selection.Exists, _thread.Selection.Exists);
        }).ShouldBe((false, true));

        // And the panel's again.
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        _harness.Ui.Run(() => (Selection.Exists, _thread.Selection.Exists)).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_closed_panel_lets_go_of_it_and_another_file_or_the_same_list_read_again_does_not()
    {
        await ReadAsync();
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));

        // A file more in the list, as while an agent works: the diff is the same.
        _harness.Ui.Run(() =>
        {
            ChangedFileRow[] files = [.. _thread.Changes.Files.Rows, new ChangedFileRow(1)];
            _thread.Changes.Files.Reset(files);
            return Selection.Exists;
        }).ShouldBeTrue();

        _harness.Ui.Run(() =>
        {
            _thread.Changes.Select(_thread.Changes.Files[1]);
            return Selection.Exists;
        }).ShouldBeTrue();

        await ReadAsync();
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        _harness.Ui.Run(() =>
        {
            bool before = Selection.Exists;
            _thread.Changes.Close();
            return (before, Selection.Exists);
        }).ShouldBe((true, false));
    }

    /// <summary>AC-19: a copy that is still being put together goes with the place it is from.</summary>
    [Fact]
    public async Task A_copy_still_being_made_is_dropped_as_the_panel_is_hidden()
    {
        await ReadAsync();
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        TaskCompletionSource<ThreadCopy> made = new();
        _panel.Do(() => _ = Selection.CopyAsync(() => made.Task));

        _panel.Do(() => _panel.View.IsVisible = false);
        made.SetResult(new ThreadCopy("the diff"));

        _harness.Ui.Run(() => _harness.Copied.Count).ShouldBe(0);
    }

    /// <summary>AC-4e: what the user asked for last wins in the whole window, whichever place it is of.</summary>
    [Fact]
    public async Task An_older_copy_of_one_place_never_takes_the_place_of_a_newer_one_of_another()
    {
        await ReadAsync();
        TaskCompletionSource<ThreadCopy> made = new();
        _panel.Do(() => _ = Selection.CopyAsync(() => made.Task));
        _panel.Do(() => _thread.Selection.CopyInstead("the thread's"));

        made.SetResult(new ThreadCopy("the diff"));
        _harness.Ui.Run(() => _harness.Copied.ToArray()).ShouldBe(["the thread's"]);

        // And hiding one place drops no copy of another.
        TaskCompletionSource<ThreadCopy> threads = new();
        _panel.Do(() => _ = _thread.Selection.CopyAsync(() => threads.Task));
        _panel.Do(() => _panel.View.IsVisible = false);
        threads.SetResult(new ThreadCopy("more of it"));
        _harness.Ui.Run(() => _harness.Copied[^1]).ShouldBe("more of it");
    }

    [Fact]
    public async Task Its_menu_has_nothing_but_what_is_of_the_selection()
    {
        await ReadAsync();

        _panel.PressSecond(_panel.PointOf("gone")).ShouldBeFalse();
        _panel.Drag(_panel.PointOf("keep"), _panel.PointOf("gone", 4));
        _panel.PressSecond(_panel.PointOf("gone", 1)).ShouldBeTrue();

        _harness.Ui.Run(() => _thread.TextMenu.Items.Select(static item => item.Text).ToArray())
            .ShouldBe([SelectionSentences.Copy, SelectionSentences.CopyAsMarkdown, SelectionSentences.SelectAll]);
    }

    [Fact]
    public void No_name_of_a_row_holds_its_text()
    {
        const string canary = "canary-5e1f";
        DiffLineRow line = DiffLineRow.From(new DiffLine(DiffLineKind.Added, canary + "\uFFFD", NewNumber: 1, Hidden: [new HiddenCharacter(canary.Length, 0x200B)]));

        string[] names = [line.ToString(), line.Runs![0].ToString(), new ChangedFileRow(new ChangedFile("0", ChangeKind.Added, canary), static _ => { }).ToString(), .. line.TextAt(0)!.Parts.Select(static part => part.ToString())];

        names.ShouldAllBe(name => !name.Contains(canary, StringComparison.Ordinal));
    }
}
