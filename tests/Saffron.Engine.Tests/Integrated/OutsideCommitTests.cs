using System.Runtime.Versioning;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0057, AC-1 and AC-2: commits that Saffron didn't make, made here with plain git as a user makes them in a terminal. The engine, a real SQLite file, the fake provider and
/// Saffron's real git in a repository of the test's own, with a bare repository in the same temporary folder as its remote. Never a real network.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class OutsideCommitTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Passed = """{"verdict":"pass","summary":"Fine."}""";
    private const string Message = "Change it";
    private const int MostFileBytes = 4096;

    private readonly RealGitWorld _world;

    /// <summary>Told of each git Saffron starts, before it starts.</summary>
    private Action<IReadOnlyList<string>>? _onGit;

    public OutsideCommitTests()
    {
        _world = new RealGitWorld(change: options => options with { MostSnapshotFileBytes = MostFileBytes, Starting = (arguments, _) => _onGit?.Invoke(arguments) });
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
        Flow("steps:\n  - agent: developer\n  - agent: reviewer\n");
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private ICommitService Commits => Fixture.Engine.Commits;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Remote => Path.Combine(_world.Root, "origin.git");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // AC-1: the list is what differs from HEAD as well.

    [Fact]
    public async Task Files_committed_outside_saffron_as_they_stand_are_not_offered_and_push_is()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.Unavailable, state.HasChanges, state.Push.CanPush).ShouldBe((CommitUnavailable.None, false, true));
        state.Push.Commit.ShouldBe(Head(worktree));
    }

    [Fact]
    public async Task A_file_left_out_of_a_commit_made_outside_saffron_is_still_offered_and_can_be_committed()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Files(state).ShouldBe([(ChangeKind.Modified, "src/a.txt")]);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();
        (await Commits.ReadStateAsync(thread, Token)).HasChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_changed_again_after_a_commit_made_outside_saffron_is_offered_as_it_differs_from_head()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");
        File.WriteAllText(Path.Combine(worktree, "new.txt"), "fresher\n");

        // Added to the first snapshot, and changed from HEAD: what a commit now would say of it.
        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Modified, "new.txt")]);
    }

    [Fact]
    public async Task A_file_put_back_as_it_was_after_a_commit_made_outside_saffron_is_offered()
    {
        // As at the first snapshot, so the list from there alone never named it; HEAD holds the change.
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");
        File.WriteAllText(Path.Combine(worktree, "src", "a.txt"), "one\ntwo\n");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Modified, "src/a.txt")]);
    }

    [Fact]
    public async Task A_rename_of_which_only_the_new_file_was_committed_still_offers_the_old_ones_removal()
    {
        ThreadId thread = await ChangedAsync(folder => File.Move(Path.Combine(folder, "gone.txt"), Path.Combine(folder, "moved.txt")));
        CommitPaths(_world.WorkingDirectory(thread), "by hand", "moved.txt");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Deleted, "gone.txt")]);
    }

    [Fact]
    public async Task Saffrons_own_commit_undone_outside_saffron_offers_its_files_again()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        await CommittedBySaffronAsync(thread);
        _world.PlainGit(worktree, "reset", "-q", "--soft", "HEAD~1");
        _world.PlainGit(worktree, "reset", "-q");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Added, "new.txt"), (ChangeKind.Modified, "src/a.txt")]);
    }

    [Fact]
    public async Task What_a_merge_made_outside_saffron_brought_in_is_not_offered()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");
        File.WriteAllText(Path.Combine(_world.Repository, "theirs.txt"), "from another\n");
        _world.Commit("on main");
        _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "merge", "-q", "--no-edit", "main");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.Unavailable, state.HasChanges).ShouldBe((CommitUnavailable.None, false));
    }

    [Fact]
    public async Task In_my_checkout_the_users_own_earlier_changes_are_not_offered_after_a_commit_made_outside_saffron()
    {
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, "README.md"), "mine, before the thread\n");
        File.WriteAllText(Path.Combine(_world.Repository, "mine.txt"), "mine, untracked\n");
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout, made: true);
        CommitPaths(_world.Repository, "by hand", "new.txt");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Modified, "src/a.txt")]);
    }

    [Fact]
    public async Task A_file_git_keeps_in_another_form_is_not_offered_once_it_was_committed_outside_saffron()
    {
        // Snapshots hold a file as it is on the disk; git's own copy of this one has other line ends, as git-lfs has a pointer.
        MakeWithLineEnds();
        ThreadId thread = await ChangedAsync(folder => File.WriteAllText(Path.Combine(folder, "form.txt"), "one\r\nTWO\r\n"), made: true);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");
        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();

        (await Commits.ReadStateAsync(thread, Token)).HasChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_git_was_told_not_to_look_at_is_offered_though_git_calls_it_unchanged()
    {
        MakeWithLineEnds();
        ThreadId thread = await ChangedAsync(
            folder =>
            {
                File.WriteAllText(Path.Combine(folder, "form.txt"), "one\r\nTWO\r\n");
                File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
            },
            made: true);
        string worktree = _world.WorkingDirectory(thread);
        _world.PlainGit(worktree, "update-index", "--assume-unchanged", "form.txt");
        CommitPaths(worktree, "by hand", "new.txt");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Modified, "form.txt")]);
    }

    [Fact]
    public async Task A_publish_step_reached_with_everything_committed_outside_saffron_goes_on_to_the_push()
    {
        Flow("steps:\n  - agent: developer\n  - id: publish\n    publish: {}\n");
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            Change(folder);
            CommitAll(folder, "by hand");
        }).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync(SnapshotWorld.Worktree);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.PublishStep is not null, refuted: Ended);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (state.HasChanges, state.Push.CanPush).ShouldBe((false, true));

        (await Commits.PushAsync(new PushRequest(thread, state.Push.Commit!), Token)).ShouldBeOfType<BranchPushed>();

        await view.WaitForStateAsync(ThreadState.Done);
        _world.PlainGit(Remote, "rev-parse", "refs/heads/" + state.Push.Branch).Trim().ShouldBe(state.Push.Commit);
    }

    [Fact]
    public async Task A_draft_message_is_asked_for_from_what_the_commit_would_take()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        Fixture.Provider.Enqueue(FakeTurn.Reply("Change a"));

        await Fixture.Engine.CommitDrafts.DraftAsync(thread, Token);

        string asked = Fixture.Provider.Requests[^1].UserMessage;
        asked.ShouldContain("src/a.txt");
        asked.ShouldNotContain("new.txt");
    }

    /// <summary>What no snapshot holds as HEAD does, though git finds nothing to commit in it.</summary>
    [Theory]
    [InlineData("ignored and tracked")]
    [InlineData("larger than a snapshot takes")]
    [InlineData("no longer tracked, and ignored")]
    [InlineData("a submodule added")]
    [InlineData("a submodule removed")]
    [InlineData("a merge outside a sparse checkout's cone")]
    public async Task What_a_snapshot_leaves_out_is_not_offered_once_git_finds_it_committed_and_push_is(string what)
    {
        _world.MakeRepository();
        string inner = Path.Combine(_world.Root, "inner");
        _world.PlainGit(_world.Root, "init", "-q", "-b", "main", inner);
        File.WriteAllText(Path.Combine(inner, "in.txt"), "in\n");
        CommitAll(inner, "inner");
        Directory.CreateDirectory(Path.Combine(_world.Repository, "far"));
        File.WriteAllText(Path.Combine(_world.Repository, "far", "f.txt"), "1\n");
        File.WriteAllText(Path.Combine(_world.Repository, "far", "gone.txt"), "1\n");
        if (what == "a submodule removed")
        {
            _world.PlainGit(_world.Repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "sub");
        }

        _world.Commit("the start");
        ThreadId thread = await ChangedAsync(Change, made: true);
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "by hand");
        switch (what)
        {
            case "ignored and tracked":
                File.WriteAllText(Path.Combine(worktree, "kept.log"), "kept\n");
                CommitPaths(worktree, what, "-f", "kept.log");
                break;
            case "larger than a snapshot takes":
                File.WriteAllText(Path.Combine(worktree, "large.txt"), new string('x', MostFileBytes + 1));
                CommitAll(worktree, what);
                break;
            case "no longer tracked, and ignored":
                _world.PlainGit(worktree, "rm", "-q", "--cached", "README.md");
                File.AppendAllText(Path.Combine(worktree, ".gitignore"), "README.md\n");
                CommitAll(worktree, what);
                break;
            case "a submodule added":
                _world.PlainGit(worktree, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "sub");
                CommitAll(worktree, what);
                break;
            case "a submodule removed":
                _world.PlainGit(worktree, "rm", "-q", "sub");
                CommitAll(worktree, what);
                break;
            default:
                _world.PlainGit(worktree, "sparse-checkout", "set", "src");
                File.WriteAllText(Path.Combine(_world.Repository, "far", "f.txt"), "2\n");
                File.WriteAllText(Path.Combine(_world.Repository, "far", "new.txt"), "2\n");
                File.Delete(Path.Combine(_world.Repository, "far", "gone.txt"));
                _world.Commit("on main");
                _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "merge", "-q", "--no-edit", "main");
                break;
        }

        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Files(state).ShouldBeEmpty();
        (state.Unavailable, state.Push.CanPush).ShouldBe((CommitUnavailable.None, true));
    }

    /// <summary>Infosec and the second code review of ba877768: a file no snapshot holds as it is was never shown, so its contents never go into a commit.</summary>
    [Theory]
    [InlineData("ignored and tracked", ".env")]
    [InlineData("larger than a snapshot takes", "large.txt")]
    [InlineData("small in the snapshots, and larger since a commit made outside Saffron", "README.md")]
    [InlineData("small in the snapshots, and larger with no commit made outside Saffron", "README.md")]
    [InlineData("one only the snapshots were told not to look at", "README.md")]
    public async Task A_changed_file_no_snapshot_holds_is_named_and_not_committed_and_keeps_push_offered(string what, string path)
    {
        _world.MakeRepository();
        if (what.StartsWith("one only", StringComparison.Ordinal))
        {
            _world.PlainGit(_world.Repository, "update-index", "--assume-unchanged", path);
        }

        ThreadId thread = await ChangedAsync(
            folder =>
            {
                Change(folder);
                File.AppendAllText(Path.Combine(folder, "README.md"), "by the agent\n");
            }, SnapshotWorld.Checkout, made: true);
        string folder = _world.WorkingDirectory(thread);
        string file = Path.Combine(folder, path);
        switch (what)
        {
            case "ignored and tracked":
                File.AppendAllText(Path.Combine(folder, ".gitignore"), ".env\n");
                File.WriteAllText(file, "KEY=\n");
                CommitPaths(folder, what, "-f", ".gitignore", "README.md", ".env");
                break;
            case "larger than a snapshot takes":
                File.WriteAllText(file, new string('x', MostFileBytes + 1));
                CommitPaths(folder, what, "README.md", path);
                break;
            case "small in the snapshots, and larger since a commit made outside Saffron":
                File.WriteAllText(file, new string('x', MostFileBytes + 1));
                CommitPaths(folder, what, path);
                break;
            case "one only the snapshots were told not to look at":
                _world.PlainGit(folder, "update-index", "--no-assume-unchanged", path);
                CommitPaths(folder, what, path);
                break;
        }

        string before = _world.PlainGit(folder, "show", "HEAD:" + path);
        File.WriteAllText(file, new string('s', MostFileBytes + 2));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Files(state).ShouldBe([(ChangeKind.Added, "new.txt"), (ChangeKind.Modified, "src/a.txt")]);
        (string.Join(", ", state.NoCopy), state.MoreNoCopy).ShouldBe((path, 0));
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        _world.PlainGit(folder, "show", "HEAD:" + path).ShouldBe(before);
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.HasChanges, after.Push.CanPush).ShouldBe((false, true));
    }

    [Fact]
    public async Task With_only_a_changed_file_saffron_has_no_copy_of_there_is_nothing_to_commit_and_push_is_offered()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        File.AppendAllText(Path.Combine(worktree, ".gitignore"), ".env\n");
        File.WriteAllText(Path.Combine(worktree, ".env"), "KEY=\n");
        CommitPaths(worktree, "all of it", "-f", ".env", ".gitignore", "new.txt", "src/a.txt");
        File.WriteAllText(Path.Combine(worktree, ".env"), "KEY=secret\n");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.HasChanges, string.Join(", ", state.NoCopy), state.Push.CanPush).ShouldBe((false, ".env", true));
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.NothingToCommit));
    }

    [Fact]
    public async Task A_file_that_grows_past_what_a_snapshot_holds_as_it_is_staged_is_not_committed()
    {
        // The tree stays as it was: a snapshot passes the file over.
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string head = Head(worktree);
        ThreadEngine.BeforeSecondLook.Value = () =>
        {
            File.WriteAllText(Path.Combine(worktree, "src", "a.txt"), new string('s', MostFileBytes + 1));
            return Task.CompletedTask;
        };
        try
        {
            (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
            Head(worktree).ShouldBe(head);
        }
        finally
        {
            ThreadEngine.BeforeSecondLook.Value = null;
        }
    }

    [Theory]
    [InlineData("a folder")]
    [InlineData("a link to a folder that has it too")]
    public async Task A_file_that_went_is_committed_as_gone_when_something_else_took_its_place(string what)
    {
        ThreadId thread = await ChangedAsync(folder =>
        {
            if (what == "a folder")
            {
                File.Delete(Path.Combine(folder, "gone.txt"));
                Directory.CreateDirectory(Path.Combine(folder, "gone.txt"));
                File.WriteAllText(Path.Combine(folder, "gone.txt", "inside.txt"), "new here\n");
            }
            else
            {
                Directory.Move(Path.Combine(folder, "src"), Path.Combine(folder, "lib"));
                File.CreateSymbolicLink(Path.Combine(folder, "src"), "lib");
            }
        });
        string worktree = _world.WorkingDirectory(thread);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.NoCopy.ShouldBeEmpty();
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_my_checkout_a_commit_is_refused_when_another_branch_was_checked_out_since_the_panel_was_read(bool whileStaging)
    {
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string head = Head(_world.Repository);
        _world.PlainGit(_world.Repository, "branch", "other");
        void Switch() => _world.PlainGit(_world.Repository, "symbolic-ref", "HEAD", "refs/heads/other");
        if (whileStaging)
        {
            ThreadEngine.BeforeSecondLook.Value = () =>
            {
                Switch();
                return Task.CompletedTask;
            };
        }
        else
        {
            Switch();
        }

        try
        {
            (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
            _world.PlainGit(_world.Repository, "rev-parse", "main", "other").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe([head, head]);
        }
        finally
        {
            ThreadEngine.BeforeSecondLook.Value = null;
        }
    }

    [Fact]
    public async Task A_commit_is_refused_when_an_empty_commit_moved_the_branch_since_the_panel_was_read()
    {
        // The files to commit and their tree are as they were: only HEAD tells.
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "--allow-empty", "-m", "empty");
        CommitState now = await Commits.ReadStateAsync(thread, Token);
        (now.Tree, Files(now).Count).ShouldBe((state.Tree, Files(state).Count));

        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
    }

    [Fact]
    public async Task A_submodules_folder_that_is_gone_is_still_offered_after_a_commit_made_outside_saffron()
    {
        _world.MakeRepository();
        string inner = Path.Combine(_world.Root, "inner");
        _world.PlainGit(_world.Root, "init", "-q", "-b", "main", inner);
        File.WriteAllText(Path.Combine(inner, "in.txt"), "in\n");
        CommitAll(inner, "inner");
        ThreadId thread = await ChangedAsync(Change, made: true);
        string worktree = _world.WorkingDirectory(thread);
        _world.PlainGit(worktree, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "sub");
        CommitAll(worktree, "by hand");
        Directory.Delete(Path.Combine(worktree, "sub"), recursive: true);

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Deleted, "sub")]);
    }

    [Fact]
    public async Task A_rename_of_which_only_the_old_file_was_committed_still_offers_the_new_one()
    {
        ThreadId thread = await ChangedAsync(folder => File.Move(Path.Combine(folder, "gone.txt"), Path.Combine(folder, "moved.txt")));
        CommitPaths(_world.WorkingDirectory(thread), "by hand", "gone.txt");

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Added, "moved.txt")]);
    }

    [Fact]
    public async Task A_comparison_with_head_that_fails_leaves_every_change_offered()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        string tree = _world.PlainGit(worktree, "rev-parse", "HEAD^{tree}").Trim();
        File.Delete(Path.Combine(_world.Repository, ".git", "objects", tree[..2], tree[2..]));

        Files(await Commits.ReadStateAsync(thread, Token)).ShouldBe([(ChangeKind.Added, "new.txt"), (ChangeKind.Modified, "src/a.txt")]);
    }

    [Fact]
    public async Task A_commit_is_refused_when_the_branch_went_back_since_the_panel_was_read()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Files(state).ShouldBe([(ChangeKind.Modified, "src/a.txt")]);
        _world.PlainGit(worktree, "reset", "-q", "HEAD~1");
        string head = Head(worktree);

        CommitResult result = await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

        result.ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
        Head(worktree).ShouldBe(head);
        CommitState now = await Commits.ReadStateAsync(thread, Token);
        (now.Tree == state.Tree, now.Files.Count).ShouldBe((true, 2));
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, now.Tree!, Message), Token)).ShouldBe(new CommitRefused(CommitRefusal.TreeChanged), "a request that doesn't say what was read");
    }

    [Fact]
    public async Task A_commit_is_refused_when_the_branch_moves_while_it_is_being_staged()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        ThreadEngine.BeforeSecondLook.Value = () =>
        {
            _world.PlainGit(worktree, "reset", "-q", "--soft", "HEAD~1");
            return Task.CompletedTask;
        };
        string start = _world.PlainGit(worktree, "rev-parse", "HEAD~1").Trim();
        try
        {
            CommitResult result = await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

            result.ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
            Head(worktree).ShouldBe(start);
        }
        finally
        {
            ThreadEngine.BeforeSecondLook.Value = null;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancel_just_after_the_commit_gives_the_commit_and_leaves_the_publish_step_held(bool push)
    {
        (ThreadId thread, ThreadView view) = await HeldAtPublishAsync();
        await using ThreadView shown = view;
        string worktree = _world.WorkingDirectory(thread);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bool committing = false;
        _onGit = arguments =>
        {
            // The first git after the commit's own: from here on the commit is there.
            if (committing)
            {
                cancel.Cancel();
            }

            committing |= arguments.Contains("commit");
        };

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = push }, cancel.Token)).ShouldBeOfType<Committed>();
        _onGit = null;

        cancel.IsCancellationRequested.ShouldBeTrue();
        committed.Commit.Commit.ShouldBe(Head(worktree));
        committed.Push.ShouldBe(push ? new PushRefused(PushRefusal.Cancelled) : null);
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.PublishStep, after.LastCommit?.Commit).ShouldBe(("publish", committed.Commit.Commit));
    }

    // AC-2: the commits a push would send that Saffron didn't make.

    [Fact]
    public async Task With_no_commit_but_saffrons_own_nothing_is_said()
    {
        ThreadId thread = await ChangedAsync(Change, onRemote: true);
        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldBeNull();
        await CommittedBySaffronAsync(thread);

        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldBeNull();
    }

    [Fact]
    public async Task Commits_saffron_did_not_make_are_counted_and_listed_with_their_files_and_saffrons_own_by_its_record()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        string outside = Head(worktree);
        CommitMade own = await CommittedBySaffronAsync(thread);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        OutsideCommits commits = state.Push.Outside.ShouldNotBeNull();
        (commits.Count, commits.OfCommits, commits.IsAtLeast, commits.IsUnread, commits.MoreCommits).ShouldBe((1, 3, false, false, 0), "the remote is empty, so a push sends the repository's first commit too");
        OutsideCommit commit = commits.Listed.ShouldHaveSingleItem();
        (commit.ShortId, commit.Subject, commit.MoreFiles, commit.NotInTheEnd, commit.IsUnread).ShouldBe((outside[..7], "by hand", 0, 0, false));
        commit.Files.ShouldBe([new OutsideCommitFile(ChangeKind.Added, "new.txt")]);
        own.Commit.ShouldBe(state.Push.Commit);
    }

    [Fact]
    public async Task An_author_and_a_message_like_saffrons_do_not_make_a_commit_saffrons()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "first", "new.txt");
        CommitMade own = await CommittedBySaffronAsync(thread);
        _world.PlainGit(worktree, "commit", "-q", "--amend", "--no-edit");
        Head(worktree).ShouldNotBe(own.Commit);

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        (commits.Count, commits.OfCommits).ShouldBe((2, 3));
    }

    [Fact]
    public async Task A_commit_that_holds_what_the_final_files_do_not_says_which()
    {
        ThreadId thread = await ChangedAsync(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "secret.txt"), "a password\n");
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nfirst\n");
            File.WriteAllText(Path.Combine(folder, "aaa.txt"), "the same to the end\n");
        });
        string worktree = _world.WorkingDirectory(thread);
        CommitAll(worktree, "holds it");
        File.Delete(Path.Combine(worktree, "secret.txt"));
        File.WriteAllText(Path.Combine(worktree, "src", "a.txt"), "one\nsecond\n");
        CommitAll(worktree, "takes it out");

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        commits.Listed.Select(commit => (commit.Subject, commit.NotInTheEnd)).ShouldBe([("takes it out", 0), ("holds it", 2)]);
        commits.Listed[1].Files.ShouldBe(
        [
            new OutsideCommitFile(ChangeKind.Added, "secret.txt", InTheEnd.Gone),
            new OutsideCommitFile(ChangeKind.Modified, "src/a.txt", InTheEnd.Changed),
            new OutsideCommitFile(ChangeKind.Added, "aaa.txt"),
        ]);
        commits.Listed[0].Files.ShouldBe([new OutsideCommitFile(ChangeKind.Deleted, "secret.txt"), new OutsideCommitFile(ChangeKind.Modified, "src/a.txt")]);
    }

    [Fact]
    public async Task A_commit_hidden_by_a_changed_record_of_the_remote_is_still_counted()
    {
        // What the repository says of its remote is a file an agent without the sandbox can write; the start of the thread is Saffron's own.
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        string branch = _world.PlainGit(worktree, "symbolic-ref", "--short", "HEAD").Trim();
        _world.PlainGit(worktree, "update-ref", "refs/remotes/origin/" + branch, "HEAD");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.Push.SomethingToPush, state.Push.Outside?.Count, state.Push.Outside?.OfCommits, state.HasChanges).ShouldBe((false, 1, null, true));
    }

    [Fact]
    public async Task What_saffron_pushed_already_is_not_counted_again()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        (await Commits.PushAsync(new PushRequest(thread, Head(worktree)), Token)).ShouldBeOfType<BranchPushed>();

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.HasChanges, state.HasPushed, state.Push.Outside).ShouldBe((true, true, null));
    }

    [Fact]
    public async Task What_saffron_pushed_elsewhere_is_counted_for_another_destination()
    {
        ThreadId thread = await ChangedAsync(Change, onRemote: true);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        BranchPushed pushed = (await Commits.PushAsync(new PushRequest(thread, Head(worktree)), Token)).ShouldBeOfType<BranchPushed>();
        string other = Path.Combine(_world.Root, "other.git");
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", other);
        _world.PlainGit(_world.Repository, "remote", "add", "other", other);
        _world.PlainGit(_world.Repository, "config", $"branch.{pushed.Push.Branch}.remote", "other");

        PushFacts push = (await Commits.ReadStateAsync(thread, Token)).Push;

        (push.Remote, push.Outside?.Count, push.Outside?.Listed.Single().Subject).ShouldBe(("other", 1, "by hand"));
    }

    [Fact]
    public async Task What_saffron_pushed_to_another_branch_of_the_remote_is_counted_for_this_one()
    {
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout, onRemote: true);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        (await Commits.PushAsync(new PushRequest(thread, Head(worktree)), Token)).ShouldBeOfType<BranchPushed>();
        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldBeNull();
        _world.PlainGit(worktree, "checkout", "-q", "-b", "elsewhere");

        PushFacts push = (await Commits.ReadStateAsync(thread, Token)).Push;

        (push.Remote, push.DestinationBranch, push.Outside?.Count).ShouldBe(("origin", "elsewhere", 1));
    }

    [Fact]
    public async Task Commits_of_the_remotes_main_merged_in_are_not_said_to_be_among_those_to_push()
    {
        ThreadId thread = await ChangedAsync(Change, onRemote: true);
        string worktree = _world.WorkingDirectory(thread);
        await CommittedBySaffronAsync(thread);
        (await Commits.PushAsync(new PushRequest(thread, Head(worktree)), Token)).ShouldBeOfType<BranchPushed>();
        File.WriteAllText(Path.Combine(_world.Repository, "theirs.txt"), "from another\n");
        _world.Commit("on main");
        _world.PlainGit(_world.Repository, "push", "-q", "origin", "main");
        _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "merge", "-q", "--no-edit", "main");

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        // The merge and what it brought: the remote has the second already.
        (commits.Count, commits.OfCommits).ShouldBe((2, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_its_first_snapshot_late_a_checkouts_start_is_not_known_and_a_worktrees_is(bool worktree)
    {
        ThreadId thread = await ChangedAsync(Change, worktree ? SnapshotWorld.Worktree : SnapshotWorld.Checkout, onRemote: true);
        string folder = _world.WorkingDirectory(thread);
        CommitPaths(folder, "in the first turn", "new.txt");
        Fixture.Execute($"UPDATE git_snapshot SET kind = 'late_baseline', head_commit = '{Head(folder)}' WHERE n = 0");
        await Fixture.RestartAsync();

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.Push.Outside?.IsUnread, state.Push.Outside?.Count).ShouldBe(worktree ? (false, 1) : (true, 0));
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
        committed.Push.ShouldBe(new PushRefused(PushRefusal.CommitsNotMadeBySaffron));
    }

    [Fact]
    public async Task A_commits_hidden_characters_are_shown_and_its_long_first_line_is_cut()
    {
        ThreadId thread = await ChangedAsync(Change);
        CommitPaths(_world.WorkingDirectory(thread), "a\u202eb" + new string('x', 1000), "new.txt");

        string subject = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull().Listed.Single().Subject;

        subject.ShouldStartWith("a\ufffdbxxx");
        subject.Length.ShouldBeLessThan(250);
    }

    [Fact]
    public async Task In_my_checkout_commits_the_user_had_not_pushed_before_the_thread_are_said_and_have_no_press_of_their_own()
    {
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        _world.Commit("before the thread");
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout, made: true, remote: false);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        // Said, as another thread's agent may have made it, and nothing more is asked for it.
        OutsideCommits commits = state.Push.Outside.ShouldNotBeNull();
        (commits.Count, commits.Earlier, commits.OfCommits, commits.NeedsItsOwnPress, commits.Listed.Count).ShouldBe((0, 1, 1, false, 0));
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeOfType<BranchPushed>();
    }

    [Fact]
    public async Task A_branch_made_from_a_local_main_that_is_ahead_says_apart_what_main_had()
    {
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        _world.Commit("before the thread");
        ThreadId thread = await ChangedAsync(Change, made: true, remote: false);
        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull().Count.ShouldBe(0);
        CommitPaths(_world.WorkingDirectory(thread), "by hand", "new.txt");

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        // A push sends both: one of them came since the start.
        (commits.Count, commits.Earlier, commits.OfCommits, commits.Listed.Single().Subject).ShouldBe((1, 1, 2, "by hand"));
    }

    [Fact]
    public async Task Commits_pulled_in_since_the_start_are_counted_whatever_the_repository_says_of_its_remote()
    {
        // Saffron never fetches and keeps no record of where the remote was, and a command could have moved the ref that says so: it counts too many rather than too few.
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout, made: true, remote: false);
        CommitPaths(_world.Repository, "pulled", "new.txt");
        _world.PlainGit(_world.Repository, "push", "-q");
        CommitPaths(_world.Repository, "by hand", "src/a.txt");

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        (commits.Count, commits.OfCommits).ShouldBe((2, null), "a push sends only one of them, so it isn't said to be out of those");
    }

    [Fact]
    public async Task A_branch_renamed_since_the_start_keeps_the_count()
    {
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout);
        CommitPaths(_world.Repository, "by hand", "new.txt");
        _world.PlainGit(_world.Repository, "branch", "-m", "main", "renamed");

        PushFacts push = (await Commits.ReadStateAsync(thread, Token)).Push;

        (push.Unavailable, push.DestinationBranch, push.Outside?.Count).ShouldBe((PushUnavailable.None, "renamed", 1));
    }

    [Fact]
    public async Task A_worktrees_branch_renamed_since_the_start_cannot_be_pushed_and_has_no_line()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        _world.PlainGit(worktree, "branch", "-m", "renamed");

        PushFacts push = (await Commits.ReadStateAsync(thread, Token)).Push;

        (push.Unavailable, push.Outside).ShouldBe((PushUnavailable.NotOnBranch, null));
    }

    [Fact]
    public async Task A_commit_saffron_made_for_another_thread_in_the_same_folder_is_saffrons()
    {
        ThreadId first = await ChangedAsync(Change, SnapshotWorld.Checkout, onRemote: true);
        ThreadId second = await RunAgainAsync(folder => File.WriteAllText(Path.Combine(folder, "second.txt"), "second\n"), SnapshotWorld.Checkout);
        CommitState state = await Commits.ReadStateAsync(first, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(first, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        (await Commits.ReadStateAsync(second, Token)).Push.Outside.ShouldBeNull();

        // And for a thread that starts after it.
        ThreadId third = await RunAgainAsync(folder => File.WriteAllText(Path.Combine(folder, "third.txt"), "third\n"), SnapshotWorld.Checkout);
        (await Commits.ReadStateAsync(third, Token)).Push.Outside.ShouldBeNull();
    }

    [Fact]
    public async Task A_merge_of_other_peoples_commits_counts_them()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        File.WriteAllText(Path.Combine(_world.Repository, "theirs.txt"), "from another\n");
        _world.Commit("on main");
        await CommittedBySaffronAsync(thread);
        _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "merge", "-q", "--no-edit", "main");

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        (commits.Count, commits.OfCommits).ShouldBe((2, 4));
        commits.Listed.Select(commit => commit.Files.Single().Path).ShouldBe(["theirs.txt", "theirs.txt"]);
    }

    [Fact]
    public async Task Files_git_was_told_not_to_look_at_are_named_with_the_commits()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        _world.PlainGit(worktree, "update-index", "--assume-unchanged", "README.md");
        _world.PlainGit(worktree, "update-index", "--skip-worktree", "gone.txt", "src/a.txt");
        File.Delete(Path.Combine(worktree, "gone.txt"));

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        // A file that isn't there, as in a sparse checkout, hides nothing.
        (commits.MoreNotLookedAt, commits.NotLookedAtUnread).ShouldBe((0, false));
        commits.NotLookedAt.ShouldBe(["README.md", "src/a.txt"]);
    }

    [Fact]
    public async Task A_file_only_the_threads_own_index_leaves_out_is_named_too()
    {
        // The snapshots began with the repository's index as it was, and go on passing the file over once git looks at it again.
        _world.MakeRepository();
        _world.PlainGit(_world.Repository, "update-index", "--assume-unchanged", "README.md");
        ThreadId thread = await ChangedAsync(Change, SnapshotWorld.Checkout, made: true);
        _world.PlainGit(_world.Repository, "update-index", "--no-assume-unchanged", "README.md");
        CommitPaths(_world.Repository, "by hand", "new.txt");

        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull().NotLookedAt.ShouldBe(["README.md"]);
    }

    [Fact]
    public async Task More_commits_than_are_listed_are_counted()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        for (int number = 0; number <= OutsideCommits.MostListed; number++)
        {
            _world.PlainGit(worktree, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "--allow-empty", "-m", "empty");
        }

        OutsideCommits commits = (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldNotBeNull();

        (commits.Count, commits.Listed.Count, commits.MoreCommits).ShouldBe((OutsideCommits.MostListed + 1, OutsideCommits.MostListed, 1));
    }

    [Fact]
    public async Task Commit_and_push_with_commits_saffron_did_not_make_commits_and_leaves_the_push_to_its_own_press()
    {
        ThreadId thread = await ChangedAsync(Change);
        string worktree = _world.WorkingDirectory(thread);
        CommitPaths(worktree, "by hand", "new.txt");
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBe(new PushRefused(PushRefusal.CommitsNotMadeBySaffron));
        _world.TryPlainGit(Remote, "rev-parse", "--verify", "-q", "refs/heads/" + state.Push.Branch).Exit.ShouldNotBe(0);
        (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token)).ShouldBeOfType<BranchPushed>();
        (await Commits.ReadStateAsync(thread, Token)).Push.Outside.ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_thread_held_at_publish_waits_there_for_the_push_after_the_commit(bool push)
    {
        (ThreadId thread, ThreadView held) = await HeldAtPublishAsync();
        await using ThreadView view = held;
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = push }, Token)).ShouldBeOfType<Committed>();

        (await Commits.ReadStateAsync(thread, Token)).PublishStep.ShouldBe("publish");
        (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token)).ShouldBeOfType<BranchPushed>();
        await view.WaitForStateAsync(ThreadState.Done);
    }

    /// <summary>A thread whose developer committed one of its two files itself, reviewed and held at its publish step.</summary>
    private async Task<(ThreadId Thread, ThreadView View)> HeldAtPublishAsync()
    {
        Flow("steps:\n  - agent: developer\n  - agent: reviewer\n  - id: publish\n    publish: {}\n");
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            Change(folder);
            CommitPaths(folder, "by hand", "new.txt");
        }).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync(SnapshotWorld.Worktree);
        ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.PublishStep is not null, refuted: Ended);
        return (thread, view);
    }

    private static void Change(string folder)
    {
        File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
        File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
    }

    private static string? Ended(ThreadView seen) =>
        seen.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null;

    private static List<(ChangeKind Kind, string Path)> Files(CommitState state) => [.. state.Files.Select(file => (file.Kind, file.Path)).OrderBy(file => file.Path, StringComparer.Ordinal)];

    private void Flow(string steps) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Flow\n" + steps);

    /// <summary>A thread whose developer does <paramref name="act"/> and whose reviewer passes, done; its repository has a remote, with nothing on it unless <paramref name="onRemote"/>.</summary>
    private async Task<ThreadId> ChangedAsync(Action<string> act, Placement? placement = null, bool made = false, bool remote = true, bool onRemote = false)
    {
        if (!made)
        {
            _world.MakeRepository();
        }

        if (remote)
        {
            AddRemote();
        }

        if (onRemote)
        {
            _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        }

        await _world.StartAsync();
        return await RunAgainAsync(act, placement);
    }

    private async Task<ThreadId> RunAgainAsync(Action<string> act, Placement? placement = null)
    {
        Fixture.Provider.Enqueue(_world.Acting(act).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync(placement ?? SnapshotWorld.Worktree);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task<ThreadId> StartAsync(Placement placement) =>
        (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", placement, "workflow:flow", AgentOrigin.EveryProject, Token)).ShouldBeOfType<ThreadStarted>().Id;

    private async Task<CommitMade> CommittedBySaffronAsync(ThreadId thread)
    {
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        return (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>().Commit;
    }

    private void MakeWithLineEnds()
    {
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, ".gitattributes"), "form.txt text eol=crlf\n");
        File.WriteAllText(Path.Combine(_world.Repository, "form.txt"), "one\r\ntwo\r\n");
        _world.Commit("a file with other line ends");
    }

    private void AddRemote()
    {
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Remote);
        _world.PlainGit(_world.Repository, "remote", "add", "origin", Remote);
    }

    private void CommitAll(string folder, string message) => CommitPaths(folder, message, "-A");

    private void CommitPaths(string folder, string message, params string[] paths)
    {
        _world.PlainGit(folder, ["add", .. paths]);
        _world.PlainGit(folder, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", message);
    }

    private string Head(string folder) => _world.PlainGit(folder, "rev-parse", "HEAD").Trim();
}
