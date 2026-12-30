using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0005, section 3 against real git (AC-1, AC-4): a snapshot is a commit of the working folder in the thread's
/// own store, and the user's repository and work tree are byte for byte what they were.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class SnapshotTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    /// <summary>Section 13's fixture: one commit, then an uncommitted edit, an untracked file and an ignored one.</summary>
    private string Checkout(string name = "repo")
    {
        string repository = _sandbox.Combine(name);
        Directory.CreateDirectory(Path.Combine(repository, "src"));
        _sandbox.Git(repository, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(repository, "b.txt"), "keep\n");
        File.WriteAllText(Path.Combine(repository, ".gitignore"), "*.log\n");
        _sandbox.Commit(repository, "c1");
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "one\ntwo\nmine\n");
        File.WriteAllText(Path.Combine(repository, "untracked.txt"), "new\n");
        File.WriteAllText(Path.Combine(repository, "build.log"), "x\n");
        return repository;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_snapshot_leaves_the_repository_and_the_work_tree_byte_for_byte(bool linkedWorktree)
    {
        string repository = Checkout();
        string workTree = repository;
        SnapshotPlace place = _sandbox.Place(repository);
        if (linkedWorktree)
        {
            workTree = _sandbox.Combine("wt");
            _sandbox.Git(repository, "worktree", "add", "-q", "-b", "side", workTree, "main");
            File.WriteAllText(Path.Combine(workTree, "untracked.txt"), "new\n");
            place = _sandbox.WorktreePlace(repository, workTree);
        }

        string[] roots = linkedWorktree ? [repository, workTree] : [repository];
        GitTool tool = await _sandbox.ToolAsync();

        // A baseline, an edit, a deletion; and content the repository already holds, put back (Z2d-6).
        IReadOnlyList<string> before = RepositoryState.Of(roots);
        (_, string baseline) = await GitSandbox.SnapshotAsync(tool, place, 0, kind: SnapshotKinds.Baseline);
        RepositoryState.Of(roots).ShouldBe(before);

        File.AppendAllText(Path.Combine(workTree, "b.txt"), "two\n");
        before = RepositoryState.Of(roots);
        (_, string edited) = await GitSandbox.SnapshotAsync(tool, place, 1, baseline);
        RepositoryState.Of(roots).ShouldBe(before);

        File.Delete(Path.Combine(workTree, "src", "a.txt"));
        File.WriteAllText(Path.Combine(workTree, "b.txt"), "keep\n");
        before = RepositoryState.Of(roots);
        (_, string deleted) = await GitSandbox.SnapshotAsync(tool, place, 2, edited);
        RepositoryState.Of(roots).ShouldBe(before);

        // The snapshots are real: three different trees, in the store, and nothing of them in the user's repository.
        _sandbox.PathsOf(place, baseline).ShouldBe([".gitignore", "b.txt", "src/a.txt", "untracked.txt"]);
        _sandbox.PathsOf(place, deleted).ShouldBe([".gitignore", "b.txt", "untracked.txt"]);
        new[] { baseline, edited, deleted }.Distinct().Count().ShouldBe(3);
        _sandbox.Git(repository, "for-each-ref", "--format=%(refname)").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldAllBe(name => name.StartsWith("refs/heads/", StringComparison.Ordinal));

        // Positive control: the same kind of command with no private index and the user's git folder changes the state.
        _sandbox.Git(workTree, "update-index", "--add", "untracked.txt");
        RepositoryState.Of(roots).ShouldNotBe(before);
    }

    [Fact]
    public async Task A_snapshot_is_a_commit_of_the_working_folder_under_the_threads_ref()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository, thread: "0193a6f0c1d27e5fb1d2c3a4b5c6d7e8");
        GitTool tool = await _sandbox.ToolAsync();
        string head = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);
        string commit = await tool.WriteSnapshotAsync(place, 0, SnapshotKinds.Baseline, capture.Tree, parent: null, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), Token);

        capture.ShouldBe(new TreeCapture(capture.Tree, head, SnapshotSkips.None, HoldsUnseen: false, SnapshotSeeds.CheckoutIndex, StoreMade: true));
        _sandbox.StoreGit(place, "for-each-ref", "--format=%(refname) %(objectname)").Trim().ShouldBe("refs/saffron/threads/0193a6f0c1d27e5fb1d2c3a4b5c6d7e8/0 " + commit);
        _sandbox.StoreGit(place, "rev-parse", commit + "^{tree}").Trim().ShouldBe(capture.Tree);

        // The files as they are on disk: the uncommitted edit and the untracked file are in it, the ignored file is not.
        _sandbox.TreeOf(place, commit).ShouldBe(
        [
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, ".gitignore")) + " .gitignore",
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "b.txt")) + " b.txt",
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "src", "a.txt")) + " src/a.txt",
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "untracked.txt")) + " untracked.txt",
        ]);

        // A second capture keeps the index and the store.
        TreeCapture again = await tool.CaptureTreeAsync(place, Token);
        again.ShouldBe(capture with { Seed = SnapshotSeeds.Kept, StoreMade = false });
    }

    [Fact]
    public async Task The_commit_has_saffrons_identity_fixed_dates_no_signature_and_its_parent()
    {
        // V2d-8's plants in the user's global config: an identity, signing on with a program, another commit encoding.
        string repository = Checkout();
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[user]\n\tname = Someone Else\n\temail = someone@example.invalid\n\tsigningkey = ABCDEF\n[commit]\n\tgpgSign = true\n"
            + "[gpg]\n\tprogram = " + _sandbox.MarkerScript("gpg") + "\n[i18n]\n\tcommitEncoding = ISO-8859-1\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);
        string first = await tool.WriteSnapshotAsync(place, 0, SnapshotKinds.Baseline, capture.Tree, parent: null, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), Token);
        string second = await tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, capture.Tree, first, new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(11)), Token);

        _sandbox.StoreGit(place, "cat-file", "-p", first).ShouldBe(
            "tree " + capture.Tree + "\nauthor Saffron <saffron@localhost> 1700000000 +0000\ncommitter Saffron <saffron@localhost> 1700000000 +0000\n\nsaffron snapshot 0 baseline\n");
        long later = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(11)).ToUnixTimeSeconds();
        _sandbox.StoreGit(place, "cat-file", "-p", second).ShouldBe(
            "tree " + capture.Tree + "\nparent " + first + $"\nauthor Saffron <saffron@localhost> {later} +0000\ncommitter Saffron <saffron@localhost> {later} +0000\n\nsaffron snapshot 1 after_turn\n");
        _sandbox.MarkersLeft().ShouldBeEmpty();
        Directory.Exists(Path.Combine(place.StoreDirectory, "logs")).ShouldBeFalse();

        // Positive control: the user's own commit, with that config, starts the signing program.
        _sandbox.PlainGit(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "--allow-empty", "-m", "signed");
        _sandbox.MarkersLeft().ShouldBe(["gpg"]);
    }

    [Fact]
    public async Task The_same_tree_parent_and_time_give_the_same_commit()
    {
        // Two stores from one tree, the second under a home whose config would change a commit's bytes (Z2d-4).
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace one = _sandbox.Place(repository, "t1");
        SnapshotPlace two = _sandbox.Place(repository, "t2");

        (TreeCapture first, string commitOne) = await GitSandbox.SnapshotAsync(tool, one, 0);
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[i18n]\n\tcommitEncoding = ISO-8859-1\n[user]\n\tname = Someone Else\n");
        (TreeCapture second, string commitTwo) = await GitSandbox.SnapshotAsync(tool, two, 0);

        second.Tree.ShouldBe(first.Tree);
        commitTwo.ShouldBe(commitOne);
        (await tool.WriteSnapshotAsync(two, 1, SnapshotKinds.AfterTurn, second.Tree, parent: null, DateTimeOffset.FromUnixTimeSeconds(1_700_000_001), Token)).ShouldNotBe(commitOne);
    }

    [Fact]
    public async Task A_ref_that_exists_is_not_overwritten()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();
        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // The same number again: with another commit, and with the very same one (V2d-9).
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 0, SnapshotKinds.AfterTurn, capture.Tree, commit, DateTimeOffset.FromUnixTimeSeconds(5), Token)))
            .Code.ShouldBe(SnapshotCodes.RefExists);
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 0, SnapshotKinds.AfterTurn, capture.Tree, parent: null, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), Token)))
            .Code.ShouldBe(SnapshotCodes.RefExists);

        _sandbox.StoreGit(place, "rev-parse", "refs/saffron/threads/t1/0").Trim().ShouldBe(commit);
    }

    [Fact]
    public async Task Refs_without_a_row_are_pruned_and_the_number_can_be_used_again()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();
        (TreeCapture capture, string zero) = await GitSandbox.SnapshotAsync(tool, place, 0);
        (_, string one) = await GitSandbox.SnapshotAsync(tool, place, 1, zero);
        await GitSandbox.SnapshotAsync(tool, place, 2, one);
        await GitSandbox.SnapshotAsync(tool, place, 3, one);

        (await tool.PruneSnapshotRefsAsync(place, new HashSet<int> { 0, 1 }, Token)).ShouldBe(2);

        _sandbox.StoreGit(place, "for-each-ref", "--format=%(refname)").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["refs/saffron/threads/t1/0", "refs/saffron/threads/t1/1"]);
        (await tool.PruneSnapshotRefsAsync(place, new HashSet<int> { 0, 1 }, Token)).ShouldBe(0);
        string again = await tool.WriteSnapshotAsync(place, 2, SnapshotKinds.AfterTurn, capture.Tree, one, DateTimeOffset.FromUnixTimeSeconds(9), Token);
        _sandbox.StoreGit(place, "rev-parse", "refs/saffron/threads/t1/2").Trim().ShouldBe(again);

        // A thread with no store has nothing to prune; another thread's refs are not this thread's.
        (await tool.PruneSnapshotRefsAsync(_sandbox.Place(repository, "t9"), new HashSet<int>(), Token)).ShouldBe(0);
        (await tool.PruneSnapshotRefsAsync(place, new HashSet<int>(), Token)).ShouldBe(3);
    }

    [Fact]
    public async Task An_untracked_file_is_added_and_an_ignored_one_is_not()
    {
        string repository = Checkout();
        Directory.CreateDirectory(Path.Combine(repository, "out"));
        File.WriteAllText(Path.Combine(repository, "out", "trace.log"), "ignored\n");
        File.WriteAllText(Path.Combine(repository, "out", "kept.txt"), "kept\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (_, string baseline) = await GitSandbox.SnapshotAsync(tool, place, 0);
        File.WriteAllText(Path.Combine(repository, "made-by-the-agent.txt"), "never added to git\n");
        File.WriteAllText(Path.Combine(repository, "agent.log"), "ignored\n");
        (_, string after) = await GitSandbox.SnapshotAsync(tool, place, 1, baseline);

        _sandbox.PathsOf(place, baseline).ShouldBe([".gitignore", "b.txt", "out/kept.txt", "src/a.txt", "untracked.txt"]);
        _sandbox.PathsOf(place, after).ShouldBe([".gitignore", "b.txt", "made-by-the-agent.txt", "out/kept.txt", "src/a.txt", "untracked.txt"]);
    }

    [Fact]
    public async Task A_file_ignored_only_by_the_users_info_exclude_is_not_recorded()
    {
        string repository = Checkout();
        File.WriteAllText(Path.Combine(repository, "notes.private"), "mine\n");
        File.WriteAllText(Path.Combine(repository, ".git", "info", "exclude"), "*.private\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);
        _sandbox.PathsOf(place, first).ShouldNotContain("notes.private");

        // The user's file is read again at every capture: a pattern they drop stops applying.
        File.WriteAllText(Path.Combine(repository, ".git", "info", "exclude"), "# nothing\n");
        (_, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);
        _sandbox.PathsOf(place, second).ShouldContain("notes.private");
    }

    [Fact]
    public async Task A_project_at_a_subfolder_records_only_that_folder()
    {
        string repository = Checkout();
        Directory.CreateDirectory(Path.Combine(repository, "docs"));
        File.WriteAllText(Path.Combine(repository, "docs", "new.md"), "outside the working folder\n");
        File.WriteAllText(Path.Combine(repository, "src", "new.txt"), "inside\n");
        SnapshotPlace place = _sandbox.Place(repository, scope: "src");
        GitTool tool = await _sandbox.ToolAsync();

        (_, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // The rest of the tree stays as the checkout's index has it: b.txt is tracked there, the two new files outside are not read.
        _sandbox.PathsOf(place, commit).ShouldBe([".gitignore", "b.txt", "src/a.txt", "src/new.txt"]);
        _sandbox.TreeOf(place, commit).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "src", "a.txt")) + " src/a.txt");

        // A working folder whose name is a pattern is that folder and no other: "s*" is not "src".
        Directory.CreateDirectory(Path.Combine(repository, "s*"));
        File.WriteAllText(Path.Combine(repository, "s*", "starred.txt"), "in the folder named s*\n");
        File.WriteAllText(Path.Combine(repository, "src", "later.txt"), "not in it\n");
        SnapshotPlace starred = _sandbox.Place(repository, "starred", scope: "s*");
        (_, string starredCommit) = await GitSandbox.SnapshotAsync(tool, starred, 0);
        _sandbox.PathsOf(starred, starredCommit).ShouldBe([".gitignore", "b.txt", "s*/starred.txt", "src/a.txt"]);
        _sandbox.TreeOf(starred, starredCommit).ShouldNotContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "src", "a.txt")) + " src/a.txt");
        (_, string starredNext) = await GitSandbox.SnapshotAsync(tool, starred, 1, starredCommit);
        (await tool.ListChangesAsync(starred with { Scope = string.Empty }, starredCommit, starredNext, 10, Token)).Total.ShouldBe(0);

        // And in a diff: a change in src is not a change in "s*".
        File.WriteAllText(Path.Combine(repository, "s*", "starred.txt"), "changed\n");
        SnapshotPlace whole = _sandbox.Place(repository, "whole");
        (_, string wholeFirst) = await GitSandbox.SnapshotAsync(tool, whole, 0);
        File.WriteAllText(Path.Combine(repository, "s*", "starred.txt"), "changed again\n");
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "also changed\n");
        (_, string wholeSecond) = await GitSandbox.SnapshotAsync(tool, whole, 1, wholeFirst);
        (await tool.ListChangesAsync(whole, wholeFirst, wholeSecond, 10, Token)).Total.ShouldBe(2);
        (await tool.ListChangesAsync(whole with { Scope = "s*" }, wholeFirst, wholeSecond, 10, Token)).Total.ShouldBe(1);
    }

    [Fact]
    public async Task The_private_index_is_seeded_from_the_checkouts_index_and_falls_back_to_head()
    {
        // V2d-3. A split index cannot be read from the store: command 5 fails, and the seed is HEAD's tree (Z2d-3).
        string split = Checkout("split");
        _sandbox.Git(split, "update-index", "--split-index");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace splitPlace = _sandbox.Place(split, "split");

        (TreeCapture fromSplit, string splitCommit) = await GitSandbox.SnapshotAsync(tool, splitPlace, 0);

        fromSplit.Seed.ShouldBe(SnapshotSeeds.HeadTree);
        _sandbox.PathsOf(splitPlace, splitCommit).ShouldBe([".gitignore", "b.txt", "src/a.txt", "untracked.txt"]);
        _sandbox.TreeOf(splitPlace, splitCommit).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(split, "src", "a.txt")) + " src/a.txt");
        (await tool.CaptureTreeAsync(splitPlace, Token)).Seed.ShouldBe(SnapshotSeeds.Kept);

        // A file that is not an index at all.
        string garbage = Checkout("garbage");
        File.WriteAllText(Path.Combine(garbage, ".git", "index"), "not an index\n");
        (await tool.CaptureTreeAsync(_sandbox.Place(garbage, "garbage"), Token)).Seed.ShouldBe(SnapshotSeeds.HeadTree);

        // No index and no commit: seeded empty, and the files on disk are recorded.
        string unborn = _sandbox.Combine("unborn");
        Directory.CreateDirectory(unborn);
        _sandbox.Git(unborn, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(unborn, "first.txt"), "first\n");
        SnapshotPlace unbornPlace = _sandbox.Place(unborn, "unborn");
        (TreeCapture fromNothing, string unbornCommit) = await GitSandbox.SnapshotAsync(tool, unbornPlace, 0);
        fromNothing.Seed.ShouldBe(SnapshotSeeds.Empty);
        fromNothing.Head.ShouldBeNull();
        _sandbox.PathsOf(unbornPlace, unbornCommit).ShouldBe(["first.txt"]);

        // A conflicted seed lists one path twice (U and M): the file is recorded once, with its markers, and the tree is written.
        string conflicted = Conflicted();
        SnapshotPlace conflictedPlace = _sandbox.Place(conflicted, "conflicted");
        (TreeCapture fromConflict, string conflictCommit) = await GitSandbox.SnapshotAsync(tool, conflictedPlace, 0);
        fromConflict.Seed.ShouldBe(SnapshotSeeds.CheckoutIndex);
        _sandbox.TreeOf(conflictedPlace, conflictCommit).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(conflicted, "README.md")) + " README.md");
        File.ReadAllText(Path.Combine(conflicted, "README.md")).ShouldContain("<<<<<<<");
    }

    [Fact]
    public async Task A_sparse_checkouts_files_outside_the_cone_stay_as_head_has_them()
    {
        // V2d-11: the copied seed carries the skip-worktree bits, so files outside the cone are neither read nor seen as deleted.
        string repository = Checkout();
        Directory.CreateDirectory(Path.Combine(repository, "docs"));
        File.WriteAllText(Path.Combine(repository, "docs", "guide.md"), "guide\n");
        _sandbox.Commit(repository, "docs");
        _sandbox.Git(repository, "sparse-checkout", "set", "--no-cone", "/src/", "/b.txt", "/.gitignore");
        File.Exists(Path.Combine(repository, "docs", "guide.md")).ShouldBeFalse();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        capture.Seed.ShouldBe(SnapshotSeeds.CheckoutIndex);
        _sandbox.PathsOf(place, commit).ShouldContain("docs/guide.md");
    }

    /// <summary>
    /// Feature 0051, infosec of ce897a38, M-1: what git is told not to look at, or Saffron tells it not to, can change with the tree as it was. The capture says that it is there.
    /// </summary>
    [Theory]
    [InlineData("submodule", true)]
    [InlineData("submodule that is empty", false)]
    [InlineData("submodule that is gone", false)]
    [InlineData("submodule that is a file", true)]
    [InlineData("skip-worktree", true)]
    [InlineData("skip-worktree that is gone", false)]
    [InlineData("assume-unchanged", true)]
    [InlineData("skip-worktree and assume-unchanged", true)]
    [InlineData("skip-worktree, a name with an accent", true)]
    [InlineData("nothing", false)]
    public async Task What_no_snapshot_looks_into_is_told_apart_from_what_is_left_out(string what, bool holds)
    {
        string repository = Checkout();
        string file = Path.Combine(repository, "src", "a.txt");
        if (what.StartsWith("submodule", StringComparison.Ordinal))
        {
            string inner = Checkout("inner");
            _sandbox.Git(repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "deep/sub");
            _sandbox.Commit(repository, "with a submodule");
            file = Path.Combine(repository, "deep", "sub", "b.txt");
        }
        else if (what.EndsWith("accent", StringComparison.Ordinal))
        {
            _sandbox.Git(repository, "mv", "-f", "b.txt", "\u00e9.txt");
            _sandbox.Commit(repository, "renamed");
            _sandbox.Git(repository, "update-index", "--skip-worktree", "\u00e9.txt");
        }
        else
        {
            foreach (string flag in (string[])["skip-worktree", "assume-unchanged"])
            {
                if (what.Contains(flag, StringComparison.Ordinal))
                {
                    _sandbox.Git(repository, "update-index", "--" + flag, "src/a.txt");
                }
            }
        }

        switch (what)
        {
            case "submodule that is empty":
                _sandbox.Git(repository, "submodule", "--quiet", "deinit", "-f", "deep/sub");
                break;
            case "submodule that is gone":
                Directory.Delete(Path.Combine(repository, "deep"), recursive: true);
                break;
            case "submodule that is a file":
                Directory.Delete(Path.Combine(repository, "deep", "sub"), recursive: true);
                File.WriteAllText(Path.Combine(repository, "deep", "sub"), "a file\n");
                break;
            case "skip-worktree that is gone":
                File.Delete(file);
                break;
            default:
                break;
        }

        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();
        TreeCapture first = await tool.CaptureTreeAsync(place, Token);

        (first.HoldsUnseen, first.IsWhole, first.Skips).ShouldBe((holds, !holds, SnapshotSkips.None));
        if (what is "submodule" or "skip-worktree" or "assume-unchanged")
        {
            // Why it matters: the control.
            File.WriteAllText(file, "another\n");
            (await tool.CaptureTreeAsync(place, Token)).ShouldBe(first with { Seed = SnapshotSeeds.Kept });
        }
    }

    [Fact]
    public async Task What_no_snapshot_looks_into_may_be_there_when_git_can_not_list_the_entries()
    {
        SnapshotPlace place = _sandbox.Place(Checkout());
        bool spoiled = false;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            Starting = (arguments, _) =>
            {
                if (arguments.Contains("--stage"))
                {
                    File.WriteAllText(place.IndexFile, "not an index");
                    spoiled = true;
                }
            },
        });

        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);

        (spoiled, capture.HoldsUnseen, capture.IsWhole, capture.Skips).ShouldBe((true, true, false, SnapshotSkips.None));
        _sandbox.PathsOf(place, capture.Tree).ShouldContain("untracked.txt", "the snapshot isn't lost over it");
    }

    [Fact]
    public async Task What_no_snapshot_looks_into_may_be_there_when_there_are_too_many_entries_to_list()
    {
        // Nothing is changed, so the other lists are empty; this one is cut just after its first entry, where what is left reads as a whole list.
        string repository = Checkout();
        _sandbox.Commit(repository, "all of it");
        SnapshotPlace place = _sandbox.Place(repository);
        string first = "H 100644 " + _sandbox.BlobIdOf(Path.Combine(repository, ".gitignore")) + " 0\t.gitignore\0";
        GitTool within = await _sandbox.ToolAsync();
        (await within.CaptureTreeAsync(place, Token)).HoldsUnseen.ShouldBeFalse();
        GitTool over = await _sandbox.ToolAsync(change: options => options with { MostListOutputBytes = first.Length });

        TreeCapture capture = await over.CaptureTreeAsync(place, Token);

        (capture.HoldsUnseen, capture.IsWhole).ShouldBe((true, false));
    }

    [Fact]
    public async Task Only_what_is_in_the_threads_folder_is_looked_for()
    {
        string repository = Checkout();
        _sandbox.Git(repository, "update-index", "--skip-worktree", "b.txt");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.CaptureTreeAsync(_sandbox.Place(repository) with { Scope = "src" }, Token)).HoldsUnseen.ShouldBeFalse();
    }

    [Fact]
    public async Task A_sha256_repository_gets_a_sha256_store()
    {
        string repository = _sandbox.Combine("sha256");
        Directory.CreateDirectory(repository);
        _sandbox.Git(repository, "init", "-q", "-b", "main", "--object-format=sha256");
        File.WriteAllText(Path.Combine(repository, "a.txt"), "one\n");
        _sandbox.Commit(repository, "c1");
        File.WriteAllText(Path.Combine(repository, "b.txt"), "two\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        capture.Tree.Length.ShouldBe(64);
        commit.Length.ShouldBe(64);
        capture.Head!.Length.ShouldBe(64);
        _sandbox.PathsOf(place, commit).ShouldBe(["a.txt", "b.txt"]);
    }

    [Fact]
    public async Task A_store_is_private_has_no_hooks_and_borrows_the_repositorys_objects()
    {
        // The user's own template would copy hooks in (V2d-7): the store is made from an empty one.
        string repository = Checkout();
        string template = _sandbox.Combine("user-template", "hooks");
        Directory.CreateDirectory(template);
        _sandbox.MarkerScript("template-hook", Path.Combine(template, "reference-transaction"));
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[init]\n\ttemplateDir = " + _sandbox.Combine("user-template") + "\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        await GitSandbox.SnapshotAsync(tool, place, 0);

        string folder = Path.GetDirectoryName(place.StoreDirectory)!;
        File.GetUnixFileMode(folder).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.GetUnixFileMode(place.StoreDirectory).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(["index", "store.git"]);
        Directory.Exists(Path.Combine(place.StoreDirectory, "hooks")).ShouldBeFalse();
        File.ReadAllText(Path.Combine(place.StoreDirectory, "info", "attributes")).ShouldBe("* -text -eol -crlf -filter -ident -working-tree-encoding\n");
        File.ReadAllText(Path.Combine(place.StoreDirectory, "objects", "info", "alternates")).ShouldBe(Path.Combine(repository, ".git", "objects") + "\n");
        File.Exists(Path.Combine(place.StoreDirectory, "saffron-store")).ShouldBeTrue();
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Only what the repository does not already hold is written: the committed b.txt is borrowed, not stored again.
        string committed = _sandbox.BlobIdOf(Path.Combine(repository, "b.txt"));
        File.Exists(Path.Combine(place.StoreDirectory, "objects", committed[..2], committed[2..])).ShouldBeFalse();
        string untracked = _sandbox.BlobIdOf(Path.Combine(repository, "untracked.txt"));
        File.Exists(Path.Combine(place.StoreDirectory, "objects", untracked[..2], untracked[2..])).ShouldBeTrue();

        // Positive control: the user's own init copies their hook in.
        string control = _sandbox.Combine("control");
        Directory.CreateDirectory(control);
        _sandbox.Git(control, "init", "-q", "-b", "main");
        File.Exists(Path.Combine(control, ".git", "hooks", "reference-transaction")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_store_that_vanished_is_made_again_and_says_so()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();
        (TreeCapture first, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        Directory.Delete(place.StoreDirectory, recursive: true);

        // Without a store there is nothing to write a commit into; the next capture makes one and seeds again.
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, first.Tree, commit, DateTimeOffset.UnixEpoch, Token))).Code.ShouldBe(SnapshotCodes.StoreFailed);
        TreeCapture again = await tool.CaptureTreeAsync(place, Token);
        again.ShouldBe(first with { StoreMade = true, Seed = SnapshotSeeds.CheckoutIndex });
        (await Should.ThrowAsync<GitOperationException>(() => tool.ListChangesAsync(place, commit, commit, 10, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);

        // X2d-I4: a store is new until a snapshot is written into it, however many captures it has seen. The capture
        // that made it may have failed or been cut short after making it, and the next must still say that every earlier
        // snapshot is gone: the engine would otherwise name a parent this store does not have, at every turn from then on.
        (await tool.CaptureTreeAsync(place, Token)).StoreMade.ShouldBeTrue();
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, again.Tree, commit, DateTimeOffset.UnixEpoch, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await tool.CaptureTreeAsync(place, Token)).StoreMade.ShouldBeTrue();
        await tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, again.Tree, parent: null, DateTimeOffset.UnixEpoch, Token);
        (await tool.CaptureTreeAsync(place, Token)).StoreMade.ShouldBeFalse();

        // A store left half made (no marker) is made again from nothing too.
        File.Delete(Path.Combine(place.StoreDirectory, "saffron-store"));
        (await tool.CaptureTreeAsync(place, Token)).StoreMade.ShouldBeTrue();
    }

    [Fact]
    public async Task A_store_whose_own_files_were_changed_is_not_used()
    {
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync();

        SnapshotPlace filter = _sandbox.Place(repository, "filter");
        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, filter, 0);
        _sandbox.StoreGit(filter, "config", "filter.evil.clean", _sandbox.MarkerScript("filter-clean"));
        await ShouldBeChangedAsync(filter);

        SnapshotPlace include = _sandbox.Place(repository, "include");
        await GitSandbox.SnapshotAsync(tool, include, 0);
        _sandbox.StoreGit(include, "config", "include.path", "/nowhere");
        await ShouldBeChangedAsync(include);

        SnapshotPlace alternates = _sandbox.Place(repository, "alternates");
        await GitSandbox.SnapshotAsync(tool, alternates, 0);
        File.WriteAllText(Path.Combine(alternates.StoreDirectory, "objects", "info", "alternates"), "/somewhere/else/objects\n");
        await ShouldBeChangedAsync(alternates);

        SnapshotPlace attributes = _sandbox.Place(repository, "attributes");
        await GitSandbox.SnapshotAsync(tool, attributes, 0);
        File.WriteAllText(Path.Combine(attributes.StoreDirectory, "info", "attributes"), "* filter=evil\n");
        await ShouldBeChangedAsync(attributes);

        // Infosec F-9: a file that would send a call on the store to another folder's objects, refs or configuration.
        foreach (string redirect in new[] { "commondir", "gitdir" })
        {
            SnapshotPlace redirected = _sandbox.Place(repository, redirect);
            await GitSandbox.SnapshotAsync(tool, redirected, 0);
            File.WriteAllText(Path.Combine(redirected.StoreDirectory, redirect), Path.Combine(repository, ".git") + "\n");
            await ShouldBeChangedAsync(redirected);
        }

        _sandbox.MarkersLeft().ShouldBeEmpty();

        async Task ShouldBeChangedAsync(SnapshotPlace place)
        {
            (await Should.ThrowAsync<GitOperationException>(() => tool.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.StoreChanged);
            (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, capture.Tree, commit, DateTimeOffset.UnixEpoch, Token))).Code.ShouldBe(SnapshotCodes.StoreChanged);
            (await Should.ThrowAsync<GitOperationException>(() => tool.ListChangesAsync(place, commit, commit, 10, Token))).Code.ShouldBe(SnapshotCodes.StoreChanged);
            (await Should.ThrowAsync<GitOperationException>(() => tool.PruneSnapshotRefsAsync(place, new HashSet<int>(), Token))).Code.ShouldBe(SnapshotCodes.StoreChanged);
        }
    }

    [Fact]
    public async Task A_work_tree_or_a_repository_that_is_not_there_fails_before_any_git()
    {
        string repository = Checkout();
        List<string> started = [];
        GitTool watched = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        started.Clear();

        SnapshotPlace place = _sandbox.Place(repository);
        SnapshotPlace[] missing = [place with { WorkTree = _sandbox.Combine("gone") }, place with { Scope = "no/such/folder" }, place with { Scope = "b.txt" }];
        foreach (SnapshotPlace bad in missing)
        {
            (await Should.ThrowAsync<GitOperationException>(() => watched.CaptureTreeAsync(bad, Token))).Code.ShouldBe(SnapshotCodes.WorkspaceMissing);
        }

        // The work tree's root swapped for a link to it.
        string link = _sandbox.Combine("link-to-repo");
        File.CreateSymbolicLink(link, repository);
        (await Should.ThrowAsync<GitOperationException>(() => watched.CaptureTreeAsync(place with { WorkTree = link }, Token))).Code.ShouldBe(SnapshotCodes.WorkspaceMissing);

        // The repository moved (R-040).
        SnapshotPlace moved = place with { SourceGitDirectory = _sandbox.Combine("moved", ".git"), CommonDirectory = _sandbox.Combine("moved", ".git") };
        (await Should.ThrowAsync<GitOperationException>(() => watched.CaptureTreeAsync(moved, Token))).Code.ShouldBe(SnapshotCodes.RepositoryUnreachable);

        // A place Saffron must not make a store in: inside the work tree, or a thread id or scope that could leave its ref or its folder.
        SnapshotPlace[] refused =
        [
            place with { StoreDirectory = Path.Combine(repository, "store.git") }, place with { StoreDirectory = Path.Combine(repository, ".git") },
            place with { IndexFile = Path.Combine(repository, ".git", "index") }, place with { ThreadId = "../t2" }, place with { ThreadId = string.Empty },
            place with { Scope = "../elsewhere" }, place with { Scope = "/etc" }, place with { Scope = "src/.git" }, place with { StoreDirectory = "relative/store.git" },
        ];
        foreach (SnapshotPlace bad in refused)
        {
            (await Should.ThrowAsync<GitOperationException>(() => watched.CaptureTreeAsync(bad, Token))).Code.ShouldBe(SnapshotCodes.StoreFailed);
        }

        started.ShouldBeEmpty();
        File.Exists(Path.Combine(repository, ".git", "index")).ShouldBeTrue();
        Directory.Exists(Path.Combine(repository, ".git", "objects")).ShouldBeTrue();
    }

    [Fact]
    public async Task Without_git_every_member_says_git_is_missing()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool none = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => null });
        string id = new('a', 40);
        ChangedEntry entry = new(RawChange.Modified, "100644", "100644", id, id, "a"u8.ToArray());

        (await Should.ThrowAsync<GitOperationException>(() => none.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => none.WriteSnapshotAsync(place, 0, SnapshotKinds.Baseline, id, null, DateTimeOffset.UnixEpoch, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => none.PruneSnapshotRefsAsync(place, new HashSet<int>(), Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => none.ListChangesAsync(place, id, id, 10, Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        (await Should.ThrowAsync<GitOperationException>(() => none.ReadPatchAsync(place, id, id, entry, new DiffLimits(1, 1, 1), Token))).Code.ShouldBe(SnapshotCodes.GitMissing);
        Directory.Exists(_sandbox.Combine("data")).ShouldBeFalse();
    }

    [Fact]
    public async Task What_is_not_an_id_a_kind_or_a_number_is_never_given_to_git()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        int started = 0;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (_, _) => started++ });
        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);
        DateTimeOffset at = DateTimeOffset.UnixEpoch;
        started = 0;

        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, "--output=/tmp/x", capture.Tree, commit, at, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, -1, SnapshotKinds.AfterTurn, capture.Tree, commit, at, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, "HEAD", commit, at, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.AfterTurn, capture.Tree, "-p", at, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await Should.ThrowAsync<GitOperationException>(() => tool.ListChangesAsync(place, "--output=/tmp/x", commit, 10, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);
        (await Should.ThrowAsync<GitOperationException>(() => tool.ListChangesAsync(place, commit, "refs/saffron/threads/t1/0", 10, Token))).Code.ShouldBe(SnapshotCodes.GitFailed);

        // Git would refuse most of these itself; Saffron does not ask it.
        started.ShouldBe(0);
        _sandbox.StoreGit(place, "for-each-ref", "--format=%(refname)").Trim().ShouldBe("refs/saffron/threads/t1/0");
    }

    [Fact]
    public async Task No_path_name_or_id_of_a_snapshot_reaches_a_log()
    {
        string repository = Checkout();
        File.WriteAllText(Path.Combine(repository, "canary-file-name.txt"), "canary-file-content\n");
        SnapshotPlace place = _sandbox.Place(repository, "canarythread");
        GitTool tool = await _sandbox.ToolAsync();

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);
        File.WriteAllText(Path.Combine(repository, "canary-file-name.txt"), "canary-file-content\nmore\n");
        (_, string next) = await GitSandbox.SnapshotAsync(tool, place, 1, commit);
        ChangeList list = await tool.ListChangesAsync(place, commit, next, 10, Token);
        await tool.ReadPatchAsync(place, commit, next, list.Entries[0], new DiffLimits(1 << 20, 100, 1 << 20), Token);

        // A failing call, whose standard error names the ref.
        await Should.ThrowAsync<GitOperationException>(() => tool.WriteSnapshotAsync(place, 0, SnapshotKinds.AfterTurn, capture.Tree, null, DateTimeOffset.UnixEpoch, Token));

        string log = string.Join('\n', _sandbox.Logger.Lines.Select(line => line.Text));
        log.ShouldContain("Git snapshot paths: 3 to add, 0 to remove, 0 too large, 0 nested, 0 other");
        log.ShouldContain("Git private index seeded: checkout_index");
        log.ShouldContain("Git snapshot store made: object format sha1");
        log.ShouldContain("Git ref_write failed: ref_exists");
        foreach (string never in (string[])["canary", repository, capture.Tree, commit, next, "refs/saffron", "a.txt", _sandbox.Root])
        {
            log.ShouldNotContain(never);
        }
    }

    /// <summary>A repository stopped in a merge with a conflict in README.md.</summary>
    private string Conflicted()
    {
        string repository = _sandbox.Repository("conflicted");
        _sandbox.Git(repository, "checkout", "-q", "-b", "other");
        File.WriteAllText(Path.Combine(repository, "README.md"), "theirs\n");
        _sandbox.Commit(repository, "theirs");
        _sandbox.Git(repository, "checkout", "-q", "main");
        File.WriteAllText(Path.Combine(repository, "README.md"), "ours\n");
        _sandbox.Commit(repository, "ours");
        _sandbox.PlainGit(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "merge", "-q", "other").Exit.ShouldNotBe(0);
        return repository;
    }
}
