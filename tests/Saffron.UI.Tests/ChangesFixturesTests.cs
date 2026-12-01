using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The fake Changes service and the fixtures slice 2d's UI stream builds against (feature 0005, section 9.3): the Main
/// frame's panel and the states no frame draws. Written by step 0 as stubs; the UI stream owns them from there.
/// </summary>
public sealed class ChangesFixturesTests
{
    private static readonly ThreadId Thread = new("t1");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void The_new_names_are_listed_and_each_makes_a_world()
    {
        string[] names =
        [
            Fixtures.ThreadWithChanges, Fixtures.ChangesScratchpad, Fixtures.ChangesNothingYet, Fixtures.ChangesNoChanges, Fixtures.ChangesNotRecorded,
            Fixtures.ChangesBinary, Fixtures.ChangesCut, Fixtures.ChangesNotes, Fixtures.Changes20000Lines,
        ];

        names.ShouldBe(
        [
            "thread-with-changes", "changes-scratchpad", "changes-nothing-yet", "changes-no-changes", "changes-not-recorded", "changes-binary", "changes-cut",
            "changes-notes", "changes-20000-lines",
        ]);
        foreach (string name in names)
        {
            Fixtures.Names.ShouldContain(name);
            Fixtures.Create(name).ShouldNotBeNull(name);
        }
    }

    [Fact]
    public async Task The_main_frames_panel_lists_three_files_in_this_round_and_its_first_files_fifteen_lines()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ThreadWithChanges)!;

        ChangesSnapshot round = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.ThisRound);
        ChangesSnapshot whole = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.WholeThread);
        List<FileDiffDelta> diff = await ReadFileAsync(world.Changes, Fixtures.MainThread, round.Files[0].Id);

        round.Empty.ShouldBe(ChangesEmpty.None);
        round.Files.Select(file => (file.Kind, file.Path)).ShouldBe(
        [
            (ChangeKind.Modified, "src/core/session.ts"), (ChangeKind.Modified, "src/providers/provider.ts"), (ChangeKind.Added, "test/providers/contract.cancel.test.ts"),
        ]);
        whole.Files.Count.ShouldBe(4);
        round.Files[0].Id.ShouldBe(Fixtures.SessionFileId);
        diff[0].ShouldBeOfType<FileDiffOpened>().Header.Path.ShouldBe("src/core/session.ts");
        DiffLine[] lines = [.. diff.OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines)];
        lines.Select(line => line.Kind).ShouldBe(
        [
            DiffLineKind.Hunk, DiffLineKind.Context, DiffLineKind.Removed, DiffLineKind.Added, DiffLineKind.Context, DiffLineKind.Context, DiffLineKind.Context, DiffLineKind.Added,
            DiffLineKind.Context, DiffLineKind.Removed, DiffLineKind.Added, DiffLineKind.Added, DiffLineKind.Added, DiffLineKind.Added, DiffLineKind.Context,
        ]);
        lines[2].Text.ShouldBe("import { MODELS } from './anthropic-models'");
        lines[^1].ShouldBe(new DiffLine(DiffLineKind.Context, "  if (!model) throw new UnknownModel()", 8, 12));
        diff[^1].ShouldBe(new FileDiffCompleted(15, 0, OmittedAtLeast: false, LineEndingsOnly: false));
    }

    [Theory]
    [InlineData(Fixtures.ChangesNothingYet, ChangesEmpty.NothingRecorded, RecordingState.Recording)]
    [InlineData(Fixtures.ChangesNoChanges, ChangesEmpty.NoChanges, RecordingState.Idle)]
    public async Task An_empty_panel_says_why(string fixture, ChangesEmpty why, RecordingState recording)
    {
        ChangesSnapshot list = await FirstListAsync(Fixtures.Create(fixture)!.Changes, Fixtures.MainThread, ChangesScope.ThisRound);

        (list.Empty, list.Recording, list.Files.Count).ShouldBe((why, recording, 0));
    }

    [Fact]
    public async Task The_scratchpad_fixture_selects_a_scratchpad_thread_with_no_repository()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ChangesScratchpad)!;

        world.Workspace.Snapshot.Selection.ShouldBe(new Saffron.Contracts.Workspace.ThreadSelected(Fixtures.OutlineThread));
        (await FirstListAsync(world.Changes, Fixtures.OutlineThread, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.Scratchpad);
    }

    [Fact]
    public async Task A_failed_recording_is_on_the_list_and_on_the_threads_snapshot()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ChangesNotRecorded)!;

        ChangesSnapshot list = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.ThisRound);
        ThreadSnapshot thread = await FirstAsync(world.Threads.ObserveAsync(Fixtures.MainThread, 10, Cancel), batch => batch.Deltas.OfType<ThreadReset>().Single().Snapshot);

        (list.Recording, list.Files.Count).ShouldBe((RecordingState.Failed, 3));
        thread.ChangesNotRecorded.ShouldBeTrue();
        (await FirstAsync(Fixtures.Create(Fixtures.ThreadWithChanges)!.Threads.ObserveAsync(Fixtures.MainThread, 10, Cancel), batch => batch.Deltas.OfType<ThreadReset>().Single().Snapshot))
            .ChangesNotRecorded.ShouldBeFalse();
    }

    [Fact]
    public async Task Every_kind_of_file_that_is_not_rendered_is_listed_with_its_header()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ChangesBinary)!;
        ChangesSnapshot list = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.ThisRound);

        List<FileDiffHeader> headers = [];
        foreach (ChangedFile file in list.Files)
        {
            headers.Add((await ReadFileAsync(world.Changes, Fixtures.MainThread, file.Id))[0].ShouldBeOfType<FileDiffOpened>().Header);
        }

        headers.Select(header => header.Kind).ShouldBe(
        [
            FileDiffKind.Binary, FileDiffKind.TooLarge, FileDiffKind.ModeOnly, FileDiffKind.Text, FileDiffKind.NestedRepository, FileDiffKind.Empty, FileDiffKind.Text,
        ]);
        (headers[0].OldBytes, headers[0].NewBytes).ShouldBe((44 * 1024, 48 * 1024));
        (headers[2].OldMode, headers[2].NewMode).ShouldBe(("100644", "100755"));
        headers.Select(header => header.IsLink).ShouldBe([false, false, false, true, false, false, false]);
        (headers[6].Change, headers[6].NewBytes, headers[6].NewMode).ShouldBe((ChangeKind.Deleted, null, null));
    }

    [Fact]
    public async Task The_cut_fixture_shows_the_line_bound_and_counts_the_lines_and_files_beyond()
    {
        FakeWorld world = Fixtures.Create(Fixtures.ChangesCut)!;
        ChangesSnapshot list = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.ThisRound);

        List<FileDiffDelta> diff = await ReadFileAsync(world.Changes, Fixtures.MainThread, list.Files[0].Id);

        list.MoreFiles.ShouldBe(312);
        diff.OfType<DiffLinesAppended>().Sum(appended => appended.Lines.Count).ShouldBe(20000);
        diff[^1].ShouldBe(new FileDiffCompleted(20000, 4512, OmittedAtLeast: false, LineEndingsOnly: false));
    }

    [Fact]
    public async Task The_notes_fixture_carries_every_note_at_once()
    {
        ChangesSnapshot list = await FirstListAsync(Fixtures.Create(Fixtures.ChangesNotes)!.Changes, Fixtures.MainThread, ChangesScope.WholeThread);

        list.Notes.ShouldBe(new ChangesNotes(new DateTimeOffset(2026, 11, 30, 14, 2, 0, TimeSpan.Zero), OutsideChanges: true, Gap: true, SkippedLarge: 2, SkippedNested: 1, SkippedOther: 1));
        (list.Recording, list.ThreadIsWorking, list.SharedFolder).ShouldBe((RecordingState.Recording, true, true));
    }

    [Fact]
    public async Task Twenty_thousand_lines_arrive_as_the_header_eleven_batches_of_at_most_2000_and_the_counts()
    {
        FakeWorld world = Fixtures.Create(Fixtures.Changes20000Lines)!;

        List<FileDiffDelta> diff = await ReadFileAsync(world.Changes, Fixtures.MainThread, Fixtures.SessionFileId);

        diff[0].ShouldBeOfType<FileDiffOpened>();
        int[] sizes = [.. diff.OfType<DiffLinesAppended>().Select(appended => appended.Lines.Count)];
        sizes.Length.ShouldBe(11);
        sizes[0].ShouldBe(FakeChangesService.FirstBatchLines);
        sizes.ShouldAllBe(size => size <= FakeChangesService.BatchLines);
        sizes.Sum().ShouldBe(Fixtures.MostDiffLines);
        diff[^1].ShouldBe(new FileDiffCompleted(20000, 0, OmittedAtLeast: false, LineEndingsOnly: false));
    }

    [Fact]
    public async Task The_long_fixture_also_holds_one_line_of_5000_characters_and_lists_2000_files_in_the_whole_thread()
    {
        // What V2d-16 measures beside the 20,000 rows: a line far longer than the panel, and a file list at its bound.
        FakeWorld world = Fixtures.Create(Fixtures.Changes20000Lines)!;

        List<FileDiffDelta> diff = await ReadFileAsync(world.Changes, Fixtures.MainThread, Fixtures.SessionFileId);
        ChangesSnapshot round = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.ThisRound);
        ChangesSnapshot whole = await FirstListAsync(world.Changes, Fixtures.MainThread, ChangesScope.WholeThread);

        DiffLine[] lines = [.. diff.OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines)];
        lines[Fixtures.LongLineIndex].Text.Length.ShouldBe(Fixtures.LongLineCharacters);
        lines.Count(line => line.Text.Length > 200).ShouldBe(1);
        (Fixtures.LongLineIndex, Fixtures.LongLineCharacters).ShouldBe((3, 5000));
        round.Files.Count.ShouldBe(1);
        whole.Files.Count.ShouldBe(Fixtures.MostFilesListed);
        Fixtures.MostFilesListed.ShouldBe(2000);
        whole.Files[0].ShouldBe(round.Files[0]);
        whole.Files.Select(file => file.Id).Distinct().Count().ShouldBe(2000);
    }

    [Fact]
    public async Task A_thread_nobody_set_a_list_for_has_nothing_recorded_and_a_new_list_reaches_its_observer()
    {
        FakeChangesService changes = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        await using IAsyncEnumerator<ChangesBatch> batches = changes.ObserveAsync(Thread, ChangesScope.ThisRound, stop.Token).GetAsyncEnumerator(stop.Token);
        (await batches.MoveNextAsync()).ShouldBeTrue();
        ChangesSnapshot first = batches.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ChangesReset>().Snapshot;

        ChangesSnapshot listing = FakeChangesService.Listing(ChangesScope.ThisRound, new ChangedFile("a:b:0", ChangeKind.Added, "new.txt"));
        changes.Set(Thread, FakeChangesService.Listing(ChangesScope.WholeThread));
        changes.Set(Thread, listing);
        (await batches.MoveNextAsync()).ShouldBeTrue();
        ChangesDelta second = batches.Current.Deltas.ShouldHaveSingleItem();
        changes.SetRecording(Thread, RecordingState.Failed, threadIsWorking: false);
        (await batches.MoveNextAsync()).ShouldBeTrue();

        first.Empty.ShouldBe(ChangesEmpty.NothingRecorded);
        second.ShouldBe(new ChangesReset(listing));
        batches.Current.Deltas.ShouldBe([new RecordingChanged(RecordingState.Failed, ThreadIsWorking: false)]);
        changes.Observed.ShouldBe([new ObserveChangesCall(Thread, ChangesScope.ThisRound)]);
        (await FirstListAsync(changes, Thread, ChangesScope.ThisRound)).ShouldBe(listing with { Recording = RecordingState.Failed });
    }

    [Fact]
    public async Task A_removed_threads_list_ends()
    {
        FakeChangesService changes = new();
        await using IAsyncEnumerator<ChangesBatch> batches = changes.ObserveAsync(Thread, ChangesScope.ThisRound, Cancel).GetAsyncEnumerator(Cancel);
        (await batches.MoveNextAsync()).ShouldBeTrue();

        changes.Remove(Thread);

        (await batches.MoveNextAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_no_list_names_opens_as_unreadable_and_a_held_file_sends_nothing_until_released()
    {
        FakeChangesService changes = new();
        TaskCompletionSource release = new();
        changes.OpenWaitsFor = release.Task;

        Task<List<FileDiffDelta>> reading = ReadFileAsync(changes, Thread, "gone:gone:0");
        await Task.Yield();
        bool sentWhileHeld = reading.IsCompleted;
        release.SetResult();
        List<FileDiffDelta> diff = await reading;

        sentWhileHeld.ShouldBeFalse();
        diff[0].ShouldBeOfType<FileDiffOpened>().Header.Kind.ShouldBe(FileDiffKind.Unreadable);
        diff[^1].ShouldBeOfType<FileDiffCompleted>();
        changes.Opened.ShouldBe([new OpenFileCall(Thread, ChangesScope.ThisRound, "gone:gone:0")]);
    }

    private static Task<ChangesSnapshot> FirstListAsync(FakeChangesService changes, ThreadId thread, ChangesScope scope) =>
        FirstAsync(changes.ObserveAsync(thread, scope, Cancel), batch => batch.Deltas.OfType<ChangesReset>().Single().Snapshot);

    private static async Task<TResult> FirstAsync<TBatch, TResult>(IAsyncEnumerable<TBatch> stream, Func<TBatch, TResult> read)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        await foreach (TBatch batch in stream.WithCancellation(stop.Token))
        {
            return read(batch);
        }

        throw new InvalidOperationException("The stream ended before its first batch.");
    }

    private static async Task<List<FileDiffDelta>> ReadFileAsync(FakeChangesService changes, ThreadId thread, string fileId)
    {
        List<FileDiffDelta> deltas = [];
        await foreach (FileDiffBatch batch in changes.ObserveFileAsync(thread, ChangesScope.ThisRound, fileId, Cancel))
        {
            deltas.AddRange(batch.Deltas);
        }

        return deltas;
    }
}
