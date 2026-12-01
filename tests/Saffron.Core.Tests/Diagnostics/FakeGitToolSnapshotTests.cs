using System.Text;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>
/// The in-memory snapshots and diffs the engine tests of feature 0005 stand on (section 9.3): a capture is of real files in
/// a folder the test owns, and the fake fails with the fixed codes the engine relies on.
/// </summary>
public sealed class FakeGitToolSnapshotTests : IDisposable
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    private static readonly DiffLimits Limits = new(MostBlobBytes: 1024, MostLines: 20, MostOutputBytes: 1 << 20);

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-fake-git-").FullName;
    private readonly FakeGitTool _git = new();
    private readonly SnapshotPlace _place;

    public FakeGitToolSnapshotTests()
    {
        string store = Path.Combine(_root, "data", "snapshots", "t1");
        _place = new SnapshotPlace("t1", Path.Combine(store, "store.git"), Path.Combine(store, "index"), Path.Combine(_root, "work"), "/r/.git", "/r/.git", string.Empty);
        Directory.CreateDirectory(_place.WorkTree);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task The_same_files_give_the_same_tree_and_a_changed_file_another()
    {
        Write("a.txt", "one\n");

        TreeCapture first = await _git.CaptureTreeAsync(_place, Token);
        TreeCapture again = await _git.CaptureTreeAsync(_place, Token);
        Write("a.txt", "two\n");
        TreeCapture changed = await _git.CaptureTreeAsync(_place, Token);

        again.Tree.ShouldBe(first.Tree);
        changed.Tree.ShouldNotBe(first.Tree);
        first.Tree.Length.ShouldBe(40);
    }

    [Fact]
    public async Task The_first_capture_makes_the_store_folder_and_the_store_is_new_until_a_snapshot_is_written_into_it()
    {
        TreeCapture first = await _git.CaptureTreeAsync(_place, Token);
        TreeCapture second = await _git.CaptureTreeAsync(_place, Token);
        await _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.Baseline, second.Tree, parent: null, DateTimeOffset.UnixEpoch, Token);
        TreeCapture third = await _git.CaptureTreeAsync(_place, Token);

        // As the real tool (X2d-I4): the capture that made the store may never have had its snapshot written.
        Directory.Exists(_place.StoreDirectory).ShouldBeTrue();
        (first.StoreMade, first.Seed).ShouldBe((true, SnapshotSeeds.CheckoutIndex));
        (second.StoreMade, second.Seed).ShouldBe((true, SnapshotSeeds.Kept));
        (third.StoreMade, third.Seed).ShouldBe((false, SnapshotSeeds.Kept));
        _git.Calls.ShouldBe(["capture", "capture", "snapshot", "capture"]);
    }

    [Fact]
    public async Task A_parent_the_store_does_not_have_is_refused_as_git_refuses_it()
    {
        TreeCapture capture = await _git.CaptureTreeAsync(_place, Token);

        (await Should.ThrowAsync<GitOperationException>(() => _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.AfterTurn, capture.Tree, new string('a', 40), DateTimeOffset.UnixEpoch, Token)))
            .Code.ShouldBe(SnapshotCodes.GitFailed);
    }

    [Fact]
    public async Task A_capture_covers_the_scope_only_and_never_reads_a_git_folder()
    {
        Write("app/a.txt", "one\n");
        Write("other/b.txt", "two\n");
        Write("app/.git/config", "not read\n");
        SnapshotPlace scoped = _place with { Scope = "app" };

        string commit = await SnapshotAsync(scoped, 0);
        Write("other/b.txt", "changed\n");
        Write("app/.git/config", "changed\n");
        Write("app/c.txt", "three\n");
        ChangeList changes = await _git.ListChangesAsync(scoped, commit, await SnapshotAsync(scoped, 1, commit), 10, Token);

        changes.Entries.Select(PathOf).ShouldBe(["app/c.txt"]);
    }

    [Fact]
    public async Task The_next_capture_fails_once_with_the_code_it_was_given()
    {
        _git.FailNextCapture(SnapshotCodes.TreeChanging);

        (await Should.ThrowAsync<GitOperationException>(() => _git.CaptureTreeAsync(_place, Token))).Code.ShouldBe(SnapshotCodes.TreeChanging);
        (await _git.CaptureTreeAsync(_place, Token)).Tree.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_capture_of_a_work_tree_that_is_gone_fails_with_workspace_missing()
    {
        Directory.Delete(_place.WorkTree);

        (await Should.ThrowAsync<GitOperationException>(() => _git.CaptureTreeAsync(_place, Token))).Code.ShouldBe(SnapshotCodes.WorkspaceMissing);
    }

    [Fact]
    public async Task Without_git_every_snapshot_call_fails_with_git_missing()
    {
        _git.Available = false;

        (await Should.ThrowAsync<GitOperationException>(() => _git.CaptureTreeAsync(_place, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.Baseline, "t", null, At, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => _git.ListChangesAsync(_place, "a", "b", 10, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
    }

    [Fact]
    public async Task A_capture_that_is_waiting_ends_when_it_is_cancelled()
    {
        TaskCompletionSource never = new();
        _git.CaptureWaitsFor = never.Task;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<TreeCapture> capture = _git.CaptureTreeAsync(_place, stop.Token);
        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => capture);
    }

    [Fact]
    public async Task The_same_tree_parent_number_kind_and_time_give_the_same_commit()
    {
        Write("a.txt", "one\n");
        TreeCapture capture = await _git.CaptureTreeAsync(_place, Token);
        SnapshotPlace elsewhere = _place with { StoreDirectory = Path.Combine(_root, "data", "snapshots", "t2", "store.git") };
        await _git.CaptureTreeAsync(elsewhere, Token);

        string commit = await _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.Baseline, capture.Tree, null, At, Token);
        string same = await _git.WriteSnapshotAsync(elsewhere, 0, SnapshotKinds.Baseline, capture.Tree, null, At, Token);
        string later = await _git.WriteSnapshotAsync(_place, 1, SnapshotKinds.AfterTurn, capture.Tree, commit, At, Token);

        same.ShouldBe(commit);
        later.ShouldNotBe(commit);
        _git.SnapshotRefs(_place).ShouldBe(new Dictionary<int, string> { [0] = commit, [1] = later });
    }

    [Fact]
    public async Task A_ref_that_exists_is_not_overwritten()
    {
        TreeCapture capture = await _git.CaptureTreeAsync(_place, Token);
        string commit = await _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.Baseline, capture.Tree, null, At, Token);

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => _git.WriteSnapshotAsync(_place, 0, SnapshotKinds.AfterTurn, capture.Tree, null, At, Token));

        refused.Code.ShouldBe(SnapshotCodes.RefExists);
        _git.SnapshotRefs(_place)[0].ShouldBe(commit);
    }

    [Fact]
    public async Task Pruning_deletes_the_refs_that_are_not_kept_and_counts_them()
    {
        string first = await SnapshotAsync(_place, 0);
        string second = await SnapshotAsync(_place, 1, first);
        await SnapshotAsync(_place, 2, second);

        int gone = await _git.PruneSnapshotRefsAsync(_place, new HashSet<int> { 0 }, Token);

        gone.ShouldBe(2);
        _git.SnapshotRefs(_place).Keys.ShouldBe([0]);
    }

    [Fact]
    public async Task The_list_names_added_modified_and_deleted_files_and_counts_those_beyond_the_bound()
    {
        Write("kept.txt", "same\n");
        Write("edited.txt", "one\n");
        Write("gone.txt", "bye\n");
        string from = await SnapshotAsync(_place, 0);
        Write("edited.txt", "two\n");
        File.Delete(Path.Combine(_place.WorkTree, "gone.txt"));
        Write("new.txt", "hello\n");
        string to = await SnapshotAsync(_place, 1, from);

        ChangeList all = await _git.ListChangesAsync(_place, from, to, 10, Token);
        ChangeList cut = await _git.ListChangesAsync(_place, from, to, 2, Token);

        all.Entries.Select(entry => (PathOf(entry), entry.Change)).ShouldBe([("edited.txt", RawChange.Modified), ("gone.txt", RawChange.Deleted), ("new.txt", RawChange.Added)]);
        all.Entries[2].OldMode.ShouldBe("000000");
        all.Entries[2].OldId.ShouldBe(new string('0', 40));
        (all.Total, all.TooLargeToList).ShouldBe((3, false));
        (cut.Entries.Count, cut.Total).ShouldBe((2, 3));
    }

    [Fact]
    public async Task A_patch_is_one_hunk_of_context_removed_and_added_lines_with_their_numbers()
    {
        Write("a.txt", "one\ntwo\nthree\n");
        string from = await SnapshotAsync(_place, 0);
        Write("a.txt", "one\nTWO\nthree\n");
        string to = await SnapshotAsync(_place, 1, from);
        ChangedEntry entry = (await _git.ListChangesAsync(_place, from, to, 10, Token)).Entries.ShouldHaveSingleItem();

        FilePatch patch = await _git.ReadPatchAsync(_place, from, to, entry, Limits, Token);

        patch.Lines.ShouldBe(
        [
            new PatchLine(PatchMarkers.Hunk, "@@ -1,3 +1,3 @@", null, null),
            new PatchLine(PatchMarkers.Context, "one", 1, 1),
            new PatchLine(PatchMarkers.Removed, "two", 2, null),
            new PatchLine(PatchMarkers.Added, "TWO", null, 2),
            new PatchLine(PatchMarkers.Context, "three", 3, 3),
        ]);
        (patch.Binary, patch.TooLarge, patch.OldBytes, patch.NewBytes, patch.TotalLines, patch.TotalIsAtLeast).ShouldBe((false, false, 14, 14, 5, false));
    }

    [Fact]
    public async Task A_last_line_with_no_newline_is_followed_by_a_note()
    {
        Write("a.txt", "one\n");
        string from = await SnapshotAsync(_place, 0);
        Write("a.txt", "one\ntwo");
        string to = await SnapshotAsync(_place, 1, from);
        ChangedEntry entry = (await _git.ListChangesAsync(_place, from, to, 10, Token)).Entries.ShouldHaveSingleItem();

        FilePatch patch = await _git.ReadPatchAsync(_place, from, to, entry, Limits, Token);

        patch.Lines.ShouldBe(
        [
            new PatchLine(PatchMarkers.Hunk, "@@ -1,1 +1,2 @@", null, null),
            new PatchLine(PatchMarkers.Context, "one", 1, 1),
            new PatchLine(PatchMarkers.Added, "two", null, 2),
            new PatchLine(PatchMarkers.Note, "No newline at end of file", null, null),
        ]);
    }

    [Fact]
    public async Task A_patch_over_the_line_bound_is_cut_and_the_count_is_exact()
    {
        string from = await SnapshotAsync(_place, 0);
        Write("long.txt", string.Concat(Enumerable.Range(1, 50).Select(number => $"line {number}\n")));
        string to = await SnapshotAsync(_place, 1, from);
        ChangedEntry entry = (await _git.ListChangesAsync(_place, from, to, 10, Token)).Entries.ShouldHaveSingleItem();

        FilePatch patch = await _git.ReadPatchAsync(_place, from, to, entry, Limits, Token);

        patch.Lines.Count.ShouldBe(Limits.MostLines);
        patch.Lines[0].ShouldBe(new PatchLine(PatchMarkers.Hunk, "@@ -0,0 +1,50 @@", null, null));
        (patch.TotalLines, patch.OldBytes).ShouldBe((51, null));
    }

    [Fact]
    public async Task A_binary_file_and_a_file_over_the_size_bound_have_no_lines()
    {
        string from = await SnapshotAsync(_place, 0);
        File.WriteAllBytes(Path.Combine(_place.WorkTree, "image.bin"), [1, 0, 2]);
        Write("large.txt", new string('x', 2000) + "\n");
        string to = await SnapshotAsync(_place, 1, from);
        IReadOnlyList<ChangedEntry> entries = (await _git.ListChangesAsync(_place, from, to, 10, Token)).Entries;

        FilePatch binary = await _git.ReadPatchAsync(_place, from, to, entries[0], Limits, Token);
        FilePatch large = await _git.ReadPatchAsync(_place, from, to, entries[1], Limits, Token);

        (binary.Binary, binary.TooLarge, binary.Lines.Count, binary.NewBytes).ShouldBe((true, false, 0, 3));
        (large.Binary, large.TooLarge, large.Lines.Count, large.NewBytes).ShouldBe((false, true, 0, 2001));
    }

    [Fact]
    public async Task A_store_whose_folder_was_deleted_is_made_again_and_its_old_commits_cannot_be_read()
    {
        string commit = await SnapshotAsync(_place, 0);
        Directory.Delete(_place.StoreDirectory, recursive: true);

        TreeCapture again = await _git.CaptureTreeAsync(_place, Token);

        again.StoreMade.ShouldBeTrue();
        _git.SnapshotRefs(_place).ShouldBeEmpty();
        (await Should.ThrowAsync<GitOperationException>(() => _git.ListChangesAsync(_place, commit, commit, 10, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
    }

    private static string PathOf(ChangedEntry entry) => Encoding.UTF8.GetString(entry.Path.Span);

    private async Task<string> SnapshotAsync(SnapshotPlace place, int number, string? parent = null)
    {
        TreeCapture capture = await _git.CaptureTreeAsync(place, Token);
        return await _git.WriteSnapshotAsync(place, number, number == 0 ? SnapshotKinds.Baseline : SnapshotKinds.AfterTurn, capture.Tree, parent, At, Token);
    }

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_place.WorkTree, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }
}
