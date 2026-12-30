using System.Collections.Concurrent;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0005, sections 5 and 8 (AC-3, AC-4, AC-6, AC-9): what the Changes panel is told about a thread, from its
/// snapshots, in each scope; a file's lines in batches; the bounds; and every reason there is nothing to show.
/// </summary>
public sealed class ChangesServiceTests : IAsyncDisposable
{
    private readonly SnapshotWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task This_round_compares_the_turns_two_ends_and_whole_thread_the_first_and_last()
    {
        await _world.StartAsync();
        SnapshotWorld.Write(_world.Folder, "c.txt", "there before the thread\n");
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "two\n");
            SnapshotWorld.Write(folder, "b.txt", "new\n");
            File.Delete(Path.Combine(folder, "c.txt"));
        }));
        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);

        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);
        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);

        (round.Scope, round.Empty, round.MoreFiles).ShouldBe((ChangesScope.ThisRound, ChangesEmpty.None, 0));
        round.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "a.txt"), (ChangeKind.Added, "b.txt"), (ChangeKind.Deleted, "c.txt")]);
        whole.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Added, "a.txt"), (ChangeKind.Added, "b.txt"), (ChangeKind.Deleted, "c.txt")]);

        // Section 9.1: an id names the two commits compared and the file's place in the list.
        round.Files.Select(file => file.Id).ShouldBe([.. Enumerable.Range(0, 3).Select(ordinal => $"{rows[1].CommitId}:{rows[2].CommitId}:{ordinal}")]);
        whole.Files[0].Id.ShouldBe($"{rows[0].CommitId}:{rows[2].CommitId}:0");
        (round.Recording, round.ThreadIsWorking, round.SharedFolder).ShouldBe((RecordingState.Idle, false, true));
        round.Notes.ShouldBe(new ChangesNotes(null, OutsideChanges: false, Gap: false, 0, 0, 0));
    }

    [Fact]
    public async Task A_files_lines_are_sent_after_its_header_and_before_its_counts()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "kept\none\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "kept\ntwo\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 3);
        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();

        List<FileDiffBatch> batches = await _world.OpenAsync(thread, ChangesScope.ThisRound, file.Id);

        List<FileDiffDelta> deltas = [.. batches.SelectMany(batch => batch.Deltas)];
        deltas.Select(delta => delta.GetType().Name).ShouldBe([nameof(FileDiffOpened), nameof(DiffLinesAppended), nameof(FileDiffCompleted)]);
        ((FileDiffOpened)deltas[0]).Header.ShouldBe(new FileDiffHeader(file.Id, "a.txt", ChangeKind.Modified, FileDiffKind.Text, 9, 9, IsLink: false, "100644", "100644", Lines: 3));
        ((DiffLinesAppended)deltas[1]).Lines.ShouldBe(
        [
            new DiffLine(DiffLineKind.Hunk, "@@ -1,2 +1,2 @@"),
            new DiffLine(DiffLineKind.Context, "kept", 1, 1),
            new DiffLine(DiffLineKind.Removed, "one", 2, null),
            new DiffLine(DiffLineKind.Added, "two", null, 2),
        ]);
        deltas[2].ShouldBe(new FileDiffCompleted(ShownLines: 4, OmittedLines: 0, OmittedAtLeast: false, LineEndingsOnly: false));
    }

    [Fact]
    public async Task What_the_user_had_changed_before_the_thread_is_not_its_change()
    {
        await _world.StartAsync();

        // My checkout (AC-4): the user's own uncommitted work is in the folder when the thread starts.
        SnapshotWorld.Write(_world.Folder, "mine.txt", "the user's uncommitted edit\n");
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "agent.txt", "the thread's\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);

        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);
        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);

        whole.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Added, "agent.txt")]);
        round.Files.Select(file => file.Path).ShouldBe(["agent.txt"]);
        whole.SharedFolder.ShouldBeTrue();
    }

    [Fact]
    public async Task An_edit_between_turns_is_not_in_this_round_and_is_noted_on_whole_thread()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Notes.OutsideChanges.ShouldBeFalse();

        SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's, between the thread's turns\n");
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 4);

        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);
        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);

        round.Files.Select(file => file.Path).ShouldBe(["b.txt"]);
        round.Notes.OutsideChanges.ShouldBeFalse();
        whole.Files.Select(file => file.Path).ShouldBe(["a.txt", "b.txt", "by-hand.txt"]);
        whole.Notes.OutsideChanges.ShouldBeTrue();
    }

    /// <summary>Feature 0051: the folder stopped being whole for its snapshots between two turns, which writes a marker, and nobody edited anything.</summary>
    [Fact]
    public async Task A_marker_with_the_files_of_the_snapshot_before_it_is_no_outside_change()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);

        _world.Git.HoldsUnseen = () => true;
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 4);

        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).Select(row => row.Kind)
            .ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn]);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Notes.OutsideChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task While_a_turn_runs_the_whole_thread_is_at_the_round_before_it()
    {
        // Review 0001, design answers m-1: the marker before a running turn brackets a turn that has not ended (DQ-82).
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's, between the thread's turns\n");
        TurnGate hold = new();
        Fixture.Provider.Enqueue(_world.Acting(_ => { }).Wait(hold).Emit(new TurnCompleted()));
        try
        {
            (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
            await hold.Reached;
            await _world.AttemptsAsync(thread, 3);

            (await _world.ListAsync(thread, ChangesScope.WholeThread)).Round.ShouldBe(1);
        }
        finally
        {
            hold.Release();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_project_at_a_subfolder_records_only_that_folder(bool worktree)
    {
        await _world.StartAsync(relativeFolder: "src/app");
        SnapshotWorld.Write(_world.Top, "elsewhere.txt", "the rest of the repository\n");
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "inside.txt", "the thread's\n");
            SnapshotWorld.Write(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, "outside.txt", "not the thread's folder\n");
        }));

        ThreadId thread = await _world.RunAsync(worktree ? SnapshotWorld.Worktree : SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);

        SnapshotPlace place = _world.Place(thread);
        string top = worktree ? Fixture.Paths.WorktreeDirectory(_world.ProjectId, thread.Value) : _world.Top;
        string common = Path.Combine(_world.Top, ".git");
        place.ShouldBe(new SnapshotPlace(
            thread.Value, Path.Combine(_world.StoreFolder(thread), "store.git"), Path.Combine(_world.StoreFolder(thread), "index"), top,
            worktree ? Path.Combine(common, "worktrees", thread.Value) : common, common, "src/app"));
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Added, "src/app/inside.txt")]);
    }

    [Fact]
    public async Task A_20000_line_diff_arrives_in_batches_of_at_most_2000()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "big.txt", string.Concat(Enumerable.Range(1, 25_000).Select(line => $"line {line}\n")))));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        List<FileDiffBatch> batches = await _world.OpenAsync(thread, ChangesScope.ThisRound, file.Id);
        TimeSpan took = System.Diagnostics.Stopwatch.GetElapsedTime(started);

        // At most 30 batches a second: ten waits of a thirtieth of a second lie between the eleven (a lower bound, so no race).
        took.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(300));

        // Section 8.4: 500 lines first, then at most 2,000 a batch; one batch is what the UI thread applies in one go.
        List<int> sizes = [.. batches.Select(batch => batch.Deltas.OfType<DiffLinesAppended>().Sum(lines => lines.Lines.Count)).Where(size => size > 0)];
        sizes.ShouldBe([500, 2000, 2000, 2000, 2000, 2000, 2000, 2000, 2000, 2000, 1500]);
        batches.ShouldAllBe(batch => batch.Deltas.Count == 1);

        // Feature 0050, AC-13: how much there is comes first, with what is left out counted and the hunk's header not.
        FileDiffHeader opened = batches[0].Deltas.ShouldHaveSingleItem().ShouldBeOfType<FileDiffOpened>().Header;
        (opened.Lines, opened.LinesAtLeast).ShouldBe((25_000, false));

        // The hunk's header is a line: 25,001 in all, the first 20,000 shown and the rest counted exactly.
        batches[^1].Deltas.ShouldHaveSingleItem().ShouldBe(new FileDiffCompleted(ShownLines: 20_000, OmittedLines: 5001, OmittedAtLeast: false, LineEndingsOnly: false));
        DiffLine last = batches[^2].Deltas.OfType<DiffLinesAppended>().Single().Lines[^1];
        last.ShouldBe(new DiffLine(DiffLineKind.Added, "line 19999", null, 19_999));
    }

    [Fact]
    public async Task More_than_2000_files_ends_with_a_count()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            for (int index = 0; index < 2005; index++)
            {
                SnapshotWorld.Write(folder, $"made/{index:0000}.txt", "x\n");
            }
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);

        (list.Empty, list.Files.Count, list.MoreFiles).ShouldBe((ChangesEmpty.None, 2000, 5));
        list.Files[^1].Path.ShouldBe("made/1999.txt");
    }

    [Fact]
    public async Task More_files_than_the_engine_lists_is_too_many_to_list_and_names_the_bound()
    {
        Fixture.Changes = new ChangesOptions { MostFiles = 1, MostListedFiles = 2 };
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            for (int index = 0; index < 3; index++)
            {
                SnapshotWorld.Write(folder, $"made/{index}.txt", "x\n");
            }
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);

        (list.Empty, list.Files.Count, list.MoreFiles, list.MostListed).ShouldBe((ChangesEmpty.TooLargeToList, 0, 0, 2));
    }

    [Fact]
    public async Task As_many_files_as_the_engine_lists_are_listed()
    {
        Fixture.Changes = new ChangesOptions { MostFiles = 1, MostListedFiles = 2 };
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "made/0.txt", "x\n");
            SnapshotWorld.Write(folder, "made/1.txt", "x\n");
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);

        (list.Empty, list.Files.Count, list.MoreFiles, list.MostListed).ShouldBe((ChangesEmpty.None, 1, 1, 0));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_file_that_is_not_text_opens_with_what_it_is_and_no_lines()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes and links are made on Unix only.");
        Fixture.Changes = new ChangesOptions { MostBlobBytes = 64 };
        await _world.StartAsync();
        SnapshotWorld.Write(_world.Folder, "script.sh", "echo\n");
        SnapshotWorld.Write(_world.Folder, "gone.txt", "was here\n");
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.WriteAllBytes(Path.Combine(folder, "binary.bin"), [1, 2, 0, 3]);
            SnapshotWorld.Write(folder, "empty.txt", string.Empty);
            SnapshotWorld.Write(folder, "large.txt", new string('x', 65) + "\n");
            File.CreateSymbolicLink(Path.Combine(folder, "link"), "gone.txt");
            File.SetUnixFileMode(Path.Combine(folder, "script.sh"), File.GetUnixFileMode(Path.Combine(folder, "script.sh")) | UnixFileMode.UserExecute);
            File.Delete(Path.Combine(folder, "gone.txt"));
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);
        Dictionary<string, FileDiffHeader> headers = [];
        Dictionary<string, List<FileDiffDelta>> rest = [];
        foreach (ChangedFile file in list.Files)
        {
            List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, file.Id)).SelectMany(batch => batch.Deltas)];
            headers[file.Path] = deltas[0].ShouldBeOfType<FileDiffOpened>().Header;
            rest[file.Path] = [.. deltas.Skip(1)];
        }

        list.Files.Select(file => (file.Kind, file.Path)).ShouldBe(
        [
            (ChangeKind.Added, "binary.bin"), (ChangeKind.Added, "empty.txt"), (ChangeKind.Deleted, "gone.txt"), (ChangeKind.Added, "large.txt"),
            (ChangeKind.Added, "link"), (ChangeKind.Modified, "script.sh"),
        ]);
        FileDiffCompleted nothing = new(0, 0, OmittedAtLeast: false, LineEndingsOnly: false);
        (headers["binary.bin"].Kind, headers["binary.bin"].OldBytes, headers["binary.bin"].NewBytes).ShouldBe((FileDiffKind.Binary, null, 4));
        rest["binary.bin"].ShouldBe([nothing]);
        (headers["empty.txt"].Kind, headers["empty.txt"].NewBytes).ShouldBe((FileDiffKind.Empty, 0));
        rest["empty.txt"].ShouldBe([nothing]);
        (headers["large.txt"].Kind, headers["large.txt"].NewBytes).ShouldBe((FileDiffKind.TooLarge, 66));
        rest["large.txt"].ShouldBe([nothing]);
        (headers["script.sh"].Kind, headers["script.sh"].OldMode, headers["script.sh"].NewMode).ShouldBe((FileDiffKind.ModeOnly, "100644", "100755"));
        rest["script.sh"].ShouldBe([nothing]);

        // A link is said with its text, never followed, and sends no line (DQ-68); a deleted file is its lines, removed.
        (headers["link"].Kind, headers["link"].IsLink, headers["link"].OldMode, headers["link"].NewMode, headers["link"].LinkTarget)
            .ShouldBe((FileDiffKind.Link, true, null, "120000", "gone.txt"));
        rest["link"].ShouldBe([nothing]);
        (headers["gone.txt"].Kind, headers["gone.txt"].Change, headers["gone.txt"].NewMode).ShouldBe((FileDiffKind.Text, ChangeKind.Deleted, null));
        rest["gone.txt"].OfType<DiffLinesAppended>().Single().Lines.Select(line => (line.Kind, line.Text)).ShouldBe([(DiffLineKind.Hunk, "@@ -1,1 +0,0 @@"), (DiffLineKind.Removed, "was here")]);

        // Git was asked for a patch only where one can be shown or sized.
        _world.Git.Calls.Count(call => call == "patch").ShouldBe(5);
    }

    /// <summary>
    /// Infosec L-3: a link's target is said in one sentence only when its one line is the whole of it. A target of more
    /// than one line, one that ends in a carriage return, or one with a hidden character opens as its lines, with their tags.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_link_whose_target_one_line_cannot_say_opens_as_its_lines()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links are made on Unix only.");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.CreateSymbolicLink(Path.Combine(folder, "two-lines"), "docs\n../../etc/passwd");
            File.CreateSymbolicLink(Path.Combine(folder, "return"), "docs\r");
            File.CreateSymbolicLink(Path.Combine(folder, "hidden"), "docs\u202Etxt.exe");
            File.CreateSymbolicLink(Path.Combine(folder, "plain"), "docs");
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        ChangesSnapshot list = await _world.ListAsync(thread, ChangesScope.WholeThread);
        Dictionary<string, FileDiffHeader> headers = [];
        Dictionary<string, List<DiffLine>> lines = [];
        foreach (ChangedFile file in list.Files)
        {
            List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, file.Id)).SelectMany(batch => batch.Deltas)];
            headers[file.Path] = deltas[0].ShouldBeOfType<FileDiffOpened>().Header;
            lines[file.Path] = [.. deltas.OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines)];
        }

        (headers["plain"].Kind, headers["plain"].LinkTarget).ShouldBe((FileDiffKind.Link, "docs"));
        foreach (string path in (string[])["two-lines", "return", "hidden"])
        {
            (headers[path].Kind, headers[path].IsLink, headers[path].LinkTarget).ShouldBe((FileDiffKind.Text, true, null), path);
        }

        lines["two-lines"].Where(line => line.Kind == DiffLineKind.Added).Select(line => line.Text).ShouldBe(["docs", "../../etc/passwd"]);
        lines["hidden"].Single(line => line.Kind == DiffLineKind.Added).Hidden.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_files_text_and_path_are_made_safe_to_draw()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "evil\u202Etxt.exe", "\tif (admin\u202E) \u200Breturn;\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.ShouldHaveSingleItem();
        List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, file.Id)).SelectMany(batch => batch.Deltas)];

        file.Path.ShouldBe("evil\uFFFDtxt.exe");
        ((FileDiffOpened)deltas[0]).Header.Path.ShouldBe("evil\uFFFDtxt.exe");
        DiffLine line = ((DiffLinesAppended)deltas[1]).Lines[1];
        line.ShouldBe(line with { Kind = DiffLineKind.Added, Text = "    if (admin\uFFFD) \uFFFDreturn;", OldNumber = null, NewNumber = 1 });
        line.Hidden.ShouldNotBeNull().ShouldBe([new HiddenCharacter(13, 0x202E), new HiddenCharacter(16, 0x200B)]);
    }

    [Fact]
    public async Task A_change_of_line_endings_alone_is_said_and_no_carriage_return_is_drawn()
    {
        await _world.StartAsync();
        SnapshotWorld.Write(_world.Folder, "a.txt", "one\r\ntwo\r\n");
        SnapshotWorld.Write(_world.Folder, "b.txt", "one\r\ntwo\r\n");
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "one\ntwo\n");
            SnapshotWorld.Write(folder, "b.txt", "one\nthree\n");
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(thread, 2);
        IReadOnlyList<ChangedFile> files = (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files;

        List<FileDiffDelta> endings = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, files[0].Id)).SelectMany(batch => batch.Deltas)];
        List<FileDiffDelta> edited = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, files[1].Id)).SelectMany(batch => batch.Deltas)];

        endings.OfType<FileDiffCompleted>().Single().LineEndingsOnly.ShouldBeTrue();
        endings.OfType<DiffLinesAppended>().Single().Lines.Skip(1).Select(line => line.Text).ShouldBe(["one", "two", "one", "two"]);
        edited.OfType<FileDiffCompleted>().Single().LineEndingsOnly.ShouldBeFalse();
    }

    [Theory]
    [InlineData("not an id")]
    [InlineData("0:1:2")]
    [InlineData("{from}:{to}:99")]
    [InlineData("{from}:{to}:-1")]
    [InlineData("{from}:{to}:0:0")]
    [InlineData("{other}:{to}:0")]
    [InlineData("{from}:HEAD:0")]
    public async Task An_id_that_names_no_file_of_the_thread_opens_as_unreadable_and_git_is_not_given_it(string shape)
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);
        await _world.ListAsync(thread, ChangesScope.WholeThread);
        string id = shape.Replace("{from}", rows[0].CommitId, StringComparison.Ordinal).Replace("{to}", rows[1].CommitId, StringComparison.Ordinal)
            .Replace("{other}", new string('a', 40), StringComparison.Ordinal);
        int calls = _world.Git.Calls.Count;

        List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, ChangesScope.WholeThread, id)).SelectMany(batch => batch.Deltas)];

        deltas.ShouldBe(
        [
            new FileDiffOpened(new FileDiffHeader(id, string.Empty, ChangeKind.Modified, FileDiffKind.Unreadable, null, null, IsLink: false, null, null)),
            new FileDiffCompleted(0, 0, OmittedAtLeast: false, LineEndingsOnly: false),
        ]);
        _world.Git.Calls.Count.ShouldBe(calls);
    }

    [Fact]
    public async Task A_files_id_stays_good_when_a_newer_snapshot_arrives()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        ChangedFile first = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 3);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["b.txt"]);

        List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, ChangesScope.ThisRound, first.Id)).SelectMany(batch => batch.Deltas)];

        ((FileDiffOpened)deltas[0]).Header.Path.ShouldBe("a.txt");
        ((FileDiffOpened)deltas[0]).Header.Kind.ShouldBe(FileDiffKind.Text);
    }

    [Fact]
    public async Task A_thread_still_working_shows_the_last_finished_round()
    {
        await _world.StartAsync();
        TurnGate first = new();
        Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")).Wait(first).Emit(new TurnCompleted()));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Checkout);
        await using ThreadView view = Fixture.Observe(thread);
        await first.Reached;

        // A baseline, and the first turn still running.
        ChangesSnapshot early = await _world.ListAsync(thread, ChangesScope.ThisRound);
        (early.Empty, early.ThreadIsWorking, (await _world.ListAsync(thread, ChangesScope.WholeThread)).Empty).ShouldBe((ChangesEmpty.NoRoundYet, true, ChangesEmpty.NoRoundYet));
        first.Release();
        await view.WaitForStateAsync(ThreadState.Done);
        await _world.AttemptsAsync(thread, 2);

        // Between turns the user edits, so the second turn begins with a marker; the round shown is still the first's.
        SnapshotWorld.Write(_world.Folder, "by-hand.txt", "the user's\n");
        TurnGate second = new();
        Fixture.Provider.Enqueue(_world.Acting(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")).Wait(second).Emit(new TurnCompleted()));
        (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
        await second.Reached;
        await _world.AttemptsAsync(thread, 3);

        ChangesSnapshot working = await _world.ListAsync(thread, ChangesScope.ThisRound);

        (working.ThreadIsWorking, working.Recording).ShouldBe((true, RecordingState.Idle));
        working.Files.Select(file => file.Path).ShouldBe(["a.txt"]);
        second.Release();
        await view.WaitForTurnAsync(2, ThreadState.Done);
    }

    [Fact]
    public async Task A_round_that_changed_nothing_says_so()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 3);
        int lists = _world.Git.Calls.Count(call => call == "changes");

        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.NoChanges);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Count.ShouldBe(1);

        // Two snapshots of one tree have nothing between them: git is not asked.
        _world.Git.Calls.Count(call => call == "changes").ShouldBe(lists + 1);
    }

    [Fact]
    public async Task A_round_after_a_failed_attempt_is_noted_as_covering_a_gap_and_what_was_left_out_is_counted()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "one\n");
            _world.Git.FailNextCapture(SnapshotCodes.GitFailed);
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        ChangesSnapshot failed = await _world.ListAsync(thread, ChangesScope.ThisRound);
        _world.Git.Skips = new SnapshotSkips(TooLarge: 2, Nested: 1, Other: 3);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 4);
        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);
        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);

        // The failed turn has no round of its own; what is listed is said to be the last that was recorded.
        (failed.Empty, failed.Recording).ShouldBe((ChangesEmpty.NoRoundYet, RecordingState.Failed));

        // The marker before the second turn took up the first turn's changes, so the second round is the turn's own.
        round.Files.Select(file => file.Path).ShouldBe(["b.txt"]);
        round.Notes.ShouldBe(new ChangesNotes(null, OutsideChanges: false, Gap: false, 2, 1, 3));
        round.Recording.ShouldBe(RecordingState.Idle);
        whole.Files.Select(file => file.Path).ShouldBe(["a.txt", "b.txt"]);

        // That marker holds the thread's own unrecorded turn: it is not said to be anyone else's change.
        whole.Notes.OutsideChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task A_round_whose_own_before_snapshot_failed_is_noted_as_covering_a_gap()
    {
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        SnapshotWorld.Write(_world.WorkingDirectory(thread), "by-hand.txt", "between turns\n");
        _world.Git.FailNextCapture(SnapshotCodes.GitFailed);
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "b.txt", "two\n")));
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 4);

        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);

        round.Files.Select(file => file.Path).ShouldBe(["b.txt", "by-hand.txt"]);
        round.Notes.Gap.ShouldBeTrue();
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Notes.Gap.ShouldBeFalse();
    }

    [Fact]
    public async Task Without_git_the_panel_says_changes_are_not_recorded()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId recorded = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.AttemptsAsync(recorded, 2);

        _world.Git.Available = false;
        ThreadId made = await _world.RunAsync(SnapshotWorld.Checkout);

        (await _world.ListAsync(recorded, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.GitUnavailable);
        (await _world.ListAsync(made, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.GitUnavailable);
        Fixture.Column($"SELECT count(*) FROM event WHERE kind = 'snapshot' AND thread_id = '{made.Value}'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_list_git_cannot_read_or_cannot_hold_says_which()
    {
        Fixture.Changes = new ChangesOptions { MostFiles = 1 };
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);

        _world.Git.ListsTooLarge = true;
        ChangesSnapshot tooLarge = await _world.ListAsync(thread, ChangesScope.WholeThread);
        _world.Git.ListsTooLarge = false;
        Directory.Delete(_world.StoreFolder(thread), recursive: true);
        ChangesSnapshot unreadable = await _world.ListAsync(thread, ChangesScope.WholeThread);

        (tooLarge.Empty, tooLarge.Files.Count, tooLarge.MoreFiles, tooLarge.MostListed).ShouldBe((ChangesEmpty.TooLargeToList, 0, 0, 0));
        unreadable.Empty.ShouldBe(ChangesEmpty.Unreadable);
    }

    [Theory]
    [InlineData(SnapshotCodes.StoreChanged, ChangesEmpty.Unreadable)]
    [InlineData(SnapshotCodes.TimedOut, ChangesEmpty.Unreadable)]
    [InlineData(SnapshotCodes.GitFailed, ChangesEmpty.Unreadable)]
    [InlineData(SnapshotCodes.GitChanged, ChangesEmpty.GitUnavailable)]
    [InlineData(SnapshotCodes.GitMissing, ChangesEmpty.GitUnavailable)]
    public async Task A_list_that_fails_says_why_by_its_code(string code, ChangesEmpty said)
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        _world.Git.FailNextList(code);

        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Empty.ShouldBe(said);

        // The failure was that call's: the gate was let go of, and the list is there when asked again.
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_list_asked_for_while_a_snapshot_is_being_taken_says_so_at_once_and_lists_when_it_can()
    {
        // Review R9: the list waits for the thread's gate, which a snapshot holds. Opening the panel then showed nothing
        // until the snapshot ended.
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        try
        {
            Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
            ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
            await _world.AttemptsAsync(thread, 2);
            Fixture.Provider.Enqueue(_world.Editing(folder =>
            {
                SnapshotWorld.Write(folder, "b.txt", "two\n");
                _world.Git.CaptureWaitsFor = hold.Task;
            }));
            await _world.SendAsync(thread, turn: 2);
            await _world.Git.CalledAsync("capture", 4).WaitAsync(Patience.Limit, Token);

            IAsyncEnumerator<ChangesBatch> batches = _world.Changes.ObserveAsync(thread, ChangesScope.ThisRound, stop.Token).GetAsyncEnumerator(stop.Token);
            (await batches.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token)).ShouldBeTrue();
            ChangesSnapshot first = batches.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ChangesReset>().Snapshot;
            hold.SetResult();
            List<ChangesSnapshot> later = [];
            while (later.Count == 0 || later[^1].Files.Count == 0 || later[^1].Files[0].Path != "b.txt")
            {
                (await batches.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token)).ShouldBeTrue();
                later.AddRange(batches.Current.Deltas.OfType<ChangesReset>().Select(reset => reset.Snapshot));
            }

            // Nothing is listed yet and nothing is said to be missing: a snapshot is being taken, which the panel says.
            (first.Empty, first.Files.Count, first.Recording, first.ThreadIsWorking).ShouldBe((ChangesEmpty.None, 0, RecordingState.Recording, false));

            // Then the round that was readable all along, and after the snapshot the new one.
            later[0].Files.Select(file => file.Path).ShouldBe(["a.txt"]);
            later[^1].Files.Select(file => file.Path).ShouldBe(["b.txt"]);
        }
        finally
        {
            hold.TrySetResult();
            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task The_list_is_sent_again_when_a_snapshot_is_written_and_recording_is_said_meanwhile()
    {
        await _world.StartAsync();
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TurnGate turn = new();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            SnapshotWorld.Write(folder, "a.txt", "one\n");
            _world.Git.CaptureWaitsFor = hold.Task;
        }).Wait(turn).Emit(new TurnCompleted()));
        ThreadId thread = await _world.BeginAsync(SnapshotWorld.Worktree);
        await turn.Reached;
        await _world.AttemptsAsync(thread, 1);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<ChangesBatch> batches = _world.Changes.ObserveAsync(thread, ChangesScope.ThisRound, stop.Token).GetAsyncEnumerator(stop.Token);

        // The thread's first snapshot can still be recorded as the list opens.
        ChangesSnapshot first = await SnapshotWorld.RecordedAsync(batches);
        turn.Release();
        (await batches.MoveNextAsync()).ShouldBeTrue();
        ChangesDelta recording = batches.Current.Deltas.ShouldHaveSingleItem();
        hold.SetResult();
        (await batches.MoveNextAsync()).ShouldBeTrue();
        ChangesSnapshot second = batches.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ChangesReset>().Snapshot;

        (first.Empty, first.ThreadIsWorking).ShouldBe((ChangesEmpty.NoRoundYet, true));
        recording.ShouldBe(new RecordingChanged(RecordingState.Recording, ThreadIsWorking: false));
        second.Files.Select(file => file.Path).ShouldBe(["a.txt"]);
        await stop.CancelAsync();
    }

    [Fact]
    public async Task Closing_a_file_kills_the_git_that_is_reading_it()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();
        _world.Git.PatchWaitsFor = new TaskCompletionSource().Task;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        IAsyncEnumerator<FileDiffBatch> batches = _world.Changes.ObserveFileAsync(thread, ChangesScope.ThisRound, file.Id, stop.Token).GetAsyncEnumerator(stop.Token);
        ValueTask<bool> next = batches.MoveNextAsync();
        await _world.Git.CalledAsync("patch").WaitAsync(Patience.Limit, Token);

        // Selecting another file, switching scope or closing the panel cancels the subscription (section 8.4, point 4).
        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(next.AsTask().WaitAsync(Patience.Limit, Token));
        await batches.DisposeAsync();

        _world.Git.PatchesCancelled.ShouldBe(1);

        // The gate was let go of: the thread's next snapshot is not held up.
        await _world.SendAsync(thread, turn: 2);
        await _world.AttemptsAsync(thread, 3);
    }

    [Fact]
    public async Task Nothing_but_taking_finished_batches_runs_on_the_readers_thread()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "a.txt", string.Concat(Enumerable.Range(1, 3000).Select(line => $"line {line}\n")))));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        await _world.ListAsync(thread, ChangesScope.ThisRound);
        int before = _world.Git.CallThreads.Count;
        using OwnThread reader = new();

        // As the panel's view model reads: every await comes back to the one thread, as the UI thread's do.
        (int lines, List<int> threads) = await reader.RunAsync(async () =>
        {
            List<int> seen = [Environment.CurrentManagedThreadId];
            int count = 0;
            ChangedFile? file = null;
            await foreach (ChangesBatch batch in _world.Changes.ObserveAsync(thread, ChangesScope.ThisRound, Token))
            {
                seen.Add(Environment.CurrentManagedThreadId);
                file = ((ChangesReset)batch.Deltas[0]).Snapshot.Files[0];
                break;
            }

            await foreach (FileDiffBatch batch in _world.Changes.ObserveFileAsync(thread, ChangesScope.ThisRound, file!.Id, Token))
            {
                seen.Add(Environment.CurrentManagedThreadId);
                count += batch.Deltas.OfType<DiffLinesAppended>().Sum(appended => appended.Lines.Count);
            }

            return (count, seen);
        });

        lines.ShouldBe(3001);
        threads.Distinct().ShouldBe([reader.ThreadId]);
        List<int> gitThreads = [.. _world.Git.CallThreads.Skip(before)];
        gitThreads.Count.ShouldBe(2);
        gitThreads.ShouldNotContain(reader.ThreadId);
    }

    /// <summary>One thread with a queue of work, as a UI thread is: what is awaited on it comes back to it.</summary>
    private sealed class OwnThread : IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = [];
        private readonly Thread _thread;

        public OwnThread()
        {
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new Context(_queue));
                foreach ((SendOrPostCallback work, object? state) in _queue.GetConsumingEnumerable())
                {
                    work(state);
                }
            })
            { IsBackground = true };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public Task<T> RunAsync<T>(Func<Task<T>> work)
        {
            TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add((
                async _ =>
                {
                    try
                    {
                        done.SetResult(await work());
                    }
                    catch (Exception failure)
                    {
                        done.SetException(failure);
                    }
                },
                null));
            return done.Task;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join();
            _queue.Dispose();
        }

        private sealed class Context(BlockingCollection<(SendOrPostCallback Work, object? State)> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
        }
    }
}
