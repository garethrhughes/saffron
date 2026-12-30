using System.Runtime.Versioning;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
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

    private readonly RealGitWorld _world = new();

    public OutsideCommitTests()
    {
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
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBeOfType<Committed>();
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

    private static void Change(string folder)
    {
        File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
        File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
    }

    private static string? Ended(ThreadView seen) =>
        seen.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null;

    private static List<(ChangeKind Kind, string Path)> Files(CommitState state) => [.. state.Files.Select(file => (file.Kind, file.Path)).OrderBy(file => file.Path, StringComparer.Ordinal)];

    private void Flow(string steps) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Flow\n" + steps);

    /// <summary>A thread whose developer does <paramref name="act"/> and whose reviewer passes, done; its repository has a remote with nothing on it.</summary>
    private async Task<ThreadId> ChangedAsync(Action<string> act, Placement? placement = null, bool made = false)
    {
        if (!made)
        {
            _world.MakeRepository();
        }

        AddRemote();
        await _world.StartAsync();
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
        return (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBeOfType<Committed>().Commit;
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
