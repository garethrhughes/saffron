using System.Runtime.Versioning;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// The guard the review of stream A asked for (corrections log: an exact-tree rule is tested against the shipped workflows end
/// to end): each workflow Saffron ships, run to Done in a real repository through the fake provider with every step passing,
/// leaves a tree the default review rule is met for. A step that changes files after the last review, or a report written into
/// the project, fails it. Feature cycle is no longer shipped (ADR 0071): it runs as the tests' own, from the home folder as the
/// owner keeps theirs (<see cref="FeatureCycleFixture"/>), whose workflow and agents the default rule trusts as it does Saffron's.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class ShippedWorkflowReviewTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it.","files_changed":["src/a.txt"],"tests":"passed","touches_security":false,"pr_draft":[]}""";
    private const string Passed = """{"verdict":"pass","summary":"Reviewed: fine.","findings":[]}""";
    private const string Intake = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":false,"privacy_pia":false,"questions":[]}""";
    private const string Architected = """{"summary":"Tokens per theme.","needs_proposal":true,"proposal":["docs/proposals/0001-dark-theme.md"],"has_ui":true,"privacy_pia":"not_needed"}""";
    private const string Approved = """{"verdict":"approved","summary":"Nothing to fix.","findings":[],"exceptions":[]}""";
    private const string Logged = """{"summary":"One decision.","adrs":["docs/decisions/0001-dark-theme.md"]}""";

    private readonly RealGitWorld _world = new();

    public ShippedWorkflowReviewTests()
    {
        _world.Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        _world.Fixture.SaffronRoot = Path.Combine(AppContext.BaseDirectory, "defaults");
        FeatureCycleFixture.CopyInto(Path.Combine(_world.Fixture.HomeDirectory, AppIdentity.GlobalFolderName));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task Build_with_review_run_to_its_publish_stop_leaves_a_tree_its_review_covers()
    {
        // Feature 0035, AC-13: Build with review now ends at its publish step, held with the Commit panel's answers.
        await StartAsync();
        _world.Fixture.Provider.Enqueue(Turn(Built, folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = await RunToRestAsync("build-with-review", AgentOrigin.Saffron);

        CommitState state = await _world.Fixture.Engine.Commits.ReadStateAsync(thread, Token);
        (state.PublishStep, state.HasChanges, state.Review.Met).ShouldBe(("publish", true, true));
    }

    [Fact]
    public async Task Feature_cycle_run_to_done_leaves_a_tree_its_closing_review_covers_with_the_decision_log_in_it()
    {
        await StartAsync();
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Intake));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Architected));
        _world.Fixture.Provider.Enqueue(Turn(Built, folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        // The decision log writes its record after the review rounds: only the closing review covers it.
        _world.Fixture.Provider.Enqueue(Turn(Logged, folder =>
        {
            Directory.CreateDirectory(Path.Combine(folder, "docs", "decisions"));
            File.WriteAllText(Path.Combine(folder, "docs", "decisions", "0001-dark-theme.md"), "# A dark theme\n");
        }));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = await RunToRestAsync("feature-cycle", AgentOrigin.EveryProject);

        CommitState state = await _world.Fixture.Engine.Commits.ReadStateAsync(thread, Token);
        state.Files.Select(file => file.Path).ShouldContain("docs/decisions/0001-dark-theme.md");
        state.Review.Met.ShouldBeTrue();
        state.Review.Reviewers.Single().Review!.Step.ShouldBe("final_review");
    }

    private async Task StartAsync()
    {
        _world.MakeRepository();
        WorkflowFiles.Write(Path.Combine(_world.Repository, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\n");
        _world.Commit("commands");
        await _world.StartAsync();
    }

    private FakeTurn Turn(string returned, Action<string> act) =>
        _world.Acting(act).Emit(new OutputReturned(returned)).Emit(new TurnCompleted());

    /// <summary>
    /// Runs <paramref name="workflow"/> from the root of <paramref name="origin"/> to Done or to a publish stop, accepting each gate
    /// and allowing each check once, as each appears.
    /// </summary>
    private async Task<ThreadId> RunToRestAsync(string workflow, AgentOrigin origin)
    {
        IThreadService threads = _world.Threads;
        StartThreadResult started = await threads.StartAsync(new ProjectSource(_world.ProjectId), "Add a dark theme", SnapshotWorld.Worktree, "workflow:" + workflow, origin, Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _world.Fixture.Observe(thread);
        long answered = 0;
        while (true)
        {
            await view.WaitForAsync(
                seen => seen.Header?.State == ThreadState.Done || seen.Header?.PublishStep is not null || seen.Gate?.RequestSeq > answered || seen.Approval?.RequestSeq > answered,
                refuted: seen => seen.Header?.State is ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null);
            if (view.Gate is { } gate && gate.RequestSeq > answered)
            {
                answered = gate.RequestSeq;
                (await threads.AnswerGateAsync(thread, gate.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
            }
            else if (view.Approval is { } approval && approval.RequestSeq > answered)
            {
                answered = approval.RequestSeq;
                (await threads.AnswerAsync(thread, approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            }
            else
            {
                return thread;
            }
        }
    }
}
