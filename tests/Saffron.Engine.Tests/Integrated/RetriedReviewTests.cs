using System.Runtime.Versioning;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// ADR 0065, point 4: a reviewer that goes on in the session it had, sent only words, may repeat a verdict from memory. Its review counts
/// only for the files that session was given its whole input on. Through the engine, with Saffron's real git in a real repository.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class RetriedReviewTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Passed = """{"verdict":"pass","summary":"Fine."}""";
    private const string Blocked = """{"verdict":"block","summary":"No."}""";
    private const string Publishes = "name: Flow\nsteps:\n  - agent: developer\n  - agent: reviewer\n  - id: publish\n    publish: {}\n";
    private const string Signs = "name: Flow\nsteps:\n  - agent: developer\n  - agent: reviewer\n  - id: sign\n    gate: {}\n";

    private const string Loops = """
        name: Flow
        steps:
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 3
              steps:
                - agent: developer
                - agent: reviewer
                  context: CONTEXT
          - id: publish
            publish: {}
        """;

    private readonly RealGitWorld _world;

    private InterceptingStore? _store;

    public RetriedReviewTests()
    {
        _world = new RealGitWorld(wrapStore: store => _store = new InterceptingStore(store));
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private ICommitService Commits => Fixture.Engine.Commits;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Theory]
    [InlineData(true, ReviewerStatus.ChangedSinceReview)]
    [InlineData(false, ReviewerStatus.Passed)]
    public async Task At_a_publish_step_a_pass_repeated_after_an_end_that_was_not_saved_counts_only_for_the_files_it_was_given(bool changed, ReviewerStatus status)
    {
        ThreadId thread = await UnsavedPassAsync(Publishes);
        await ChangeAsync(thread, changed);

        await RepeatsAsync(thread, Passed, seen => seen.Header?.PublishStep == "publish");

        await StandsAsync(thread, status);
        (await Commits.ReadStateAsync(thread, Token)).PublishStep.ShouldBe("publish");
    }

    [Theory]
    [InlineData(true, ReviewerStatus.ChangedSinceReview)]
    [InlineData(false, ReviewerStatus.Passed)]
    public async Task In_the_Commit_panel_a_pass_repeated_after_a_question_that_was_not_saved_counts_only_for_the_files_it_was_given(bool changed, ReviewerStatus status)
    {
        ThreadId thread = await UnsavedPassAsync(Signs);
        await ChangeAsync(thread, changed);

        await RepeatsAsync(thread, Passed, seen => seen.Gate is not null);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await StandsAsync(thread, status);
    }

    /// <summary>Killed or stopped after its session began, it goes on in it; stopped before, it is given everything again.</summary>
    [Theory]
    [InlineData("killed", true, ReviewerStatus.ChangedSinceReview)]
    [InlineData("killed", false, ReviewerStatus.Passed)]
    [InlineData("stopped", true, ReviewerStatus.ChangedSinceReview)]
    [InlineData("stopped", false, ReviewerStatus.Passed)]
    [InlineData("stopped before its session", true, ReviewerStatus.Passed)]
    public async Task An_interrupted_reviewers_review_counts_only_for_the_files_its_session_was_given(string how, bool changed, ReviewerStatus status)
    {
        ThreadId thread = await InterruptedAsync(Publishes, how);
        await ChangeAsync(thread, changed);

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await (how == "killed" ? _world.Threads.RetryAsync(thread, note: null, Token) : _world.Threads.SendAsync(thread, "Go on", Token))).ShouldBe(SendBlock.None);
        await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");

        await StandsAsync(thread, status);
    }

    /// <summary>A change put back before the retry's end: the reviewer went on while the files were others, so it is not counted.</summary>
    [Fact]
    public async Task A_change_put_back_does_not_make_a_repeated_pass_count()
    {
        ThreadId thread = await UnsavedPassAsync(Publishes);
        await ChangeAsync(thread, changed: true);
        await FailsAsync(thread);
        File.Delete(Path.Combine(_world.WorkingDirectory(thread), "later.txt"));

        await RepeatsAsync(thread, Passed, seen => seen.Header?.PublishStep == "publish");

        await StandsAsync(thread, ReviewerStatus.ChangedSinceReview);
    }

    [Fact]
    public async Task A_later_rounds_reviewer_that_continues_its_session_is_given_its_values_again_and_counts()
    {
        await StartFlowAsync(Loops.Replace("CONTEXT", "continue", StringComparison.Ordinal));
        EnqueueChange("TWO");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        EnqueueChange("THREE");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = await StartAsync();
        await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");

        Fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
        await StandsAsync(thread, ReviewerStatus.Passed);
    }

    /// <summary>In round 2, interrupted, then sent only words with the files as they were.</summary>
    /// <remarks>
    /// "fresh": the session is round 2's own. "continue": the session is round 1's, and has round 2's values only when it is known to have
    /// begun on them; one that is known never to have had them is sent them with the message.
    /// </remarks>
    [Theory]
    [InlineData("fresh", "stopped", ReviewerStatus.Passed)]
    [InlineData("fresh", "killed", ReviewerStatus.Passed)]
    [InlineData("continue", "stopped", ReviewerStatus.Passed)]
    [InlineData("continue", "stopped before its session", ReviewerStatus.Passed)]
    [InlineData("continue", "killed", ReviewerStatus.NotReviewed)]
    public async Task A_later_rounds_reviewer_that_was_interrupted_counts_only_when_its_session_had_that_round(string context, string how, ReviewerStatus status)
    {
        await StartFlowAsync(Loops.Replace("CONTEXT", context, StringComparison.Ordinal));
        EnqueueChange("TWO");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        EnqueueChange("THREE");
        ThreadId thread = await InterruptAsync(how);

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await _world.Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");

        string sent = Fixture.Provider.Requests[^1].AfterPreamble();
        (sent == "Go on").ShouldBe(how != "stopped before its session");
        sent.ShouldEndWith("Go on");
        await StandsAsync(thread, status);
    }

    /// <summary>Round 2's reviewer, whose session is round 1's, had not begun when the thread stopped: a message begins it, with its values.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("restart")]
    [InlineData("kill")]
    public async Task A_message_that_begins_a_later_rounds_reviewer_gives_it_that_rounds_values_and_its_review_counts(string then)
    {
        await StartFlowAsync(Loops.Replace("CONTEXT", "continue\n          with:\n            diff: thread.diff", StringComparison.Ordinal));
        EnqueueChange("TWO");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTHREE\n")).Emit(new OutputReturned(Built))
            .Host((_, _) => Fixture.Secrets.DeleteAsync(Fixture.Provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None))
            .Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await RestsAsync(thread, seen => seen.Header?.State == ThreadState.Stopped);
        await Commits.ReadStateAsync(thread, Token);
        Fixture.Secrets.Put(Fixture.Provider.CredentialKind.Key, EngineFixture.SeededToken);
        await (then switch { "restart" => Fixture.RestartAsync(), "kill" => Fixture.StartAfterAKillAsync(), _ => Task.CompletedTask });

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await _world.Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");

        Fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
        string sent = Fixture.Provider.Requests[^1].AfterPreamble();
        sent.ShouldContain("+THREE");
        sent.ShouldEndWith("Change it\n\nGo on");
        await StandsAsync(thread, ReviewerStatus.Passed);
    }

    /// <summary>An older build did not record what a retried step was sent. A step that was not retried counts as it did.</summary>
    [Theory]
    [InlineData(true, ReviewerStatus.NotReviewed)]
    [InlineData(false, ReviewerStatus.Passed)]
    public async Task In_a_thread_of_an_older_build_a_retried_review_does_not_count(bool retried, ReviewerStatus status)
    {
        ThreadId thread;
        if (retried)
        {
            thread = await UnsavedPassAsync(Publishes);
            await RepeatsAsync(thread, Passed, seen => seen.Header?.PublishStep == "publish");
        }
        else
        {
            await StartFlowAsync(Publishes);
            EnqueueChange("TWO");
            Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
            thread = await StartAsync();
            await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");
        }

        await StandsAsync(thread, ReviewerStatus.Passed);
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.resumed', '$.session_began') WHERE kind IN ('step_started', 'step_finished')");
        await Fixture.StartAsync();

        await StandsAsync(thread, status);
    }

    /// <summary>A reply asked for again is the same turn, in the session that was given everything.</summary>
    [Fact]
    public async Task A_reply_asked_for_again_counts()
    {
        await StartFlowAsync(Publishes);
        EnqueueChange("TWO");
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"other":1}"""));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = await StartAsync();
        await RestsAsync(thread, seen => seen.Header?.PublishStep == "publish");

        await StandsAsync(thread, ReviewerStatus.Passed);
    }

    /// <summary>The first turn's end was never stored; the second is still not the thread's first.</summary>
    [Fact]
    public async Task In_an_agents_own_thread_a_turn_after_one_whose_end_was_not_saved_is_not_its_first()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        RefuseThePass(times: 1);
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")).Emit(new OutputReturned(Passed)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Review it", SnapshotWorld.Worktree, "reviewer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await RestsAsync(thread, seen => seen.Header?.State == ThreadState.Done);
        await ChangeAsync(thread, changed: true);

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await _world.Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Items.OfType<ReturnedItem>().Any() && seen.Header?.State == ThreadState.Done);
        }

        await StandsAsync(thread, ReviewerStatus.NotReviewed);
    }

    private async Task StandsAsync(ThreadId thread, ReviewerStatus status)
    {
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        state.Unavailable.ShouldBe(CommitUnavailable.None);
        (state.Review.Reviewers.Single().Status, state.Review.Met).ShouldBe((status, status == ReviewerStatus.Passed));
        if (status != ReviewerStatus.Passed)
        {
            (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, "Change a") { Listed = state.Listed }, Token)).ShouldBeOfType<CommitRefused>().Reason.ShouldBe(CommitRefusal.ReviewRequired);
        }
    }

    /// <summary>The reviewer passed the developer's change, and the end that says so was not saved: Failed, with Retry.</summary>
    private async Task<ThreadId> UnsavedPassAsync(string flow)
    {
        await StartFlowAsync(flow);
        RefuseThePass(times: 1);
        EnqueueChange("TWO");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync();
        await RestsAsync(thread, seen => seen.Header?.State == ThreadState.Failed && seen.Failure is not null);
        return thread;
    }

    private void RefuseThePass(int times) => _store!.FailWrite = command =>
        command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepFinished && op.Event.PayloadJson.Contains("\"verdict\"", StringComparison.Ordinal)) && times-- > 0;

    private async Task<ThreadId> InterruptedAsync(string flow, string how)
    {
        await StartFlowAsync(flow);
        EnqueueChange("TWO");
        return await InterruptAsync(how);
    }

    /// <summary>Starts the thread, whose next turn after those queued is the reviewer's, and interrupts that one.</summary>
    private async Task<ThreadId> InterruptAsync(string how)
    {
        TurnGate hold = new();
        Fixture.Provider.Enqueue((how == "stopped before its session" ? new FakeTurn() : new FakeTurn().Session()).Wait(hold));
        ThreadId thread = await StartAsync();
        await hold.Reached.WaitAsync(Patience.Limit, Token);
        if (how == "killed")
        {
            await Fixture.StartAfterAKillAsync();
            await RestsAsync(thread, seen => seen.Header?.State == ThreadState.Failed);
        }
        else
        {
            await _world.Threads.PauseAsync(thread, Token);
            await RestsAsync(thread, seen => seen.Header?.State == ThreadState.Stopped);
        }

        return thread;
    }

    private async Task ChangeAsync(ThreadId thread, bool changed)
    {
        // The snapshot of the turn's end comes first, or it would show the change as the turn's own.
        await Commits.ReadStateAsync(thread, Token);
        if (changed)
        {
            await File.WriteAllTextAsync(Path.Combine(_world.WorkingDirectory(thread), "later.txt"), "later\n", Token);
        }
    }

    private async Task FailsAsync(ThreadId thread)
    {
        Fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, "failed")));
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RestsAsync(thread, seen => seen.Failure?.Kind == RunErrorKind.RunFailed);
        await Commits.ReadStateAsync(thread, Token);
    }

    /// <summary>Retry, which goes on in the reviewer's session with the fixed text only.</summary>
    private async Task RepeatsAsync(ThreadId thread, string verdict, Func<ThreadView, bool> rests)
    {
        Fixture.Provider.Enqueue(FakeTurn.Returning(verdict));
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RestsAsync(thread, rests);
        Fixture.Provider.Requests[^1].AfterPreamble().ShouldBe(ThreadEngine.RetryText);
    }

    private async Task RestsAsync(ThreadId thread, Func<ThreadView, bool> rests)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(rests);
    }

    private void EnqueueChange(string word) =>
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), $"one\n{word}\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));

    private async Task StartFlowAsync(string flow)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), flow);
        _world.MakeRepository();
        await _world.StartAsync();
    }

    private async Task<ThreadId> StartAsync() =>
        (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
}
