using System.Runtime.Versioning;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Git.Tests;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0005, section 14.1: the slice's acceptance criteria end to end, with the engine, Saffron's real git and a real
/// repository together. Streams A, B and C were each tested alone (A with no engine, B against the fake git tool, C
/// against the fake service); these are the first tests in which a snapshot the engine asked for is one git made.
/// </summary>
[SupportedOSPlatform("linux")]
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class IntegratedChangesTests : IAsyncDisposable
{
    private readonly RealGitWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_worktree_turn_that_edits_adds_deletes_and_touches_an_ignored_file_shows_in_both_scopes()
    {
        _world.MakeRepository();
        IReadOnlyList<string> before = RepositoryState.Of(_world.Repository);
        await _world.StartAsync();
        IReadOnlyList<string> atTurnsEnd = [];
        string worktree = string.Empty;
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            worktree = folder;
            File.AppendAllText(Path.Combine(folder, "src", "a.txt"), "three\n");
            SnapshotWorld.Write(folder, "notes/new.txt", "made by the agent\n");
            File.Delete(Path.Combine(folder, "gone.txt"));
            SnapshotWorld.Write(folder, "build.log", "ignored by name\n");
            SnapshotWorld.Write(folder, "ignored/deep.txt", "ignored by folder\n");
            atTurnsEnd = RepositoryState.Of(folder);
        }));

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        // AC-1: a baseline before the turn and a snapshot after it, each a commit under the thread's ref in its own store.
        rows.Select(row => (row.N, row.Kind)).ShouldBe([(0, SnapshotKinds.Baseline), (1, SnapshotKinds.AfterTurn)]);
        Refs(thread).ShouldBe([$"refs/saffron/threads/{thread.Value}/0 {rows[0].CommitId}", $"refs/saffron/threads/{thread.Value}/1 {rows[1].CommitId}"]);
        rows[0].HeadCommit.ShouldBe(_world.PlainGit(_world.Repository, "rev-parse", "HEAD").Trim());
        _world.StoreGit(thread, "cat-file", "-p", rows[1].CommitId).ShouldContain("parent " + rows[0].CommitId);

        // Assumption 12: the row keeps the time to the millisecond, the commit to the second.
        _world.StoreGit(thread, "cat-file", "-p", rows[1].CommitId).ShouldContain($"committer Saffron <saffron@localhost> {rows[1].CreatedAt.ToUnixTimeSeconds()} +0000");

        // Section 7.3: the thread's folder, and the folder that holds every thread's, are the owner's alone (X2d-I5).
        File.GetUnixFileMode(_world.SnapshotFolder(thread)).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.GetUnixFileMode(Fixture.Paths.SnapshotRoot).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // AC-2: every snapshot has its event, with the number and the commit.
        List<SnapshotPayload> events = await _world.AttemptsAsync(thread, 2);
        events.Select(payload => (payload.Outcome, payload.N, payload.Commit)).ShouldBe([("written", 0, rows[0].CommitId), ("written", 1, rows[1].CommitId)]);

        // AC-3 and AC-4: edited, added though never added to git, deleted; the two ignored files are not there.
        foreach (ChangesScope scope in new[] { ChangesScope.ThisRound, ChangesScope.WholeThread })
        {
            ChangesSnapshot listed = await _world.ListAsync(thread, scope);
            listed.Empty.ShouldBe(ChangesEmpty.None);
            listed.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Deleted, "gone.txt"), (ChangeKind.Added, "notes/new.txt"), (ChangeKind.Modified, "src/a.txt")]);
            listed.SharedFolder.ShouldBeFalse();
            listed.Notes.ShouldBe(new ChangesNotes(null, false, false, 0, 0, 0));
        }

        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);
        (FileDiffHeader edited, List<DiffLine> editedLines, FileDiffCompleted editedEnd) = await FileAsync(thread, ChangesScope.ThisRound, round.Files[2].Id);
        (edited.Kind, edited.Change, edited.OldBytes, edited.NewBytes).ShouldBe((FileDiffKind.Text, ChangeKind.Modified, 8L, 14L));
        editedLines.Select(line => (line.Kind, line.Text)).ShouldBe([(DiffLineKind.Hunk, "@@ -1,2 +1,3 @@"), (DiffLineKind.Context, "one"), (DiffLineKind.Context, "two"), (DiffLineKind.Added, "three")]);
        editedEnd.ShouldBe(new FileDiffCompleted(4, 0, false, false));
        (FileDiffHeader deleted, List<DiffLine> deletedLines, _) = await FileAsync(thread, ChangesScope.ThisRound, round.Files[0].Id);
        (deleted.Kind, deleted.Change, deleted.NewBytes).ShouldBe((FileDiffKind.Text, ChangeKind.Deleted, null));
        deletedLines.Select(line => (line.Kind, line.Text)).ShouldBe([(DiffLineKind.Hunk, "@@ -1 +0,0 @@"), (DiffLineKind.Removed, "soon gone")]);
        (FileDiffHeader added, List<DiffLine> addedLines, _) = await FileAsync(thread, ChangesScope.ThisRound, round.Files[1].Id);
        (added.Kind, added.Change, added.OldBytes).ShouldBe((FileDiffKind.Text, ChangeKind.Added, null));
        addedLines.Select(line => (line.Kind, line.Text)).ShouldBe([(DiffLineKind.Hunk, "@@ -0,0 +1 @@"), (DiffLineKind.Added, "made by the agent")]);

        // A second turn: This round is that turn alone, Whole thread everything since the baseline. The folder did not
        // move between the turns, so no marker was written before it (assumption 3: an unmoved folder is the same tree).
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "hello\nfrom the second turn\n")));
        await _world.SendAsync(thread, turn: 2);
        rows = await _world.RowsAsync(thread, attempts: 3);
        rows.Select(row => (row.N, row.Kind)).ShouldBe([(0, SnapshotKinds.Baseline), (1, SnapshotKinds.AfterTurn), (2, SnapshotKinds.AfterTurn)]);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "README.md")]);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => file.Path).ShouldBe(["README.md", "gone.txt", "notes/new.txt", "src/a.txt"]);

        // AC-1: nothing of the user's repository changed but what git's own `worktree add` made for the thread (slice 2c):
        // every entry that was there is byte for byte, time for time, what it was, and nothing of a snapshot was added.
        IReadOnlyList<string> after = RepositoryState.Of(_world.Repository);
        Differences(before, after).Where(line => !IsWorktreeAddsOwn(line[2..])).ShouldBeEmpty();
        _world.PlainGit(_world.Repository, "for-each-ref", "--format=%(refname)").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ShouldAllBe(name => name.StartsWith("refs/heads/", StringComparison.Ordinal));
        _world.PlainGit(_world.Repository, "status", "--porcelain").ShouldBeEmpty();

        // And the worktree's files are as the agent left them: a snapshot wrote none of them.
        string[] secondTurn = ["README.md"];
        bool SecondTurns(string line) => secondTurn.Any(name => line.StartsWith(Path.Combine(worktree, name) + " | ", StringComparison.Ordinal));
        Differences(atTurnsEnd.Where(line => !SecondTurns(line)), RepositoryState.Of(worktree).Where(line => !SecondTurns(line))).ShouldBeEmpty();

        // AC-2: after a restart the rows, the store and both lists are still there.
        await Fixture.RestartAsync();
        (await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token)).Select(row => row.CommitId).ShouldBe(rows.Select(row => row.CommitId));
        Refs(thread).Count.ShouldBe(3);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => file.Path).ShouldBe(["README.md", "gone.txt", "notes/new.txt", "src/a.txt"]);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["README.md"]);
    }

    [Fact]
    public async Task In_my_checkout_the_users_own_uncommitted_and_untracked_work_is_not_the_threads_change()
    {
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, "src", "a.txt"), "one\ntwo\nmine, not committed\n");
        File.WriteAllText(Path.Combine(_world.Repository, "user.txt"), "mine, never added\n");
        File.WriteAllText(Path.Combine(_world.Repository, "build.log"), "ignored\n");
        _world.PlainGit(_world.Repository, "add", "src/a.txt");

        // The user's own status first: it may write their index, and what is compared is what Saffron did after it.
        string statusBefore = _world.PlainGit(_world.Repository, "status", "--porcelain");
        IReadOnlyList<string> before = RepositoryState.Of(_world.Repository);
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "README.md"), "hello\nfrom the agent\n");
            File.WriteAllText(Path.Combine(folder, "agent.txt"), "the agent's own\n");
        }));

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        // AC-4: only what changed since the thread began, in both scopes; the panel is told the folder is shared.
        foreach (ChangesScope scope in new[] { ChangesScope.ThisRound, ChangesScope.WholeThread })
        {
            ChangesSnapshot listed = await _world.ListAsync(thread, scope);
            listed.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "README.md"), (ChangeKind.Added, "agent.txt")]);
            listed.SharedFolder.ShouldBeTrue();
        }

        // The baseline is what makes it so: it holds the user's uncommitted and untracked files as they stood, and not the
        // ignored one (section 5; R-043).
        _world.StoreGit(thread, "show", rows[0].CommitId + ":src/a.txt").ShouldBe("one\ntwo\nmine, not committed\n");
        _world.StoreGit(thread, "ls-tree", "-r", "--name-only", rows[0].CommitId).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ShouldBe([".gitignore", "README.md", "gone.txt", "src/a.txt", "user.txt"]);

        // The user edits a file by hand between the turns: it is kept out of This round by a marker, and Whole thread says so.
        File.WriteAllText(Path.Combine(_world.Repository, "user.txt"), "mine, edited between the turns\n");
        Fixture.Provider.Enqueue(_world.Editing(folder => File.AppendAllText(Path.Combine(folder, "agent.txt"), "a second line\n")));
        await _world.SendAsync(thread, turn: 2);
        rows = await _world.RowsAsync(thread, attempts: 4);
        rows.Select(row => row.Kind).ShouldBe([SnapshotKinds.Baseline, SnapshotKinds.AfterTurn, SnapshotKinds.BeforeTurn, SnapshotKinds.AfterTurn]);
        ChangesSnapshot round = await _world.ListAsync(thread, ChangesScope.ThisRound);
        round.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "agent.txt")]);
        round.Notes.OutsideChanges.ShouldBeFalse();
        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);
        whole.Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "README.md"), (ChangeKind.Added, "agent.txt"), (ChangeKind.Modified, "user.txt")]);
        whole.Notes.OutsideChanges.ShouldBeTrue();

        // AC-1, for the user's own checkout: its git folder, the index among it, and every file the agent and the user did
        // not write are byte for byte, time for time, what they were before the thread; object times left out (Z2d-6).
        string[] written = ["README.md", "agent.txt", "user.txt"];
        bool Written(string line) => written.Any(name => line.StartsWith(Path.Combine(_world.Repository, name) + " | ", StringComparison.Ordinal));
        Differences(before.Where(line => !Written(line)), RepositoryState.Of(_world.Repository).Where(line => !Written(line))).ShouldBeEmpty();
        before.ShouldContain(line => line.StartsWith(Path.Combine(_world.Repository, ".git", "index") + " | modified ", StringComparison.Ordinal));
        _world.PlainGit(_world.Repository, "for-each-ref", "--format=%(refname)").Trim().ShouldBe("refs/heads/main");
        statusBefore.ShouldBe("M  src/a.txt\n?? user.txt\n");
        _world.PlainGit(_world.Repository, "status", "--porcelain").ShouldBe(" M README.md\nM  src/a.txt\n?? agent.txt\n?? user.txt\n");
    }

    [Fact]
    public async Task A_hostile_configuration_and_tree_run_nothing_through_the_engine()
    {
        // AC-5, stream A's plants (HostileRepositoryTests) met by the engine's own calls: the repository's config and hooks,
        // the user's global config, and the tree's attributes.
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, ".gitattributes"), "* filter=evil diff=evil\n*.txt text eol=crlf\n");
        _world.Commit("attributes");
        string hooks = Path.Combine(_world.Repository, ".git", "hooks");
        Directory.CreateDirectory(hooks);
        _world.MarkerScript("repo-post-index-change", Path.Combine(hooks, "post-index-change"));
        _world.MarkerScript("repo-reference-transaction", Path.Combine(hooks, "reference-transaction"));
        _world.MarkerScript("repo-post-checkout", Path.Combine(hooks, "post-checkout"));
        File.WriteAllText(Path.Combine(_world.Repository, ".git", "info", "attributes"), "* filter=evil diff=evil\n");
        _world.PlainGit(_world.Repository, "config", "core.fsmonitor", _world.MarkerScript("repo-fsmonitor"));
        File.WriteAllText(
            Path.Combine(_world.Home, ".gitconfig"),
            "[filter \"evil\"]\n\tclean = " + _world.MarkerScript("filter-clean") + "\n\tsmudge = " + _world.MarkerScript("filter-smudge") + "\n\trequired = true\n"
            + "[diff]\n\texternal = " + _world.MarkerScript("diff-external") + "\n"
            + "[diff \"evil\"]\n\ttextconv = " + _world.MarkerScript("diff-textconv") + "\n"
            + "[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = " + _world.MarkerScript("gpg") + "\n"
            + "[user]\n\tsigningkey = ABCDEF\n");
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
        await _world.StartAsync();

        // A My checkout thread, then a worktree thread: two turns each, both lists, every file opened.
        foreach (Placement placement in new[] { SnapshotWorld.Checkout, SnapshotWorld.Worktree })
        {
            Fixture.Provider.Enqueue(_world.Editing(folder =>
            {
                File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\r\ntwo\nchanged by the agent\n");
                File.WriteAllText(Path.Combine(folder, "added.bin"), "new\n");
                File.Delete(Path.Combine(folder, "gone.txt"));
            }));
            ThreadId thread = await _world.RunAsync(placement);
            Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "added.bin"), "new again\n")));
            await _world.SendAsync(thread, turn: 2);
            IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);
            foreach (ChangesScope scope in new[] { ChangesScope.ThisRound, ChangesScope.WholeThread })
            {
                ChangesSnapshot listed = await _world.ListAsync(thread, scope);
                listed.Empty.ShouldBe(ChangesEmpty.None);
                foreach (ChangedFile file in listed.Files)
                {
                    (await FileAsync(thread, scope, file.Id)).Header.Kind.ShouldBe(FileDiffKind.Text);
                }
            }

            // Byte for byte, whatever the attributes say (O-3): the carriage return is in the snapshot.
            _world.StoreGit(thread, "cat-file", "blob", rows[1].CommitId + ":src/a.txt").ShouldBe("one\r\ntwo\nchanged by the agent\n");
            _world.StoreGit(thread, "cat-file", "-p", rows[1].CommitId).ShouldNotContain("gpgsig");

            // Nothing ran for My checkout. For the worktree one program did, and it is not a snapshot's or a diff's: slice
            // 2c's `worktree add` checks the files out, and ADR 0028 leaves the user's own global filter drivers in place for
            // that (Git LFS). A snapshot checks nothing out, so a smudge filter is not one it could run; the clean filter,
            // which it could, did not.
            Left().ShouldBe(placement.Kind == WorkspaceKind.Checkout ? [] : ["filter-smudge"]);
        }

        File.Delete(Path.Combine(_world.Markers, "filter-smudge"));

        // Positive controls: the same plants fire for the user's own git in the same repository with the same home.
        _world.PlainGit(_world.Repository, "add", "-A");
        Left().ShouldBe(["filter-clean", "repo-fsmonitor", "repo-post-index-change"], ignoreOrder: true);
        _world.TryPlainGit(_world.Repository, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "control");
        Left().ShouldContain("gpg");
        _world.PlainGit(_world.Repository, "update-ref", "refs/heads/control", "HEAD");
        Left().ShouldContain("repo-reference-transaction");
        File.WriteAllText(Path.Combine(_world.Repository, "README.md"), "changed for the control\n");
        _world.TryPlainGit(_world.Repository, "diff", "--ext-diff", "--textconv");
        Left().ShouldContain("diff-external");
        _world.TryPlainGit(_world.Repository, "diff", "--no-ext-diff", "--textconv");
        Left().ShouldContain("diff-textconv");

        List<string> Left() => [.. Directory.GetFiles(_world.Markers).Select(file => Path.GetFileName(file)!)];
    }

    [Fact]
    public async Task A_binary_file_a_large_file_a_long_diff_and_a_long_list_are_each_bounded_through_the_service()
    {
        // AC-6 with the design's own numbers (section 8.3), and the capture's counts (section 3.4, step 6).
        const int Files = 2_050;
        const int Lines = 25_000;
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.WriteAllBytes(Path.Combine(folder, "a-binary.bin"), [1, 2, 0, 3, 4]);
            File.WriteAllText(Path.Combine(folder, "a-large.txt"), string.Concat(Enumerable.Repeat("0123456789abcdef0123456789abcde\n", 40_000)));
            File.WriteAllLines(Path.Combine(folder, "a-long.txt"), Enumerable.Range(1, Lines).Select(number => $"line {number}"));
            for (int index = 0; index < Files; index++)
            {
                SnapshotWorld.Write(folder, $"many/f{index:0000}.txt", "x\n");
            }

            // Over the snapshot's own bound of 50 MiB (a sparse file: no data is written), and a repository of the agent's making.
            using (FileStream huge = new(Path.Combine(folder, "z-huge.dat"), FileMode.CreateNew))
            {
                huge.SetLength((50L << 20) + 1);
            }

            _world.PlainGit(folder, "init", "-q", "nested");
            SnapshotWorld.Write(folder, "nested/inside.txt", "never opened\n");
        }));

        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        rows[1].Skips.ShouldBe(new SnapshotSkips(TooLarge: 1, Nested: 1, Other: 0));
        ChangesSnapshot listed = await _world.ListAsync(thread, ChangesScope.ThisRound);
        listed.Files.Count.ShouldBe(2_000);
        listed.MoreFiles.ShouldBe(Files + 3 - 2_000);
        (listed.Notes.SkippedLarge, listed.Notes.SkippedNested, listed.Notes.SkippedOther).ShouldBe((1, 1, 0));
        listed.Files.Take(4).Select(file => file.Path).ShouldBe(["a-binary.bin", "a-large.txt", "a-long.txt", "many/f0000.txt"]);
        listed.Files.ShouldNotContain(file => file.Path.StartsWith("nested", StringComparison.Ordinal) || file.Path.StartsWith("z-huge", StringComparison.Ordinal));

        (FileDiffHeader binary, List<DiffLine> binaryLines, FileDiffCompleted binaryEnd) = await FileAsync(thread, ChangesScope.ThisRound, listed.Files[0].Id);
        (binary.Kind, binary.OldBytes, binary.NewBytes).ShouldBe((FileDiffKind.Binary, null, 5L));
        binaryLines.ShouldBeEmpty();
        binaryEnd.ShouldBe(new FileDiffCompleted(0, 0, false, false));

        (FileDiffHeader large, List<DiffLine> largeLines, _) = await FileAsync(thread, ChangesScope.ThisRound, listed.Files[1].Id);
        (large.Kind, large.NewBytes).ShouldBe((FileDiffKind.TooLarge, 40_000L * 32));
        largeLines.ShouldBeEmpty();

        List<FileDiffBatch> batches = await _world.OpenAsync(thread, ChangesScope.ThisRound, listed.Files[2].Id);
        List<int> sizes = [.. batches.SelectMany(batch => batch.Deltas).OfType<DiffLinesAppended>().Select(appended => appended.Lines.Count)];
        sizes.ShouldBe([500, 2_000, 2_000, 2_000, 2_000, 2_000, 2_000, 2_000, 2_000, 2_000, 1_500]);

        // 20,000 lines are shown, the hunk's own line among them; the count of the rest is exact.
        batches[^1].Deltas[^1].ShouldBe(new FileDiffCompleted(20_000, Lines + 1 - 20_000, false, false));
        List<DiffLine> shown = [.. batches.SelectMany(batch => batch.Deltas).OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines)];
        (shown[0].Kind, shown[1].Text, shown[^1].Text, shown[^1].NewNumber).ShouldBe((DiffLineKind.Hunk, "line 1", "line 19999", 19_999));
    }

    [Fact]
    public async Task What_git_says_of_a_mode_a_link_an_empty_file_a_missing_newline_and_line_endings_reaches_the_panel()
    {
        // Stream B's assumptions 7, 8 and 9 about the real tool, read through the service.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "script.sh"), "#!/bin/sh\n");
            File.WriteAllText(Path.Combine(folder, "endings.txt"), "one\r\ntwo\r\n");
            File.WriteAllText(Path.Combine(folder, "tail.txt"), "no newline at the end");
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.SetUnixFileMode(Path.Combine(folder, "script.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.WriteAllText(Path.Combine(folder, "endings.txt"), "one\ntwo\n");
            File.WriteAllText(Path.Combine(folder, "empty.txt"), string.Empty);
            File.CreateSymbolicLink(Path.Combine(folder, "link"), "README.md");
            File.WriteAllText(Path.Combine(folder, "tail.txt"), "no newline at the end, still");
        }));
        await _world.SendAsync(thread, turn: 2);
        await _world.RowsAsync(thread, attempts: 3);

        ChangesSnapshot listed = await _world.ListAsync(thread, ChangesScope.ThisRound);
        listed.Files.Select(file => (file.Kind, file.Path)).ShouldBe(
        [
            (ChangeKind.Added, "empty.txt"), (ChangeKind.Modified, "endings.txt"), (ChangeKind.Added, "link"), (ChangeKind.Modified, "script.sh"), (ChangeKind.Modified, "tail.txt"),
        ]);
        Dictionary<string, (FileDiffHeader Header, List<DiffLine> Lines, FileDiffCompleted End)> files = [];
        foreach (ChangedFile file in listed.Files)
        {
            files[file.Path] = await FileAsync(thread, ChangesScope.ThisRound, file.Id);
        }

        // An empty added file: git prints no hunk, the tool answers no line, the service says Empty.
        (files["empty.txt"].Header.Kind, files["empty.txt"].Header.NewBytes, files["empty.txt"].Lines.Count).ShouldBe((FileDiffKind.Empty, 0L, 0));

        // A change of mode alone, decided from the list's entry with the modes as git prints them.
        (files["script.sh"].Header.Kind, files["script.sh"].Header.OldMode, files["script.sh"].Header.NewMode, files["script.sh"].Lines.Count)
            .ShouldBe((FileDiffKind.ModeOnly, "100644", "100755", 0));

        // A link is said with where it now points, and no line is sent (DQ-68).
        (files["link"].Header.Kind, files["link"].Header.IsLink, files["link"].Header.NewMode, files["link"].Header.LinkTarget).ShouldBe((FileDiffKind.Link, true, "120000", "README.md"));
        files["link"].Lines.ShouldBeEmpty();

        // No final newline on either side: a note after each.
        files["tail.txt"].Lines.Select(line => (line.Kind, line.Text)).ShouldBe(
        [
            (DiffLineKind.Hunk, "@@ -1 +1 @@"), (DiffLineKind.Removed, "no newline at the end"), (DiffLineKind.Note, "No newline at end of file"),
            (DiffLineKind.Added, "no newline at the end, still"), (DiffLineKind.Note, "No newline at end of file"),
        ]);
        files["tail.txt"].End.ShouldBe(new FileDiffCompleted(5, 0, false, false));

        // Line endings alone: the carriage returns git kept are dropped from what is drawn, and the flag says why the lines look equal.
        files["endings.txt"].Lines.Select(line => (line.Kind, line.Text)).ShouldBe(
            [(DiffLineKind.Hunk, "@@ -1,2 +1,2 @@"), (DiffLineKind.Removed, "one"), (DiffLineKind.Removed, "two"), (DiffLineKind.Added, "one"), (DiffLineKind.Added, "two")]);
        files["endings.txt"].End.LineEndingsOnly.ShouldBeTrue();
    }

    [Fact]
    public async Task A_rename_a_tab_a_hidden_character_and_the_round_reach_the_panel()
    {
        // DQ-65, DQ-69, DQ-74 and DQ-82 with the real tool: an R with both paths, the later hunk's first new line, tabs of
        // four, a code point the panel marks, and the round shown.
        _world.MakeRepository();
        await _world.StartAsync();
        string[] lines = [.. Enumerable.Range(1, 30).Select(number => "line " + number)];
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "src/registry.ts", string.Join('\n', lines) + "\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.RowsAsync(thread, attempts: 2);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Round.ShouldBe(1);
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            File.Delete(Path.Combine(folder, "src", "registry.ts"));
            string[] edited = [.. lines];
            edited[1] = "\tline 2\u202E";
            edited[27] = "line twenty-eight";
            SnapshotWorld.Write(folder, "src/provider-registry.ts", string.Join('\n', edited) + "\n");
        }));
        await _world.SendAsync(thread, turn: 2);
        await _world.RowsAsync(thread, attempts: 3);

        ChangesSnapshot listed = await _world.ListAsync(thread, ChangesScope.ThisRound);
        listed.Round.ShouldBe(2);
        listed.Files.Select(file => (file.Kind, file.OldPath, file.Path)).ShouldBe([(ChangeKind.Renamed, "src/registry.ts", "src/provider-registry.ts")]);
        (FileDiffHeader header, List<DiffLine> shown, _) = await FileAsync(thread, ChangesScope.ThisRound, listed.Files[0].Id);
        (header.Kind, header.Change).ShouldBe((FileDiffKind.Text, ChangeKind.Renamed));
        shown.Where(line => line.Kind == DiffLineKind.Hunk).Select(line => line.NewNumber).ShouldBe([1, 25]);
        DiffLine tabbed = shown.Single(line => line.Kind == DiffLineKind.Added && line.Text.Contains("line 2", StringComparison.Ordinal));
        tabbed.Text.ShouldBe("    line 2\uFFFD");
        tabbed.Hidden.ShouldNotBeNull().ShouldBe([new HiddenCharacter(10, 0x202E)]);
        shown.Where(line => line.Kind != DiffLineKind.Hunk && line.Hidden is not null).ShouldBe([tabbed]);
    }

    [Theory]
    [InlineData(WorkspaceRemoval.Keep)]
    [InlineData(WorkspaceRemoval.Remove)]
    public async Task Deleting_a_thread_removes_its_real_store_whether_the_worktree_is_kept_or_removed(WorkspaceRemoval removal)
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "agent.txt"), "content only a snapshot holds\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);
        string worktree = _world.WorkingDirectory(thread);
        string blob = _world.StoreGit(thread, "rev-parse", rows[1].CommitId + ":agent.txt").Trim();
        Directory.Exists(_world.Store(thread)).ShouldBeTrue();
        File.Exists(Path.Combine(_world.SnapshotFolder(thread), "index")).ShouldBeTrue();

        await _world.Threads.DeleteAsync(thread, removal, Token);

        // AC-8: the refs, the objects and the private index were one folder, and it has gone; the rows went with the thread.
        Directory.Exists(_world.SnapshotFolder(thread)).ShouldBeFalse();
        Directory.GetFileSystemEntries(Fixture.Paths.SnapshotRoot).ShouldBeEmpty();
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
        Directory.Exists(worktree).ShouldBe(removal == WorkspaceRemoval.Keep);

        // And nothing of a snapshot was ever in the user's repository: no ref of Saffron's, and not the object.
        _world.PlainGit(_world.Repository, "for-each-ref", "--format=%(refname)").ShouldNotContain("refs/saffron/threads");
        _world.TryPlainGit(_world.Repository, "cat-file", "-e", blob).Exit.ShouldNotBe(0);
    }

    [Fact]
    public async Task A_scratchpad_thread_and_a_folder_that_is_not_a_repository_record_nothing_with_real_git()
    {
        string plain = Path.Combine(_world.Root, "projects", "plain-folder");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "notes.txt"), "not in a repository\n");
        await _world.StartAsync(plain);
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "notes.txt"), "changed\n")));

        ThreadId scratchpad = await Fixture.RunThreadAsync();
        ThreadId folder = await _world.RunAsync(SnapshotWorld.Checkout);
        await _world.SendAsync(folder, turn: 2);
        await Fixture.RestartAsync();

        // AC-9: no store, no row, no event, before a turn, after one or at start; and the panel says why.
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'snapshot'").ShouldBe(["0"]);
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
        Directory.Exists(Fixture.Paths.SnapshotRoot).ShouldBeFalse();
        Directory.Exists(Path.Combine(plain, ".git")).ShouldBeFalse();
        (await _world.ListAsync(scratchpad, ChangesScope.ThisRound)).Empty.ShouldBe(ChangesEmpty.Scratchpad);
        (await _world.ListAsync(folder, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.NotARepository);
    }

    [Fact]
    public async Task What_the_runtime_left_in_the_folder_of_a_turn_cut_short_is_tidied_before_the_real_capture()
    {
        // Section 6.2: stream B could only see that the tidy-up was asked for before the fake's capture. Here the capture
        // is git's: were the order wrong, the placeholders would be in the snapshot and in the list.
        _world.MakeRepository();
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.RowsAsync(thread, attempts: 2);
        string worktree = _world.WorkingDirectory(thread);
        string[] placeholders = [".env", "package.json", ".claude/settings.json"];
        Saffron.Engine.Testing.TurnGate cut = new();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            // The runtime makes its placeholders as it starts, the agent edits, and the app is killed before the turn ends.
            foreach (string name in placeholders)
            {
                SnapshotWorld.Write(folder, name, string.Empty);
            }

            File.AppendAllText(Path.Combine(folder, "README.md"), "written before the app was killed\n");
        }).Wait(cut));
        (await _world.Threads.SendAsync(thread, "More", Token)).ShouldBe(SendBlock.None);
        await cut.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await _world.AttemptsAsync(thread, 2);
        Fixture.Provider.OnTidy = data =>
        {
            // The adapter's part, stood in for: it removes what its runtime left (its own tests hold the real one).
            data.WorkingDirectory.ShouldBe(worktree);
            foreach (string name in placeholders)
            {
                File.Delete(Path.Combine(data.WorkingDirectory, name));
            }

            Directory.Delete(Path.Combine(data.WorkingDirectory, ".claude"));
        };

        await Fixture.StartAfterAKillAsync();
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);

        Fixture.Provider.Tidied.ShouldHaveSingleItem().ThreadKey.ShouldBe(thread.Value);
        rows[2].Kind.ShouldBe(SnapshotKinds.AfterTurn);
        _world.StoreGit(thread, "ls-tree", "-r", "--name-only", rows[2].CommitId).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ShouldBe([".gitignore", "README.md", "gone.txt", "src/a.txt"]);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "README.md")]);
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "README.md")]);
    }

    [Theory]
    [InlineData(WorkspaceKind.Worktree)]
    [InlineData(WorkspaceKind.Checkout)]
    public async Task A_project_opened_at_a_folder_under_the_repositorys_top_records_only_that_folder(WorkspaceKind kind)
    {
        // O-6: the engine's scope for the thread and git's reading of it as a literal pathspec, together.
        _world.MakeRepository();
        await _world.StartAsync(Path.Combine(_world.Repository, "src"));
        string top = string.Empty;
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            // The agent's folder is src; a file beside it changes too (the user's hand, or another thread's).
            Path.GetFileName(folder).ShouldBe("src");
            top = Path.GetDirectoryName(folder)!;
            File.WriteAllText(Path.Combine(folder, "a.txt"), "one\ntwo\nthree\n");
            File.WriteAllText(Path.Combine(folder, "new.txt"), "new\n");
            File.WriteAllText(Path.Combine(top, "README.md"), "changed outside the working folder\n");
            File.WriteAllText(Path.Combine(top, "outside.txt"), "made outside the working folder\n");
        }));

        ThreadId thread = await _world.RunAsync(new Placement(kind, kind == WorkspaceKind.Worktree ? "main" : null));
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Files.Select(file => (file.Kind, file.Path)).ShouldBe([(ChangeKind.Modified, "src/a.txt"), (ChangeKind.Added, "src/new.txt")]);
        string[] tree = _world.StoreGit(thread, "ls-tree", "-r", "--name-only", rows[1].CommitId).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        tree.ShouldContain("src/new.txt");
        tree.ShouldNotContain("outside.txt");
        _world.StoreGit(thread, "show", rows[1].CommitId + ":README.md").ShouldBe("hello\n");
    }

    [Fact]
    public async Task A_ref_left_without_its_row_is_pruned_by_real_git_and_its_number_used_again()
    {
        // Assumption 5: git's own words for a ref that is there are read as `ref_exists`; the engine prunes and writes again.
        _world.MakeRepository();
        await _world.StartAsync();
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 2);

        // What a crash between the ref and its row leaves: number 2 is taken, and so is 7, and neither has a row.
        _world.StoreGit(thread, "update-ref", $"refs/saffron/threads/{thread.Value}/2", rows[0].CommitId);
        _world.StoreGit(thread, "update-ref", $"refs/saffron/threads/{thread.Value}/7", rows[1].CommitId);
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "second turn\n")));
        await _world.SendAsync(thread, turn: 2);
        rows = await _world.RowsAsync(thread, attempts: 3);

        rows.Select(row => row.N).ShouldBe([0, 1, 2]);
        rows[2].CommitId.ShouldNotBe(rows[0].CommitId);
        Refs(thread).ShouldBe(rows.Select(row => $"refs/saffron/threads/{thread.Value}/{row.N} {row.CommitId}"));
        (await _world.AttemptsAsync(thread, 3)).ShouldAllBe(attempt => attempt.Outcome == "written");
    }

    [Fact]
    public async Task A_snapshot_whose_commit_has_gone_can_no_longer_be_read_and_the_other_rounds_still_can()
    {
        // Assumption 6: a commit the store no longer has is `git_failed` from the list and from a file, never a crash.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "README.md"), "first turn\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "second turn\n")));
        await _world.SendAsync(thread, turn: 2);
        IReadOnlyList<SnapshotRecord> rows = await _world.RowsAsync(thread, attempts: 3);
        ChangesSnapshot whole = await _world.ListAsync(thread, ChangesScope.WholeThread);
        whole.Files.Select(file => file.Path).ShouldBe(["README.md", "src/a.txt"]);

        // The baseline's commit is lost from the store (a disk fault, a hand in the data folder).
        string baseline = Path.Combine(_world.Store(thread), "objects", rows[0].CommitId[..2], rows[0].CommitId[2..]);
        File.Exists(baseline).ShouldBeTrue();
        File.SetUnixFileMode(baseline, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Delete(baseline);

        // A file of the list made before it went opens as one that cannot be read; a new list says so for the whole scope.
        (await FileAsync(thread, ChangesScope.WholeThread, whole.Files[0].Id)).Header.Kind.ShouldBe(FileDiffKind.Unreadable);
        await Fixture.RestartAsync();
        (await _world.ListAsync(thread, ChangesScope.WholeThread)).Empty.ShouldBe(ChangesEmpty.Unreadable);
        (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.Select(file => file.Path).ShouldBe(["src/a.txt"]);

        // And the thread still records.
        Fixture.Provider.Enqueue(_world.Editing(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "third turn\n")));
        await _world.SendAsync(thread, turn: 3);
        (await _world.AttemptsAsync(thread, 4))[3].Outcome.ShouldBe("written");
    }

    /// <summary>
    /// What <c>git worktree add</c> itself writes in the user's repository for a New worktree thread (feature 0004): the
    /// branch, its reflog, the administrative folder, and the folders that hold them. Nothing of a snapshot is among them.
    /// </summary>
    private bool IsWorktreeAddsOwn(string line)
    {
        string git = Path.Combine(_world.Repository, ".git") + Path.DirectorySeparatorChar;
        string[] own = ["worktrees", "refs/heads/saffron", "logs/refs/heads/saffron"];
        string[] foldersThatGainAnEntry = [".git | modified", ".git/refs/heads | modified", ".git/logs/refs/heads | modified", ".git/logs/refs | modified", ".git/logs | modified"];
        return own.Any(path => line.StartsWith(git + path, StringComparison.Ordinal))
            || foldersThatGainAnEntry.Any(folder => line.StartsWith(Path.Combine(_world.Repository, folder), StringComparison.Ordinal));
    }

    /// <summary>The lines only one state has, each marked with the side it is on: short enough to read when a test fails.</summary>
    private static List<string> Differences(IEnumerable<string> before, IEnumerable<string> after)
    {
        HashSet<string> was = [.. before];
        HashSet<string> now = [.. after];
        return [.. was.Except(now).Select(line => "- " + line), .. now.Except(was).Select(line => "+ " + line)];
    }

    private List<string> Refs(ThreadId thread) =>
        [.. _world.StoreGit(thread, "for-each-ref", "--format=%(refname) %(objectname)").Split('\n', StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>A file's whole stream: its header, its lines and its counts.</summary>
    private async Task<(FileDiffHeader Header, List<DiffLine> Lines, FileDiffCompleted End)> FileAsync(ThreadId thread, ChangesScope scope, string fileId)
    {
        List<FileDiffDelta> deltas = [.. (await _world.OpenAsync(thread, scope, fileId)).SelectMany(batch => batch.Deltas)];
        FileDiffHeader header = deltas[0].ShouldBeOfType<FileDiffOpened>().Header;
        FileDiffCompleted end = deltas[^1].ShouldBeOfType<FileDiffCompleted>();
        return (header, [.. deltas.OfType<DiffLinesAppended>().SelectMany(appended => appended.Lines)], end);
    }
}
