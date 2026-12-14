using System.Runtime.Versioning;
using System.Text.Json;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0020, AC-2, AC-5, AC-6 and AC-9: a thread's commit through the engine, against a real SQLite file, the fake provider
/// and Saffron's real git in a real repository in a temporary folder. A workflow's developer changes the files and its reviewer
/// returns a verdict; the commit is checked against the project's review rule for the tree as it is now.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class CommitTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Passed = """{"verdict":"pass","summary":"Fine."}""";
    private const string Blocked = """{"verdict":"block","summary":"No."}""";
    private const string Message = "Change a and add new\n\nWhy it changed.";

    private readonly RealGitWorld _world = new();

    public CommitTests()
    {
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Reviewed
            steps:
              - agent: developer
              - agent: reviewer
            """);

        // The user's own identity, in the home Saffron's git is given.
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private ICommitService Commits => Fixture.Engine.Commits;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_reviewed_tree_is_committed_with_exactly_the_threads_files_on_its_branch_and_the_commit_is_recorded()
    {
        ThreadId thread = await ReviewedAsync(Passed);

        CommitState state = await Commits.ReadStateAsync(thread, Token);
        state.Unavailable.ShouldBe(CommitUnavailable.None);
        state.Files.Select(file => (file.Kind, file.Path)).OrderBy(file => file.Path).ShouldBe([(ChangeKind.Added, "new.txt"), (ChangeKind.Modified, "src/a.txt")]);
        state.Review.Met.ShouldBeTrue();
        ReviewerCheck reviewer = state.Review.Reviewers.Single();
        (reviewer.Agent, reviewer.Status, reviewer.Review!.Step).ShouldBe(("reviewer", ReviewerStatus.Passed, "reviewer"));

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBeOfType<Committed>();

        string worktree = _world.WorkingDirectory(thread);
        committed.Commit.Commit.ShouldBe(_world.PlainGit(worktree, "rev-parse", "HEAD").Trim());
        committed.Commit.FirstLine.ShouldBe("Change a and add new");
        committed.Commit.WithoutReview.ShouldBeFalse();
        committed.Commit.Reviews.Single().StepExecutionId.ShouldBe(reviewer.Review.StepExecutionId);
        _world.PlainGit(worktree, "show", "--name-only", "--format=", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["new.txt", "src/a.txt"]);
        _world.PlainGit(worktree, "show", "-s", "--format=%an <%ae>%n%B", "HEAD").ShouldBe("Ada Example <ada@example.invalid>\n" + Message + "\n");
        _world.PlainGit(worktree, "rev-parse", "--abbrev-ref", "HEAD").Trim().ShouldBe(committed.Commit.Branch);
        _world.PlainGit(_world.Repository, "rev-parse", "main").Trim().ShouldNotBe(committed.Commit.Commit);
        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();

        CommitMadePayload recorded = JsonSerializer.Deserialize((await EventsAsync(thread, EventKinds.CommitMade)).Single().PayloadJson, EventJson.Default.CommitMadePayload)!;
        (recorded.Commit, recorded.Tree, recorded.Message, recorded.WithoutReview).ShouldBe((committed.Commit.Commit, state.Tree, Message, (bool?)null));
        recorded.Reviews!.Single().Agent.ShouldBe("reviewer");
        (await EventsAsync(thread, EventKinds.ReviewWaived)).ShouldBeEmpty();

        CommitState after = await Commits.ReadStateAsync(thread, Token);
        after.HasChanges.ShouldBeFalse();
        after.LastCommit!.Commit.ShouldBe(committed.Commit.Commit);
    }

    [Fact]
    public async Task A_review_that_blocked_does_not_meet_the_rule_and_the_commit_is_refused()
    {
        ThreadId thread = await ReviewedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitResult result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message), Token);

        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.DidNotPass);
        result.ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
        (await EventsAsync(thread, EventKinds.CommitMade)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_review_the_commit_is_made_and_the_waiver_recorded_with_it()
    {
        ThreadId thread = await ReviewedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBeOfType<Committed>();

        committed.Commit.WithoutReview.ShouldBeTrue();
        StoredEvent waived = (await EventsAsync(thread, EventKinds.ReviewWaived)).Single();
        StoredEvent made = (await EventsAsync(thread, EventKinds.CommitMade)).Single();
        made.Seq.ShouldBe(waived.Seq + 1);
        JsonSerializer.Deserialize(waived.PayloadJson, EventJson.Default.ReviewWaivedPayload)!.Tree.ShouldBe(state.Tree);
        JsonSerializer.Deserialize(made.PayloadJson, EventJson.Default.CommitMadePayload)!.WithoutReview.ShouldBe(true);
        (await Commits.ReadStateAsync(thread, Token)).LastCommit!.WithoutReview.ShouldBeTrue();
    }

    [Fact]
    public async Task A_change_after_the_review_voids_it()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "new.txt"), "changed by hand\n");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Review.Met.ShouldBeFalse();
        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.ChangedSinceReview);
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
    }

    [Fact]
    public async Task A_tree_that_changed_since_the_state_was_read_is_not_committed()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "later\n");

        CommitResult result = await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message), Token);

        result.ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
        (await EventsAsync(thread, EventKinds.ReviewWaived)).ShouldBeEmpty();
    }

    [Fact]
    public async Task When_git_refuses_nothing_is_recorded_and_its_reason_comes_back()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        File.Delete(Path.Combine(_world.Home, ".gitconfig"));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitRefused refused = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message), Token)).ShouldBeOfType<CommitRefused>();

        refused.Reason.ShouldBe(CommitRefusal.NoIdentity);
        refused.GitReason.ShouldNotBeNullOrWhiteSpace();
        (await EventsAsync(thread, EventKinds.CommitMade)).ShouldBeEmpty();
        _world.PlainGit(_world.WorkingDirectory(thread), "diff", "--cached", "--name-only").ShouldBeEmpty();
    }

    [Fact]
    public async Task An_empty_message_is_refused_before_git_is_asked()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, " \r\n "), Token)).ShouldBe(new CommitRefused(CommitRefusal.EmptyMessage));
    }

    [Fact]
    public async Task A_project_folder_that_is_not_a_repository_has_no_commit()
    {
        string plain = Path.Combine(_world.Root, "projects", "plain");
        Directory.CreateDirectory(plain);
        await _world.StartAsync(plain);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Checkout);

        (await Commits.ReadStateAsync(thread, Token)).Unavailable.ShouldBe(CommitUnavailable.NotARepository);
    }

    [Fact]
    public async Task The_message_is_never_logged()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        const string Secret = "commit-message-canary-41d7";

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, "Subject " + Secret), Token)).ShouldBeOfType<Committed>();

        // The canary reached git, so its absence from the logs means something.
        _world.PlainGit(_world.WorkingDirectory(thread), "log", "-1", "--format=%s").ShouldContain(Secret);
        await Fixture.CloseAsync();
        string logs = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        logs.ShouldContain("Commit made");
        logs.ShouldNotContain(Secret);
        logs.ShouldNotContain("new.txt");
    }

    /// <summary>A Worktree thread whose developer edits <c>src/a.txt</c> and adds <c>new.txt</c>, then whose reviewer returns <paramref name="verdict"/>.</summary>
    private async Task<ThreadId> ReviewedAsync(string verdict)
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(verdict));
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        return thread;
    }

    private async Task<IReadOnlyList<StoredEvent>> EventsAsync(ThreadId thread, string kind) =>
        await Fixture.Store.ReadEventsAfterAsync(thread.Value, 0, 1000, [kind], Token);
}
