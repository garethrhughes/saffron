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

    private string ProjectRoot => Path.Combine(_world.Repository, AppIdentity.ProjectFolderName);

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

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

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
    public async Task A_commit_shows_in_the_thread_as_its_row_live_and_when_the_thread_is_opened_again()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed;
        await using (ThreadView live = Fixture.Observe(thread))
        {
            await live.WaitForStateAsync(ThreadState.Done);
            committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
            await live.WaitForAsync(view => view.Items.OfType<CommitItem>().Any());
            CommitItem row = live.Items.OfType<CommitItem>().Single();
            (row.ShortCommit, row.FirstLine, row.Branch, row.WithoutReview, row.ChangedByHooks)
                .ShouldBe((committed.Commit.ShortCommit, "Change a and add new", committed.Commit.Branch, false, false));
        }

        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForStateAsync(ThreadState.Done);
        CommitItem stored = reopened.Items.OfType<CommitItem>().Single();
        (stored.ShortCommit, stored.FirstLine, stored.WithoutReview).ShouldBe((committed.Commit.ShortCommit, "Change a and add new", false));
        reopened.Items[^1].ShouldBe(stored);
    }

    [Fact]
    public async Task The_state_and_the_commits_row_say_which_steps_ran_on_these_changes()
    {
        // AC-7 (proposal 0003, C): the developer left these changes and the reviewer read them; the row keeps what the commit was made with.
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        state.Steps.ShouldBe([new StepRan("developer", StepRanStatus.Ran), new StepRan("reviewer", StepRanStatus.Ran)]);

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForStateAsync(ThreadState.Done);
        reopened.Items.OfType<CommitItem>().Single().Steps.ShouldBe(state.Steps);
    }

    [Fact]
    public async Task A_commits_row_draws_a_hidden_character_in_its_first_line_as_a_replacement()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, "Fix the\u202E parser") { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        committed.Commit.FirstLine.ShouldBe("Fix the\uFFFD parser");
        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForStateAsync(ThreadState.Done);
        reopened.Items.OfType<CommitItem>().Single().FirstLine.ShouldBe("Fix the\uFFFD parser");
    }

    [Fact]
    public async Task The_state_names_the_threads_project_so_the_panel_can_show_its_rule()
    {
        ThreadId thread = await ReviewedAsync(Passed);

        (await Commits.ReadStateAsync(thread, Token)).ProjectId.ShouldBe(_world.ProjectId);
    }

    [Fact]
    public async Task A_commit_without_review_says_so_in_its_row()
    {
        ThreadId thread = await ReviewedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        view.Items.OfType<CommitItem>().Single().WithoutReview.ShouldBeTrue();
    }

    [Fact]
    public async Task A_review_that_blocked_does_not_meet_the_rule_and_the_commit_is_refused()
    {
        ThreadId thread = await ReviewedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitResult result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.DidNotPass);
        result.ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
        (await EventsAsync(thread, EventKinds.CommitMade)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_review_the_commit_is_made_and_the_waiver_recorded_with_it()
    {
        ThreadId thread = await ReviewedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        committed.Commit.WithoutReview.ShouldBeTrue();
        StoredEvent waived = (await EventsAsync(thread, EventKinds.ReviewWaived)).Single();
        StoredEvent made = (await EventsAsync(thread, EventKinds.CommitMade)).Single();
        made.Seq.ShouldBe(waived.Seq + 1);
        JsonSerializer.Deserialize(waived.PayloadJson, EventJson.Default.ReviewWaivedPayload)!.Tree.ShouldBe(state.Tree);
        JsonSerializer.Deserialize(made.PayloadJson, EventJson.Default.CommitMadePayload)!.WithoutReview.ShouldBe(true);
        (await Commits.ReadStateAsync(thread, Token)).LastCommit!.WithoutReview.ShouldBeTrue();
    }

    /// <summary>Feature 0050, AC-13 (infosec, 8): scrolling the long view reads the list and each file through the changes service, in either scope. None of it is a review.</summary>
    [Fact]
    public async Task Reading_every_changed_file_is_no_review_of_them()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "alone.yml"), "name: Alone\nsteps:\n  - agent: developer\n");
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId thread = await StartedAsync(workflow: "workflow:alone");
        await _world.AttemptsAsync(thread, 2);
        CommitState before = await Commits.ReadStateAsync(thread, Token);

        foreach (ChangesScope scope in Enum.GetValues<ChangesScope>())
        {
            IReadOnlyList<ChangedFile> files = (await _world.ListAsync(thread, scope)).Files;
            files.Count.ShouldBe(2);
            foreach (ChangedFile file in files)
            {
                (await _world.OpenAsync(thread, scope, file.Id)).SelectMany(batch => batch.Deltas).OfType<FileDiffCompleted>().ShouldHaveSingleItem();
            }
        }

        CommitState after = await Commits.ReadStateAsync(thread, Token);
        after.Tree.ShouldBe(before.Tree);
        after.Steps.ShouldBe(before.Steps);
        after.Review.Met.ShouldBeFalse();
        (after.Review.Reviewers.Single().Status, after.Review.Reviewers.Single().Review).ShouldBe((ReviewerStatus.NotReviewed, null));
        (await Commits.CommitAsync(new CommitRequest(thread, after.Tree!, Message) { Listed = after.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
    }

    [Fact]
    public async Task A_change_after_the_review_voids_it()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "new.txt"), "changed by hand\n");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Review.Met.ShouldBeFalse();
        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.ChangedSinceReview);
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
    }

    [Fact]
    public async Task A_tree_that_changed_since_the_state_was_read_is_not_committed()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "later\n");

        CommitResult result = await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

        result.ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
        (await EventsAsync(thread, EventKinds.ReviewWaived)).ShouldBeEmpty();
    }

    [Fact]
    public async Task When_git_refuses_nothing_is_recorded_and_its_reason_comes_back()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        File.Delete(Path.Combine(_world.Home, ".gitconfig"));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitRefused refused = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<CommitRefused>();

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

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, " \r\n ") { Listed = state.Listed }, Token)).ShouldBe(new CommitRefused(CommitRefusal.EmptyMessage));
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

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, "Subject " + Secret) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        // The canary reached git, so its absence from the logs means something.
        _world.PlainGit(_world.WorkingDirectory(thread), "log", "-1", "--format=%s").ShouldContain(Secret);
        await Fixture.CloseAsync();
        string logs = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        logs.ShouldContain("Commit made");
        logs.ShouldNotContain(Secret);
        logs.ShouldNotContain("new.txt");
    }

    /// <summary>A Worktree thread whose developer edits <c>src/a.txt</c> and adds <c>new.txt</c>, then whose reviewer returns <paramref name="verdict"/>.</summary>
    [Fact]
    public async Task A_projects_own_reviewer_is_not_trusted_even_when_it_passes()
    {
        // ADR 0063, point 11: a repository could ship a reviewer that always passes.
        ThreadId thread = await ProjectReviewerAsync();

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Fixture.Column("SELECT json_extract(payload_json, '$.agent_root') FROM event WHERE kind = 'step_started'").ShouldBe(["project"]);
        state.Review.Met.ShouldBeFalse();
        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotTrusted);
    }

    [Fact]
    public async Task A_project_workflow_running_the_home_reviewer_is_not_trusted()
    {
        _world.MakeRepository();
        WorkflowFiles.Write(Path.Combine(ProjectRoot, "workflows", "theirs.yml"), "name: Theirs\nsteps:\n  - agent: developer\n  - agent: reviewer\n");
        ThreadId thread = await ReviewedAsync(Passed, "workflow:theirs", AgentOrigin.Project, made: true);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Fixture.Column("SELECT json_extract(payload_json, '$.agent_root') || ',' || json_extract(payload_json, '$.workflow_root') FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'reviewer'")
            .ShouldBe(["home,project"]);
        state.Review.Met.ShouldBeFalse();
        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotTrusted);
    }

    [Fact]
    public async Task A_projects_reviewer_counts_when_the_users_rule_names_it_as_the_projects()
    {
        ThreadId thread = await ProjectReviewerAsync();
        await Fixture.Engine.ReviewRules.SetAsync(_world.ProjectId, [new ReviewRequirement("reviewer", ReviewRuleView.DefaultCondition, FromProject: true)], Token);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Review.Met.ShouldBeTrue();
    }

    [Fact]
    public async Task The_users_rule_naming_the_projects_reviewer_does_not_count_the_home_one()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        await Fixture.Engine.ReviewRules.SetAsync(_world.ProjectId, [new ReviewRequirement("reviewer", ReviewRuleView.DefaultCondition, FromProject: true)], Token);

        (await Commits.ReadStateAsync(thread, Token)).Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotTrusted);
    }

    [Fact]
    public async Task A_one_agent_reviewers_first_turn_counts()
    {
        // Review of stream A, M3: the freshness rule, through the engine.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await OneAgentAsync();

        (await Commits.ReadStateAsync(thread, Token)).Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.Passed);
    }

    [Fact]
    public async Task A_one_agent_reviewers_later_turn_in_the_same_session_does_not_count()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        // Its first turn changes a file and fails; the user stops it and sends again, in the same session.
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "fake_failure")));
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Review it", SnapshotWorld.Worktree, "reviewer", AgentOrigin.EveryProject, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Failed);
            await _world.Threads.StopAsync(thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        await _world.SendAsync(thread, 2, "Now review it");

        CommitState state = await Commits.ReadStateAsync(thread, Token);
        state.HasChanges.ShouldBeTrue();
        state.Review.Reviewers.Single().Status.ShouldBe(ReviewerStatus.NotReviewed);
    }

    [Fact]
    public async Task After_a_commit_the_steps_of_the_commit_before_are_not_listed_again()
    {
        // Decided on record (feature 0020, DQ-223): the summary covers what ran since the thread's last commit.
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState first = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitAsync(new CommitRequest(thread, first.Tree!, Message) { Listed = first.Listed }, Token)).ShouldBeOfType<Committed>();
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "the user's own\n");

        CommitState next = await Commits.ReadStateAsync(thread, Token);

        (next.HasChanges, next.Steps.Count).ShouldBe((true, 0));
    }

    [Fact]
    public async Task A_hook_that_would_run_is_named_and_the_commit_waits_for_the_projects_answer()
    {
        // ADR 0063, point 9: asked once per project; answered no, Saffron commits with every hook skipped and says so.
        _world.MakeRepository();
        _world.MarkerScript("pre-commit", Path.Combine(_world.Repository, ".git", "hooks", "pre-commit"));
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitResult unanswered = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        HooksAnswer answer = await Commits.SetHooksAnswerAsync(thread, runHooks: false, Token);
        CommitState answered = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, answered.Tree!, Message) { Listed = answered.Listed }, Token)).ShouldBeOfType<Committed>();

        (state.HooksWillRun, state.Hooks).ShouldBe((true, HooksAnswer.NotAsked));
        unanswered.ShouldBe(new CommitRefused(CommitRefusal.HooksNotAnswered));
        (answer, answered.Hooks).ShouldBe((HooksAnswer.Skip, HooksAnswer.Skip));
        committed.Commit.HooksRan.ShouldBeFalse();
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
        Fixture.Column("SELECT json_extract(payload_json, '$.hooks_ran') FROM event WHERE kind = 'commit_made'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Answered_yes_the_hooks_run_and_the_answer_is_kept_for_the_project_across_a_restart()
    {
        _world.MakeRepository();
        _world.MarkerScript("pre-commit", Path.Combine(_world.Repository, ".git", "hooks", "pre-commit"));
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        await Fixture.RestartAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        state.Hooks.ShouldBe(HooksAnswer.Run);
        committed.Commit.HooksRan.ShouldBeTrue();
        committed.Commit.ChangedByHooks.ShouldBeFalse();
        File.Exists(Path.Combine(_world.Markers, "pre-commit")).ShouldBeTrue();
    }

    [Fact]
    public async Task With_no_hook_to_run_the_commit_needs_no_answer_and_runs_none()
    {
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        (state.HooksWillRun, committed.Commit.HooksRan).ShouldBe((false, false));
    }

    [Fact]
    public async Task A_hook_that_stages_more_is_recorded_as_having_changed_the_commit()
    {
        // Risk R-073.
        _world.MakeRepository();
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\necho more >> new.txt\ngit add new.txt\n");
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        committed.Commit.ChangedByHooks.ShouldBeTrue();
        Fixture.Column("SELECT json_extract(payload_json, '$.changed_by_hooks') FROM event WHERE kind = 'commit_made'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task After_a_hook_changed_the_commit_the_files_it_committed_are_not_offered_again()
    {
        // Re-review of stream A (Major): the next commit's files were listed from the reviewed tree, so a file the hook changed
        // and staged was offered for ever, and every attempt was refused NothingToCommit.
        _world.MakeRepository();
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\necho more >> new.txt\ngit add new.txt\n");
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        string worktree = _world.WorkingDirectory(thread);

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        _world.PlainGit(worktree, "status", "--porcelain").ShouldBeEmpty();
        after.Files.ShouldBeEmpty();
        Fixture.Column("SELECT json_extract(payload_json, '$.tree') || ' ' || json_extract(payload_json, '$.reviewed_tree') FROM event WHERE kind = 'commit_made'")
            .ShouldBe([_world.PlainGit(worktree, "rev-parse", "HEAD^{tree}").Trim() + " " + state.Tree]);
    }

    [Fact]
    public async Task After_a_hook_changed_the_commit_a_later_change_is_still_offered()
    {
        _world.MakeRepository();
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\necho more >> new.txt\ngit add new.txt\n");
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "src", "a.txt"), "changed again\n");

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        after.Files.Select(file => file.Path).ShouldBe(["src/a.txt"]);
    }

    [Fact]
    public async Task The_trees_own_hooks_folder_as_it_was_when_the_thread_started_runs()
    {
        // The baseline snapshot records the folder (ADR 0063, point 9), so a project's tracked hooks still run.
        _world.MakeRepository();
        _world.MarkerScript("tracked-hook", Path.Combine(_world.Repository, ".githooks", "pre-commit"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        File.Exists(Path.Combine(_world.Markers, "tracked-hook")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_hook_planted_in_the_trees_hooks_folder_during_the_thread_is_never_run()
    {
        _world.MakeRepository();
        _world.MarkerScript("tracked-hook", Path.Combine(_world.Repository, ".githooks", "pre-commit"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
            _world.MarkerScript("planted-hook", Path.Combine(folder, ".githooks", "commit-msg"));
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync();
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitResult result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

        result.ShouldBe(new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true });
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
    }

    // ADR 0075, amendment 8 (issue #72): "Commit without hooks".

    [Fact]
    public async Task Without_hooks_the_commit_is_made_and_said_and_the_projects_answer_and_the_next_commit_are_as_before()
    {
        ThreadId thread = await HooksChangedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token)).ShouldBeOfType<Committed>();

        (committed.Commit.WithoutHooks, committed.Commit.HooksRan, committed.Commit.WithoutReview).ShouldBe((true, false, false));
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.Hooks, after.LastCommit!.WithoutHooks, after.EarlierCommits).ShouldBe((HooksAnswer.Run, true, 0));
        await using (ThreadView reopened = Fixture.Observe(thread))
        {
            await reopened.WaitForAsync(view => view.Items.OfType<CommitItem>().Any());
            reopened.Items.OfType<CommitItem>().Single().WithoutHooks.ShouldBeTrue();
        }

        await File.WriteAllTextAsync(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "later\n", Token);
        state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token))
            .ShouldBe(new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true });

        // DQ-445: a second commit has one before it.
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token)).ShouldBeOfType<Committed>();
        (await Commits.ReadStateAsync(thread, Token)).EarlierCommits.ShouldBe(1);
    }

    [Fact]
    public async Task Without_hooks_the_review_rule_and_the_tree_are_checked_as_before()
    {
        ThreadId thread = await HooksChangedAsync(Blocked);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token)).ShouldBe(new CommitRefused(CommitRefusal.ReviewRequired));
        await File.WriteAllTextAsync(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "later\n", Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token)).ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));

        (await EventsAsync(thread, EventKinds.CommitMade)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, CommitRefusal.HooksNotChanged)]
    [InlineData(false, CommitRefusal.HooksAnswerChanged)]
    public async Task Hooks_that_did_not_change_are_not_left_out_and_the_two_causes_are_told_apart(bool runs, CommitRefusal cause)
    {
        _world.MakeRepository();
        _world.MarkerScript("tracked-hook", Path.Combine(_world.Repository, ".githooks", "pre-commit"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        ThreadId thread = await ReviewedAsync(Passed, made: true);
        await Commits.SetHooksAnswerAsync(thread, runs, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        CommitResult result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token);

        result.ShouldBe(new CommitRefused(cause));
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
    }

    /// <summary>A reviewed thread whose project's own hooks folder an agent added a hook to, the project's answer being to run them.</summary>
    private async Task<ThreadId> HooksChangedAsync(string verdict)
    {
        _world.MakeRepository();
        _world.MarkerScript("tracked-hook", Path.Combine(_world.Repository, ".githooks", "pre-commit"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
            _world.MarkerScript("planted-hook", Path.Combine(folder, ".githooks", "commit-msg"));
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(verdict));
        ThreadId thread = await StartedAsync();
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        return thread;
    }

    [Theory]
    [InlineData(".gitattributes")]
    [InlineData("src/.gitattributes")]
    [InlineData(".githooks/post-commit")]
    public async Task A_commit_that_touches_the_hooks_folder_or_an_attributes_file_says_so_whatever_the_answer(string path)
    {
        // Infosec re-review of stream A, L-2: git runs these at the next commit or staging, so stream B can flag them.
        _world.MakeRepository();
        Directory.CreateDirectory(Path.Combine(_world.Repository, ".githooks"));
        File.WriteAllText(Path.Combine(_world.Repository, ".githooks", ".keep"), string.Empty);
        _world.Commit("hooks folder");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        ThreadId thread = await WritingAsync(path);
        await Commits.SetHooksAnswerAsync(thread, runHooks: false, Token);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Files.Select(file => file.Path).ShouldContain(path);
        state.TouchesHooksOrAttributes.ShouldBeTrue();
    }

    // --- Feature 0034, AC-10: the panel calls out a change to the project's .saffron/commands.yml

    [Fact]
    public async Task A_commit_that_changes_the_projects_commands_file_says_so()
    {
        _world.MakeRepository();
        ThreadId thread = await WritingAsync(".saffron/commands.yml");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Files.Select(file => file.Path).ShouldContain(".saffron/commands.yml");
        state.TouchesProjectCommands.ShouldBeTrue();
    }

    [Theory]
    [InlineData("sub/.saffron/commands.yml")]
    [InlineData(".saffron/commands.yaml")]
    [InlineData(".saffron/commands.yml.bak")]
    [InlineData(".saffron/other/commands.yml")]
    [InlineData(".Saffron/commands.yml")]
    [InlineData(".saffron/Commands.yml")]
    [InlineData("saffron/commands.yml")]
    [InlineData("commands.yml")]
    public async Task A_commit_that_changes_another_file_of_a_like_name_does_not_say_so(string path)
    {
        _world.MakeRepository();
        ThreadId thread = await WritingAsync(path);

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        state.Files.Select(file => file.Path).ShouldContain(path);
        state.TouchesProjectCommands.ShouldBeFalse();
    }

    [Fact]
    public async Task A_commit_that_renames_the_projects_commands_file_away_says_so()
    {
        _world.MakeRepository();
        Directory.CreateDirectory(Path.Combine(_world.Repository, ".saffron"));
        File.WriteAllText(Path.Combine(_world.Repository, ".saffron", "commands.yml"), "commands:\n  check: make check\n");
        _world.Commit("commands");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.Move(Path.Combine(folder, ".saffron", "commands.yml"), Path.Combine(folder, ".saffron", "old.yml")))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync();

        (await Commits.ReadStateAsync(thread, Token)).TouchesProjectCommands.ShouldBeTrue();
    }

    [Fact]
    public async Task A_commit_that_deletes_the_projects_commands_file_says_so()
    {
        // Review of D1, item 4: a deletion is called out too; the sentence holds for it.
        _world.MakeRepository();
        Directory.CreateDirectory(Path.Combine(_world.Repository, ".saffron"));
        File.WriteAllText(Path.Combine(_world.Repository, ".saffron", "commands.yml"), "commands:\n  check: make check\n");
        _world.Commit("commands");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.Delete(Path.Combine(folder, ".saffron", "commands.yml")))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync();

        (await Commits.ReadStateAsync(thread, Token)).TouchesProjectCommands.ShouldBeTrue();
    }

    [Fact]
    public async Task A_project_in_a_folder_of_its_repository_has_its_commands_file_in_that_folder()
    {
        // The file the project's commands are read from is <project folder>/.saffron/commands.yml, as DefinitionStore reads it.
        _world.MakeRepository();
        string package = Path.Combine(_world.Repository, "pkg");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "README.md"), "package\n");
        _world.Commit("package");
        await _world.StartAsync(package);
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            Directory.CreateDirectory(Path.Combine(folder, ".saffron"));
            File.WriteAllText(Path.Combine(folder, ".saffron", "commands.yml"), "commands:\n  check: make check\n");
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync();

        (await Commits.ReadStateAsync(thread, Token)).TouchesProjectCommands.ShouldBeTrue();
    }

    [Fact]
    public async Task A_commit_of_ordinary_files_does_not_touch_the_projects_commands()
    {
        ThreadId thread = await ReviewedAsync(Passed);

        (await Commits.ReadStateAsync(thread, Token)).TouchesProjectCommands.ShouldBeFalse();
    }

    [Fact]
    public async Task A_commit_of_ordinary_files_touches_no_hooks_or_attributes()
    {
        ThreadId thread = await ReviewedAsync(Passed);

        (await Commits.ReadStateAsync(thread, Token)).TouchesHooksOrAttributes.ShouldBeFalse();
    }

    [Fact]
    public async Task A_commit_is_refused_while_another_thread_works_in_the_same_folder()
    {
        // Risk R-073: My checkout threads share the folder.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync(new Placement(WorkspaceKind.Checkout, null));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        TurnGate hold = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        StartThreadResult other = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Another", new Placement(WorkspaceKind.Checkout, null), Token);
        other.ShouldBeOfType<ThreadStarted>();
        await hold.Reached;

        CommitResult result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);

        hold.Release();
        result.ShouldBe(new CommitRefused(CommitRefusal.AnotherThreadWorking));
    }

    [Fact]
    public async Task A_file_changed_while_the_paths_are_staged_refuses_the_commit_and_leaves_nothing_staged()
    {
        // Risk R-073: the folder is looked at again after staging and before git commits.
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string worktree = _world.WorkingDirectory(thread);
        string before = _world.PlainGit(worktree, "rev-parse", "HEAD");
        Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = () =>
        {
            File.WriteAllText(Path.Combine(worktree, "new.txt"), "changed while staged\n");
            return Task.CompletedTask;
        };

        CommitResult result;
        try
        {
            result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        }
        finally
        {
            Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = null;
        }

        result.ShouldBe(new CommitRefused(CommitRefusal.TreeChanged));
        _world.PlainGit(worktree, "rev-parse", "HEAD").ShouldBe(before);
        _world.PlainGit(worktree, "diff", "--cached", "--name-only").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_turn_in_the_same_folder_waits_until_the_commit_is_done()
    {
        // Infosec re-review of stream A, L-4: the other-thread check holds for the whole commit, not only when it is made.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync(new Placement(WorkspaceKind.Checkout, null));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        TurnGate other = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(other));
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.CommitInFolderAwaited = () => waiting.TrySetResult();
        Task first = Task.CompletedTask;
        Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = async () =>
        {
            (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Another", new Placement(WorkspaceKind.Checkout, null), Token)).ShouldBeOfType<ThreadStarted>();
            first = await Task.WhenAny(waiting.Task, other.Reached);
        };

        CommitResult result;
        try
        {
            result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        }
        finally
        {
            Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = null;
            Fixture.Signals.CommitInFolderAwaited = null;
        }

        first.ShouldBeSameAs(waiting.Task);
        result.ShouldBeOfType<Committed>();
        await other.Reached;
        other.Release();
    }

    [Fact]
    public async Task A_send_that_comes_after_the_first_look_and_before_the_gate_refuses_the_commit()
    {
        // Review of stream A, m1: the Working check again, under the gate.
        ThreadId thread = await ReviewedAsync(Passed);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        TurnGate hold = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold));
        Saffron.Core.Threads.ThreadEngine.BeforeCommitGate.Value = async () =>
        {
            (await _world.Threads.SendAsync(thread, "One more thing", Token)).ShouldBe(SendBlock.None);
            await hold.Reached;
        };

        CommitResult result;
        try
        {
            result = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        }
        finally
        {
            Saffron.Core.Threads.ThreadEngine.BeforeCommitGate.Value = null;
            hold.Release();
        }

        result.ShouldBe(new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.ThreadWorking));
        (await EventsAsync(thread, EventKinds.CommitMade)).ShouldBeEmpty();
    }


    [Fact]
    public async Task A_file_left_untracked_before_the_thread_is_not_offered_after_a_commit()
    {
        // Review of slice 5a stream A: the user's own untracked file is never the thread's to commit, before or after.
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, "mine.txt"), "users own untracked\n");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartedAsync(new Placement(WorkspaceKind.Checkout, null));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        after.Files.ShouldBeEmpty();
    }

    private async Task<ThreadId> ReviewedAsync(string verdict, string workflow = "workflow:flow", AgentOrigin origin = AgentOrigin.EveryProject, bool made = false)
    {
        if (!made)
        {
            _world.MakeRepository();
        }

        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
            File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n");
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(verdict));
        return await StartedAsync(workflow: workflow, origin: origin);
    }

    /// <summary>A thread whose developer writes <paramref name="path"/> and whose reviewer passes; the repository is made.</summary>
    private async Task<ThreadId> WritingAsync(string path)
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            string file = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "* text\n");
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        return await StartedAsync();
    }

    /// <summary>Starts the workflow and waits for Done; its turns are already queued.</summary>
    private async Task<ThreadId> StartedAsync(Placement? placement = null, string workflow = "workflow:flow", AgentOrigin origin = AgentOrigin.EveryProject)
    {
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", placement ?? SnapshotWorld.Worktree, workflow, origin, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        return thread;
    }

    /// <summary>A one-agent thread of the project's own <c>reviewer</c>, which passes on its first turn.</summary>
    private async Task<ThreadId> ProjectReviewerAsync()
    {
        _world.MakeRepository();
        WorkflowFiles.Agent(ProjectRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        return await OneAgentAsync(AgentOrigin.Project);
    }

    private async Task<ThreadId> OneAgentAsync(AgentOrigin origin = AgentOrigin.EveryProject)
    {
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Review it", SnapshotWorld.Worktree, "reviewer", origin, Token);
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
