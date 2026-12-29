using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The Changes panel's view model (feature 0005, sections 8.4 and 10) against the fake service and the fixtures:
/// the list with its marks, the open file's lines, the scope switch, every state no frame draws, and the keys.
/// </summary>
public sealed class ChangesPanelTests : IDisposable
{
    private static readonly ThreadId Thread = Fixtures.MainThread;

    private readonly List<Harness> _harnesses = [];

    public void Dispose()
    {
        foreach (Harness harness in _harnesses)
        {
            harness.Dispose();
        }
    }

    private (Harness Harness, ChangesViewModel Panel) Create(string fixture, ThreadId? thread = null)
    {
        Harness harness = new(Fixtures.Create(fixture)!);
        _harnesses.Add(harness);
        return (harness, new ChangesViewModel(harness.World.Changes, harness.Ui, harness.Time, thread ?? Thread));
    }

    private (Harness Harness, ChangesViewModel Panel) CreateEmpty()
    {
        Harness harness = new();
        _harnesses.Add(harness);
        return (harness, new ChangesViewModel(harness.World.Changes, harness.Ui, harness.Time, Thread));
    }

    private async Task<(Harness Harness, ChangesViewModel Panel)> OpenedAsync(string fixture, ThreadId? thread = null)
    {
        (Harness harness, ChangesViewModel panel) = Create(fixture, thread);
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
        return (harness, panel);
    }

    /// <summary>The marked file's rows in the diff, its header first; the space around its lines says nothing.</summary>
    private static string[] Texts(ChangesViewModel panel) => [.. Shown(panel).Select(line => line.Text)];

    private static IEnumerable<DiffLineRow> Shown(ChangesViewModel panel) =>
        panel.Lines.Rows.Where(line => line.Kind != DiffRowKind.Space && line.File?.Path == panel.Selected?.Path);

    private static ChangedFile File(int ordinal, ChangeKind kind, string path) => new($"a:b:{ordinal}", kind, path);

    private static FileDiffHeader Header(ChangedFile file, FileDiffKind kind = FileDiffKind.Text) =>
        new(file.Id, file.Path, file.Kind, kind, 10, 12, IsLink: false, "100644", "100644");

    /// <summary>A service a test scripts stream by stream: one that never answers, one that ends with an exception.</summary>
    private sealed class ScriptedChanges(
        Func<CancellationToken, IAsyncEnumerable<ChangesBatch>> list, Func<CancellationToken, IAsyncEnumerable<FileDiffBatch>>? file = null) : IChangesService
    {
        public IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, CancellationToken cancellationToken) => list(cancellationToken);

        public IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, CancellationToken cancellationToken) =>
            (file ?? throw new InvalidOperationException("No file was scripted."))(cancellationToken);
    }

    private static async IAsyncEnumerable<T> NeverAsync<T>([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Waits for its cancellation only: a stream that never answers, no time waited out (feature 0014).
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        yield break;
    }

    private static async IAsyncEnumerable<T> FaultedAsync<T>(params T[] first)
    {
        foreach (T batch in first)
        {
            yield return batch;
        }

        await Task.Yield();
        throw new InvalidOperationException("canary-stream-failure");
    }

    private (Harness Harness, ChangesViewModel Panel) CreateWith(IChangesService service)
    {
        Harness harness = new();
        _harnesses.Add(harness);
        return (harness, new ChangesViewModel(service, harness.Ui, harness.Time, Thread));
    }

    [Fact]
    public async Task A_list_that_is_slow_to_arrive_says_it_is_being_read_and_a_quick_one_never_does()
    {
        // Review R9: the panel was blank while the list waited. PLACEHOLDER copy (DQ-85).
        (Harness harness, ChangesViewModel panel) = CreateWith(new ScriptedChanges(NeverAsync<ChangesBatch>));

        harness.Ui.Post(() => panel.Open());
        harness.Time.Advance(TimeSpan.FromMilliseconds(ChangesViewModel.ReadingDelayMilliseconds - 1));
        string before = harness.Ui.Run(() => panel.EmptyText);
        harness.Time.Advance(TimeSpan.FromMilliseconds(1));

        before.ShouldBeEmpty();
        harness.Ui.Run(() => (panel.EmptyText, panel.IsLoaded)).ShouldBe(("Reading changes\u2026", false));

        // Closing takes the sentence away, and a list that arrives in time never shows it.
        harness.Ui.Post(() => panel.Close());
        harness.Ui.Run(() => panel.EmptyText).ShouldBeEmpty();
        (Harness quick, ChangesViewModel listed) = await OpenedAsync(Fixtures.ThreadWithChanges);
        quick.Time.Advance(TimeSpan.FromSeconds(5));
        quick.Ui.Run(() => listed.EmptyText).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_list_whose_stream_fails_says_the_changes_cannot_be_read_and_the_window_goes_on()
    {
        // Review R9: an exception from the service is not a crash, and the panel does not stay blank.
        (Harness harness, ChangesViewModel panel) = CreateWith(new ScriptedChanges(_ => FaultedAsync<ChangesBatch>()));
        List<string> announced = [];
        harness.Ui.Post(() => panel.Announced += announced.Add);

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        harness.Ui.Run(() => (panel.EmptyText, panel.HasFiles, panel.StatusText)).ShouldBe((ChangesSentences.Unreadable, false, string.Empty));
        announced.ShouldBe([ChangesSentences.Unreadable]);
    }

    [Fact]
    public async Task A_file_whose_stream_fails_says_so_under_its_name_and_is_no_longer_loading()
    {
        // Review R9: the panel stayed on the file's first line for ever.
        ChangedFile file = File(0, ChangeKind.Modified, "src/a.cs");
        ChangesBatch list = new([new ChangesReset(FakeChangesService.Listing(ChangesScope.ThisRound, file))]);
        (Harness harness, ChangesViewModel panel) = CreateWith(new ScriptedChanges(
            token => ListThenWaitAsync(list, token),
            _ => FaultedAsync(new FileDiffBatch([new FileDiffOpened(Header(file))]))));

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);

        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["src/a.cs", ChangesSentences.Unreadable]);

        static async IAsyncEnumerable<ChangesBatch> ListThenWaitAsync(ChangesBatch first, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return first;

            // Waits for its cancellation only: no time is waited out (feature 0014).
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    [Fact]
    public async Task The_panel_lists_files_with_their_marks_and_shows_the_selected_files_lines()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Run(() => panel.Files.Rows.Select(file => (file.Mark, file.Path, file.IsSelected)).ToList()).ShouldBe(
        [
            ("M", "src/core/session.ts", true), ("M", "src/providers/provider.ts", false), ("A", "test/providers/contract.cancel.test.ts", false),
        ]);
        harness.Ui.Run(() => panel.Files.Rows.Select(file => file.Kind).ToList()).ShouldBe([ChangeKind.Modified, ChangeKind.Modified, ChangeKind.Added]);

        // Main.dc.html lines 203 to 217, character for character.
        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(
        [
            "src/core/session.ts",
            "  import { Session } from './types'",
            "- import { MODELS } from './anthropic-models'",
            "+ import type { Provider } from '../providers/provider'",
            "  ",
            "  export async function start(",
            "    session: Session,",
            "+   provider: Provider,",
            "  ) {",
            "-   const model = MODELS[session.model]",
            "+   const models = await provider.models()",
            "+   const model = models.find(",
            "+     (m) => m.id === session.model,",
            "+   )",
            "    if (!model) throw new UnknownModel()",
        ]);
        harness.Ui.Run(() => Shown(panel).Select(line => line.Kind).Take(4).ToList()).ShouldBe([DiffRowKind.FileHeader, DiffRowKind.Context, DiffRowKind.Removed, DiffRowKind.Added]);
    }

    [Fact]
    public async Task A_deleted_file_is_marked_d_and_its_lines_are_removed_lines()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Post(() => panel.SelectScope(ChangesScope.WholeThread));
        await harness.Ui.Until(() => panel.Files.Count == 4 && !panel.IsFileLoading);
        ChangedFileRow deleted = harness.Ui.Run(() => panel.Files[3]);
        harness.Ui.Post(() => panel.Select(deleted));
        await harness.Ui.Until(() => !panel.IsFileLoading);

        // It starts folded (feature 0050, AC-13).
        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["src/core/anthropic-models.ts"]);
        harness.Ui.Run(() => panel.ActOnMarked()).ShouldBeTrue();
        await harness.Ui.Until(() => !panel.IsFileLoading);

        harness.Ui.Run(() => (deleted.Mark, deleted.Kind, deleted.AccessibleName)).ShouldBe(("D", ChangeKind.Deleted, "Deleted, src/core/anthropic-models.ts"));
        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["src/core/anthropic-models.ts", "- export const MODELS = {", "- }"]);
    }

    [Fact]
    public async Task Switching_scope_asks_for_the_other_comparison()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);
        harness.Ui.Run(() => (panel.IsThisRound, panel.IsWholeThread)).ShouldBe((true, false));

        harness.Ui.Post(() => panel.SelectScope(ChangesScope.WholeThread));
        await harness.Ui.Until(() => panel.Files.Count == 4 && !panel.IsFileLoading);

        harness.World.Changes.Observed.ShouldBe([new ObserveChangesCall(Thread, ChangesScope.ThisRound), new ObserveChangesCall(Thread, ChangesScope.WholeThread)]);
        harness.Ui.Run(() => (panel.IsThisRound, panel.IsWholeThread)).ShouldBe((false, true));
        harness.Ui.Run(() => (panel.ThisRoundName, panel.WholeThreadName)).ShouldBe(("This round", "Whole thread, selected"));

        // The open file is asked for again in the new comparison, and stays selected by its path.
        harness.World.Changes.Opened[^1].ShouldBe(new OpenFileCall(Thread, ChangesScope.WholeThread, Fixtures.SessionFileId));
        harness.Ui.Run(() => panel.Selected!.Path).ShouldBe("src/core/session.ts");
    }

    [Fact]
    public async Task Choosing_the_scope_already_shown_asks_for_nothing()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Post(() => panel.SelectScope(ChangesScope.ThisRound));

        harness.World.Changes.Observed.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_is_asked_for_until_the_panel_is_opened_and_closing_lets_go()
    {
        (Harness harness, ChangesViewModel panel) = Create(Fixtures.ThreadWithChanges);
        harness.World.Changes.Observed.ShouldBeEmpty();

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
        harness.Ui.Post(() => panel.Close());

        harness.Ui.Run(() => (panel.Files.Count, panel.Lines.Count, panel.IsLoaded)).ShouldBe((0, 0, false));
        harness.World.Changes.Set(Thread, FakeChangesService.Empty(ChangesScope.ThisRound, ChangesEmpty.NoChanges));
        harness.Ui.Run(() => panel.HasEmptyText).ShouldBeFalse();

        // Opening again asks again, and the file that was open is selected again.
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, File(0, ChangeKind.Modified, "a.txt"), File(1, ChangeKind.Modified, "src/core/session.ts")));
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);
        harness.World.Changes.Observed.Count.ShouldBe(2);
        harness.Ui.Run(() => panel.Selected!.Path).ShouldBe("src/core/session.ts");
    }

    [Fact]
    public async Task A_file_row_selects_its_file_at_once_and_only_that_file_is_selected()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Post(() => panel.Files[2].SelectCommand.Execute(null));
        await harness.Ui.Until(() => !panel.IsFileLoading && Texts(panel).Length == 4);

        harness.Ui.Run(() => panel.Files.Rows.Select(file => file.IsSelected).ToList()).ShouldBe([false, false, true]);
        harness.Ui.Run(() => Texts(panel)[0]).ShouldBe("test/providers/contract.cancel.test.ts");
        harness.Ui.Run(() => Texts(panel)[1]).ShouldBe("+ test('a cancelled stream stops part-way', async () => {");
        harness.World.Changes.Opened.Select(call => call.FileId).ShouldBe(["fixture-from:fixture-to:0", "fixture-from:fixture-to:2"]);
    }

    [Fact]
    public async Task While_a_files_lines_are_on_their_way_the_panel_says_so_under_its_header()
    {
        (Harness harness, ChangesViewModel panel) = Create(Fixtures.ThreadWithChanges);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Changes.OpenWaitsFor = hold.Task;

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["src/core/session.ts", ChangesSentences.ReadingFile]);
        harness.Ui.Run(() => panel.IsFileLoading).ShouldBeTrue();

        hold.SetResult();
        await harness.Ui.Until(() => !panel.IsFileLoading);
        harness.Ui.Run(() => Texts(panel).Length).ShouldBe(15);
    }

    [Fact]
    public async Task Selecting_another_file_reads_that_one_and_no_more_of_the_one_before()
    {
        (Harness harness, ChangesViewModel panel) = Create(Fixtures.ThreadWithChanges);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource firstOpened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Changes.OpenWaitsFor = hold.Task;
        harness.World.Changes.OnOpen = _ => firstOpened.TrySetResult();
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        // The first file must have been asked for, and so be the one that is held, before the second is chosen. The
        // fake records it off the dispatcher, where no post can be waited on: it says so itself.
        await firstOpened.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        harness.World.Changes.Opened.Count.ShouldBe(1);
        harness.World.Changes.OpenWaitsFor = null;
        harness.Ui.Post(() => panel.Select(panel.Files[1]));
        await harness.Ui.Until(() => !panel.IsFileLoading);
        hold.SetResult();

        harness.Ui.Run(() => Texts(panel)[0]).ShouldBe("src/providers/provider.ts");
        harness.Ui.Run(() => Texts(panel).Length).ShouldBe(5);
        harness.Ui.Run(() => panel.Lines.Rows.Select(line => line.Text).ToList()).ShouldNotContain("- import { MODELS } from './anthropic-models'");
    }

    [Fact]
    public async Task A_later_hunk_is_a_divider_and_only_the_first_gives_way_to_the_header()
    {
        (Harness harness, ChangesViewModel panel) = CreateEmpty();
        ChangedFile file = File(0, ChangeKind.Modified, "notes.txt");
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, file));
        harness.World.Changes.SetFile(Header(file),
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,2 +1,2 @@"), new DiffLine(DiffLineKind.Removed, "one", OldNumber: 1), new DiffLine(DiffLineKind.Added, "uno", NewNumber: 1),
            new DiffLine(DiffLineKind.Note, "No newline at end of file"),
            new DiffLine(DiffLineKind.Hunk, "@@ -40,3 +41,3 @@ section", 40, 41), new DiffLine(DiffLineKind.Context, "forty", 40, 41),
        ]);

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);

        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["notes.txt", "- one", "+ uno", "No newline at end of file", "Line 41", "  forty"]);
        harness.Ui.Run(() => Shown(panel).Select(line => line.Kind).ToList()).ShouldBe([DiffRowKind.FileHeader, DiffRowKind.Removed, DiffRowKind.Added, DiffRowKind.Note, DiffRowKind.Hunk, DiffRowKind.Context]);
    }

    [Theory]
    [InlineData(ChangesEmpty.Scratchpad, ChangesScope.ThisRound, RecordingState.Idle, "The Scratchpad has no repository, so changes aren't recorded here.")]
    [InlineData(ChangesEmpty.NotARepository, ChangesScope.ThisRound, RecordingState.Idle, "This folder isn't a git repository, so changes aren't recorded.")]
    [InlineData(ChangesEmpty.GitUnavailable, ChangesScope.ThisRound, RecordingState.Idle, "Saffron can't run git, so changes aren't recorded.")]
    [InlineData(ChangesEmpty.NothingRecorded, ChangesScope.ThisRound, RecordingState.Recording, "Recording the starting point…")]
    [InlineData(ChangesEmpty.NothingRecorded, ChangesScope.ThisRound, RecordingState.Idle, "Nothing recorded yet. Changes are recorded at the end of each turn.")]
    [InlineData(ChangesEmpty.NoRoundYet, ChangesScope.ThisRound, RecordingState.Idle, "Changes show when this turn ends.")]
    [InlineData(ChangesEmpty.NoChanges, ChangesScope.ThisRound, RecordingState.Idle, "No changes in this round.")]
    [InlineData(ChangesEmpty.NoChanges, ChangesScope.WholeThread, RecordingState.Idle, "No changes yet.")]
    [InlineData(ChangesEmpty.Unreadable, ChangesScope.ThisRound, RecordingState.Idle, "These changes can no longer be read.")]
    [InlineData(ChangesEmpty.TooLargeToList, ChangesScope.ThisRound, RecordingState.Idle, "Too many files changed to list.")]
    public async Task Each_reason_for_an_empty_panel_has_its_sentence(ChangesEmpty why, ChangesScope scope, RecordingState recording, string sentence)
    {
        (Harness harness, ChangesViewModel panel) = CreateEmpty();
        harness.World.Changes.Set(Thread, FakeChangesService.Empty(scope, why, recording));
        List<string> announced = [];
        harness.Ui.Post(() => panel.Announced += announced.Add);

        // The scope is chosen first, so the other scope's answer is never asked for and cannot be announced.
        harness.Ui.Post(() => panel.SelectScope(scope));
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        harness.Ui.Run(() => (panel.HasEmptyText, panel.EmptyText)).ShouldBe((true, sentence));
        harness.Ui.Run(() => (panel.HasFiles, panel.Files.Count, panel.Lines.Count)).ShouldBe((false, 0, 0));
        announced.ShouldBe([sentence]);
    }

    [Fact]
    public async Task Too_many_files_to_list_names_the_bound_the_engine_sent()
    {
        (Harness harness, ChangesViewModel panel) = CreateEmpty();
        harness.World.Changes.Set(Thread, FakeChangesService.Empty(ChangesScope.ThisRound, ChangesEmpty.TooLargeToList, RecordingState.Idle) with { MostListed = 20_000 });

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded);

        harness.Ui.Run(() => panel.EmptyText).ShouldBe("More than 20,000 files changed, too many to list.");
    }

    [Fact]
    public async Task The_scratchpad_fixture_says_why_it_is_empty()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesScratchpad, Fixtures.OutlineThread);

        harness.Ui.Run(() => panel.EmptyText).ShouldBe("The Scratchpad has no repository, so changes aren't recorded here.");
    }

    [Fact]
    public async Task A_list_that_replaces_a_sentence_takes_the_sentence_away_and_is_not_announced()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesNothingYet);
        List<string> announced = [];
        harness.Ui.Post(() => panel.Announced += announced.Add);
        harness.Ui.Run(() => panel.EmptyText).ShouldBe("Recording the starting point…");

        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, File(0, ChangeKind.Added, "a.txt")));
        await harness.Ui.Until(() => panel.Files.Count == 1);

        harness.Ui.Run(() => (panel.HasEmptyText, panel.HasFiles)).ShouldBe((false, true));
        announced.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_working_thread_says_which_round_it_shows_under_the_list()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Run(() => panel.HasStatus).ShouldBeFalse();
        harness.Ui.Run(() => panel.Notes.ToList()).ShouldBe(["Working. Showing round 1; round 2 shows when it ends."]);
    }

    [Fact]
    public async Task A_snapshot_being_taken_and_one_that_failed_each_change_the_line_above_the_list()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.World.Changes.SetRecording(Thread, RecordingState.Recording, threadIsWorking: true);
        await harness.Ui.Until(() => panel.StatusText == "Recording changes…");
        harness.Ui.Run(() => panel.StatusIsDanger).ShouldBeFalse();

        harness.World.Changes.SetRecording(Thread, RecordingState.Failed, threadIsWorking: false);
        await harness.Ui.Until(() => panel.StatusIsDanger);
        harness.Ui.Run(() => panel.StatusText).ShouldBe("Changes from the last turn couldn't be recorded.");

        harness.World.Changes.SetRecording(Thread, RecordingState.Idle, threadIsWorking: false);
        await harness.Ui.Until(() => !panel.HasStatus);
        harness.Ui.Run(() => panel.StatusText).ShouldBeEmpty();

        // The list and the open file were never asked for again.
        harness.World.Changes.Opened.Count.ShouldBe(1);
        harness.Ui.Run(() => panel.Files.Count).ShouldBe(3);
    }

    [Fact]
    public async Task A_failed_recording_is_said_in_the_panel_with_the_last_round_still_listed()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesNotRecorded);

        harness.Ui.Run(() => (panel.StatusText, panel.StatusIsDanger)).ShouldBe(("Changes from the last turn couldn't be recorded.", true));
        harness.Ui.Run(() => panel.Files.Count).ShouldBe(3);
        harness.Ui.Run(() => Texts(panel).Length).ShouldBe(15);
    }

    [Fact]
    public async Task Every_note_has_its_line_under_the_list_and_my_checkouts_comes_last()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesNotes);

        // The fixture's clock is UTC, as the harness's time zone is; the thread is working on round 1 (DQ-82).
        harness.Ui.Run(() => panel.Notes.ToList()).ShouldBe(
        [
            "Working. Showing round 1; round 2 shows when it ends.",
            "Includes changes made outside this thread.",
            "Includes earlier turns whose changes couldn't be recorded on their own.",
            "2 files too large to record. 1 nested repository isn't recorded. 1 other file couldn't be recorded.",
            "Changes before 14:02 weren't recorded.",
            "Everything that changed in this folder since the thread began.",
        ]);
        harness.Ui.Run(() => panel.HasNotes).ShouldBeTrue();
        harness.Ui.Run(() => panel.StatusText).ShouldBe("Recording changes…");
    }

    [Fact]
    public async Task A_list_with_no_note_has_no_line_under_it()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesBinary);

        harness.Ui.Run(() => (panel.HasNotes, panel.Notes.Count)).ShouldBe((false, 0));
    }

    [Fact]
    public async Task A_binary_a_large_and_a_cut_file_each_say_so()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesBinary);
        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["assets/logo.png", "Binary file. 48 KB, was 44 KB."]);
        harness.Ui.Run(() => Shown(panel).Last().Kind).ShouldBe(DiffRowKind.Note);

        harness.Ui.Post(() => panel.Select(panel.Files[1]));
        await harness.Ui.Until(() => !panel.IsFileLoading);
        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["data/embeddings.json", "Too large to show: 3.2 MB."]);

        (Harness cutHarness, ChangesViewModel cut) = await OpenedAsync(Fixtures.ChangesCut);

        // So long a file starts folded, with all of its lines counted, those that aren't shown too.
        cutHarness.Ui.Run(() => cut.Sections[0].Says).ShouldBe("Folded, 24,511 lines");
        cutHarness.Ui.Run(() => cut.ActOnMarked()).ShouldBeTrue();
        await cutHarness.Ui.Until(() => !cut.IsFileLoading);
        cutHarness.Ui.Run(() => Texts(cut).Length).ShouldBe(Fixtures.MostDiffLines + 1);
        cutHarness.Ui.Run(() => Shown(cut).Last().Text).ShouldBe("4,512 more lines not shown.");
        cutHarness.Ui.Run(() => Shown(cut).Last().Kind).ShouldBe(DiffRowKind.Note);
        cutHarness.Ui.Run(() => cut.Lines[^1].Text).ShouldBe("and 312 more files changed. They aren't listed or shown here.");
        cutHarness.Ui.Run(() => cut.Files.Rows.Select(file => (file.IsMore, file.Text)).ToList()).ShouldBe([(false, "data/fixtures.generated.ts"), (true, "and 312 more files")]);
    }

    [Fact]
    public async Task Every_other_file_that_is_not_rendered_has_its_note_line()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesBinary);

        async Task<string[]> ShownAsync(int index)
        {
            harness.Ui.Post(() => panel.Select(panel.Files[index]));
            await harness.Ui.Until(() => !panel.IsFileLoading && panel.Selected == panel.Files[index]);
            return Texts(panel);
        }

        (await ShownAsync(2)).ShouldBe(["scripts/build.sh", "Only its mode changed: 644 \u2192 755."]);
        (await ShownAsync(3)).ShouldBe(["config/current", "A link, now to ../shared/config.json."]);
        (await ShownAsync(4)).ShouldBe(["vendor/parser", "A nested repository. Saffron doesn't record inside it."]);
        (await ShownAsync(5)).ShouldBe(["src/empty.ts", "Empty file."]);
        (await ShownAsync(6)).ShouldBe(["src/core/anthropic-models.ts"]);
        harness.Ui.Run(() => panel.Sections[6].Says).ShouldBe("Deleted, folded, 2 lines");
    }

    [Fact]
    public async Task A_file_that_can_no_longer_be_read_says_so()
    {
        (Harness harness, ChangesViewModel panel) = CreateEmpty();
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, File(0, ChangeKind.Modified, "gone.txt")));

        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);

        harness.Ui.Run(() => Texts(panel).ToList()).ShouldBe(["gone.txt", "These changes can no longer be read."]);
    }

    [Theory]
    [InlineData(ChangeKind.Added, null, 48L * 1024, "Binary file. 48 KB.")]
    [InlineData(ChangeKind.Deleted, 300L, null, "Binary file. Was 300 bytes.")]
    [InlineData(ChangeKind.Modified, 1L, 1536L * 1024, "Binary file. 1.5 MB, was 1 byte.")]
    public void A_binary_files_sentence_gives_the_sizes_it_has(ChangeKind change, long? oldBytes, long? newBytes, string sentence)
    {
        FileDiffHeader header = new("id", "a.bin", change, FileDiffKind.Binary, oldBytes, newBytes, IsLink: false, null, null);

        ChangesSentences.ForFile(header).Select(row => row.Text).ShouldBe([sentence]);
    }

    [Theory]
    [InlineData(12, false, false, "12 more lines not shown.")]
    [InlineData(1, false, false, "1 more line not shown.")]
    [InlineData(4512, true, false, "More than 4,512 more lines not shown.")]
    public void A_cut_diff_ends_with_its_count(int omitted, bool atLeast, bool lineEndingsOnly, string sentence)
    {
        ChangesSentences.ForCompleted(new FileDiffCompleted(20000, omitted, atLeast, lineEndingsOnly)).ShouldBe([sentence]);
    }

    [Fact]
    public void A_file_whose_line_endings_alone_changed_says_so_and_a_whole_file_adds_nothing()
    {
        ChangesSentences.ForCompleted(new FileDiffCompleted(0, 0, OmittedAtLeast: false, LineEndingsOnly: true)).ShouldBe(["Only line endings changed."]);
        ChangesSentences.ForCompleted(new FileDiffCompleted(15, 0, OmittedAtLeast: false, LineEndingsOnly: false)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_files_lines_come_in_as_one_change_on_the_dispatcher_once_all_are_there()
    {
        (Harness harness, ChangesViewModel panel) = Create(Fixtures.Changes20000Lines);
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
        List<(int Count, bool OnDispatcher)> inserts = [];
        panel.Lines.Inserted += (_, count) => inserts.Add((count, harness.Ui.IsPosting));

        harness.Ui.Post(() => panel.ActOnMarked());
        await harness.Ui.Until(() => !panel.IsFileLoading);

        // First that it is being read; then all of it, with the space over it and under it. The first hunk's line gives way to the header, which is there.
        inserts.ShouldBe([(1, true), (Fixtures.MostDiffLines - 1 + 2, true)]);
    }

    [Fact]
    public async Task The_arrow_keys_move_the_selection_at_once_and_the_diff_follows_after_a_rest()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);
        List<int> moved = [];
        harness.Ui.Post(() => panel.SelectionMoved += moved.Add);

        harness.Ui.Run(() => panel.MoveSelection(FileMove.Down)).ShouldBeTrue();
        harness.Ui.Run(() => panel.MoveSelection(FileMove.Down)).ShouldBeTrue();

        // Holding the key selects row after row and asks for none of them.
        harness.Ui.Run(() => panel.Files.Rows.Select(file => file.IsSelected).ToList()).ShouldBe([false, false, true]);
        moved.ShouldBe([1, 2]);
        harness.World.Changes.Opened.Count.ShouldBe(1);
        harness.Ui.Run(() => panel.Place!.Value.Path).ShouldBe("src/core/session.ts");

        harness.Time.Advance(TimeSpan.FromMilliseconds(ChangesViewModel.FileRestMilliseconds - 1));
        harness.World.Changes.Opened.Count.ShouldBe(1);

        harness.Time.Advance(TimeSpan.FromMilliseconds(1));
        await harness.Ui.Until(() => !panel.IsFileLoading && Texts(panel).Length == 4);
        harness.World.Changes.Opened.Select(call => call.FileId).ShouldBe(["fixture-from:fixture-to:0", "fixture-from:fixture-to:2"]);
        harness.Ui.Run(() => Texts(panel)[0]).ShouldBe("test/providers/contract.cancel.test.ts");
    }

    [Fact]
    public async Task Home_and_end_jump_and_the_ends_of_the_list_stop_the_arrows()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Run(() => panel.MoveSelection(FileMove.Up)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
        harness.Ui.Run(() => panel.MoveSelection(FileMove.End)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[2]);
        harness.Ui.Run(() => panel.MoveSelection(FileMove.Down)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[2]);
        harness.Ui.Run(() => panel.MoveSelection(FileMove.Home)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
    }

    [Fact]
    public async Task The_keys_never_select_the_row_that_counts_the_files_not_listed()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ChangesCut);

        harness.Ui.Run(() => panel.MoveSelection(FileMove.End)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
        harness.Ui.Post(() => panel.Files[1].SelectCommand.Execute(null));
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
        harness.Ui.Post(() => panel.Select(panel.Files[1]));
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
        harness.Ui.Run(() => panel.Files[1].IsSelected).ShouldBeFalse();
    }

    [Fact]
    public void With_no_list_the_keys_do_nothing()
    {
        (Harness harness, ChangesViewModel panel) = CreateEmpty();

        harness.Ui.Run(() => panel.MoveSelection(FileMove.Down)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_key_that_comes_back_to_the_open_file_asks_for_nothing()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Post(() => panel.MoveSelection(FileMove.Down));
        harness.Ui.Post(() => panel.MoveSelection(FileMove.Up));
        harness.Time.Advance(TimeSpan.FromMilliseconds(ChangesViewModel.FileRestMilliseconds));

        harness.World.Changes.Opened.Count.ShouldBe(1);
        harness.Ui.Run(() => Texts(panel).Length).ShouldBe(15);
    }

    [Fact]
    public async Task A_new_list_keeps_the_open_file_by_its_path_and_reads_it_again_only_when_its_id_changed()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);
        harness.Ui.Post(() => panel.Select(panel.Files[1]));
        await harness.Ui.Until(() => !panel.IsFileLoading && Texts(panel).Length == 5);
        ChangedFile provider = new("fixture-from:fixture-to:1", ChangeKind.Modified, "src/providers/provider.ts");

        // The same comparison listed again (a recording that changed nothing about it): nothing is read again.
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(
            ChangesScope.ThisRound, new ChangedFile(Fixtures.SessionFileId, ChangeKind.Modified, "src/core/session.ts"), provider, new ChangedFile("fixture-from:fixture-to:2", ChangeKind.Added, "test/providers/contract.cancel.test.ts")) with
        { ThreadIsWorking = false });
        await harness.Ui.Until(() => !panel.HasNotes);
        harness.Ui.Run(() => panel.Selected!.Path).ShouldBe("src/providers/provider.ts");
        harness.Ui.Run(() => panel.Files.Rows.Select(file => file.IsSelected).ToList()).ShouldBe([false, true, false]);
        harness.World.Changes.Opened.Count.ShouldBe(2);
        harness.Ui.Run(() => Texts(panel).Length).ShouldBe(5);

        // A new snapshot: the same path under a new id is read again.
        ChangedFile again = new("next-from:next-to:0", ChangeKind.Modified, "src/providers/provider.ts");
        harness.World.Changes.SetFile(Header(again), [new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@"), new DiffLine(DiffLineKind.Added, "new", NewNumber: 1)]);
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, again));
        await harness.Ui.Until(() => !panel.IsFileLoading && Texts(panel).Length == 2);
        harness.World.Changes.Opened[^1].FileId.ShouldBe("next-from:next-to:0");

        // The path is gone from the list: the first file is opened.
        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, new ChangedFile(Fixtures.SessionFileId, ChangeKind.Modified, "src/core/session.ts")));
        await harness.Ui.Until(() => !panel.IsFileLoading && Texts(panel).Length == 15);
        harness.Ui.Run(() => panel.Selected!.Path).ShouldBe("src/core/session.ts");
    }

    [Fact]
    public async Task Rows_and_lines_are_named_for_a_screen_reader_with_their_kind_first()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.Ui.Run(() => panel.Files.Rows.Select(file => file.AccessibleName).ToList()).ShouldBe(
        [
            "Modified, src/core/session.ts", "Modified, src/providers/provider.ts", "Added, test/providers/contract.cancel.test.ts",
        ]);
        harness.Ui.Run(() => Shown(panel).Select(line => line.AccessibleName).Take(5).ToList()).ShouldBe(
        [
            "Modified, src/core/session.ts, open",
            "Unchanged: import { Session } from './types'",
            "Removed: import { MODELS } from './anthropic-models'",
            "Added: import type { Provider } from '../providers/provider'",
            "Unchanged: blank line",
        ]);
        harness.Ui.Run(() => Shown(panel).ElementAt(7).AccessibleName).ShouldBe("Added: provider: Provider,");
        harness.Ui.Run(() => (panel.ThisRoundName, panel.WholeThreadName)).ShouldBe(("This round, selected", "Whole thread"));
    }

    [Fact]
    public async Task The_list_shows_at_most_eight_rows_before_it_scrolls()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);
        harness.Ui.Run(() => panel.VisibleFileRows).ShouldBe(3);

        harness.World.Changes.Set(Thread, FakeChangesService.Listing(ChangesScope.ThisRound, [.. Enumerable.Range(0, 30).Select(index => File(index, ChangeKind.Modified, $"src/file{index}.ts"))]));
        await harness.Ui.Until(() => panel.Files.Count == 30);

        harness.Ui.Run(() => panel.VisibleFileRows).ShouldBe(ChangesViewModel.MostFileRowsShown);
        ChangesViewModel.MostFileRowsShown.ShouldBe(8);
    }

    [Fact]
    public async Task A_thread_that_was_removed_ends_the_list_and_the_panel_still_closes()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.ThreadWithChanges);

        harness.World.Changes.Remove(Thread);
        harness.Ui.Post(() => panel.Close());
        harness.Ui.Post(() => panel.Dispose());

        harness.Ui.Run(() => (panel.IsLoaded, panel.Files.Count)).ShouldBe((false, 0));
    }
}

