using System.Runtime.Versioning;
using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;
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
/// Feature 0035 (slice 5b): a workflow's <c>publish</c> step and the push, through the engine, against a real SQLite file, the
/// fake provider and Saffron's real git in a real repository, with a bare repository in the same temporary folder as its remote.
/// Never a real network. Git's <c>file</c> protocol is allowed in the test home's own configuration only, never by Saffron.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class PublishTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Passed = """{"verdict":"pass","summary":"Fine."}""";
    private const string Message = "Change a\n\nWhy it changed.";
    private const string Nothing = """{"committed":false,"commit":null,"pushed":false,"remote":null,"branch":null,"without_hooks":false,"opened":false,"pull_request":null}""";

    private readonly RealGitWorld _world;

    private InterceptingStore? _store;

    public PublishTests()
    {
        _world = new RealGitWorld(wrapStore: store => _store = new InterceptingStore(store));
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Published
            steps:
              - agent: developer
              - agent: reviewer
              - id: publish
                publish: {}
              - if: publish.pushed == true
                steps:
                  - agent: reviewer
            """);
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private ICommitService Commits => Fixture.Engine.Commits;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Remote => Path.Combine(_world.Root, "origin.git");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // AC-1: the stop.

    /// <summary>Issue #67: nothing was pushed or committed, and Retry holds the thread at the step again.</summary>
    [Fact]
    public async Task A_stop_that_is_not_saved_fails_the_thread_and_Retry_stops_there_again()
    {
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.Reason == ThreadStateReason.HeldPublish);
        EnqueueChangeAndPass();
        ThreadId thread = await StartAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed && seen.Failure is not null);

        (view.Failure!.Kind, view.Failure.CanRetry, view.Header!.PublishStep).ShouldBe((RunErrorKind.StorageFailed, true, null));

        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Header?.PublishStep == "publish");
        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Done);
        PublishOutcomes().ShouldBe(["failed", "completed"]);
    }

    /// <summary>The stop was refused and the thread not yet failed: an answer there would begin a step that the failure then ends over.</summary>
    [Fact]
    public async Task No_answer_is_taken_between_a_stop_that_is_not_saved_and_the_failure()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Published\nsteps:\n  - agent: developer\n  - agent: reviewer\n  - id: publish\n    publish: {}\n  - agent: reviewer\n    id: after\n");
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.Reason == ThreadStateReason.HeldPublish);
        List<SendBlock> answers = [];
        Func<ThreadId, CancellationToken, Task<SendBlock>>[] answer = [Commits.FinishWithoutPublishingAsync, Commits.StopAtPublishAsync];
        TaskCompletionSource<ThreadId> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.BeforeEndMadeAgain = async () =>
        {
            Fixture.Signals.BeforeEndMadeAgain = null;
            ThreadId held = await started.Task;
            foreach (Func<ThreadId, CancellationToken, Task<SendBlock>> give in answer)
            {
                answers.Add(await give(held, Token).WaitAsync(Patience.Limit, Token));
            }
        };
        EnqueueChangeAndPass();
        ThreadId thread = await StartAsync();
        started.SetResult(thread);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed && seen.Failure is not null);

        answers.ShouldBe([SendBlock.ThreadBusy, SendBlock.ThreadBusy]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'after'").ShouldBe(["0"]);
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Header?.PublishStep == "publish");
    }

    [Fact]
    public async Task A_workflow_reaching_publish_with_changes_stops_needing_the_user_at_that_step()
    {
        ThreadId thread = await HeldAsync();

        CommitState state = await Commits.ReadStateAsync(thread, Token);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.PublishStep is not null);

        (view.Header!.State, view.Header.Reason, view.Header.PublishStep, view.Header.CanPause).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.HeldPublish, "publish", false));
        (state.PublishStep, state.HasChanges, state.PushOn).ShouldBe(("publish", true, false));
        (state.Push.Unavailable, state.Push.Remote, state.Push.SomethingToPush).ShouldBe((PushUnavailable.None, "origin", true));
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'").ShouldBe(["0"]);
    }

    // Feature 0037, AC-14: the stop's notification, and what each answer does to it.

    [Fact]
    public async Task The_stop_sends_needs_you_and_finishing_without_publishing_sends_finished_in_its_place()
    {
        ThreadId thread = await HeldAsync();
        await Fixture.Notifier.SentAsync(1, Token);
        Fixture.Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);

        await Commits.FinishWithoutPublishingAsync(thread, Token);

        Fixture.Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.NeedsYou, NotificationKind.Finished]);
        Fixture.Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
    }

    [Fact]
    public async Task Stop_at_the_stop_takes_its_notification_away_and_sends_none()
    {
        ThreadId thread = await HeldAsync();
        await Fixture.Notifier.SentAsync(1, Token);

        await Commits.StopAtPublishAsync(thread, Token);

        Fixture.Notifier.Sent.Count.ShouldBe(1);
        Fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_thread_held_at_publish_is_held_there_again_after_a_restart_and_can_be_answered()
    {
        ThreadId thread = await HeldAsync();

        await Fixture.RestartAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        SendBlock finished = await Commits.FinishWithoutPublishingAsync(thread, Token);

        state.PublishStep.ShouldBe("publish");
        finished.ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Done);
        PublishOutputOf().ShouldBe(Nothing);
    }

    // AC-2: the answers.

    [Fact]
    public async Task A_commit_at_the_stop_completes_the_step_with_what_was_committed_and_the_workflow_goes_on()
    {
        ThreadId thread = await HeldAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        await WaitForStateAsync(thread, ThreadState.Done);
        committed.Push.ShouldBeNull();
        JsonElement output = JsonElement.Parse(PublishOutputOf());
        (output.GetProperty("committed").GetBoolean(), output.GetProperty("commit").GetString(), output.GetProperty("pushed").GetBoolean(), output.GetProperty("branch").GetString())
            .ShouldBe((true, committed.Commit.Commit, false, committed.Commit.Branch));
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
    }

    [Fact]
    public async Task Commit_and_push_at_the_stop_pushes_the_branch_records_it_and_completes_the_step()
    {
        ThreadId thread = await HeldAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        PushMade push = committed.Push.ShouldBeOfType<BranchPushed>().Push;
        (push.Remote, push.Branch, push.DestinationBranch, push.Commit, push.HooksRan, push.SetUpstream)
            .ShouldBe(("origin", committed.Commit.Branch, committed.Commit.Branch, committed.Commit.Commit, false, true));
        RemoteTip(committed.Commit.Branch).ShouldBe(committed.Commit.Commit);
        await WaitForStateAsync(thread, ThreadState.Done);

        // AC-2: the condition after the step read pushed: true, so the second reviewer ran.
        Fixture.Provider.Requests.Count.ShouldBe(3);
        JsonElement output = JsonElement.Parse(PublishOutputOf());
        (output.GetProperty("pushed").GetBoolean(), output.GetProperty("remote").GetString(), output.GetProperty("commit").GetString()).ShouldBe((true, "origin", committed.Commit.Commit));
    }

    [Fact]
    public async Task A_push_is_recorded_as_one_event_with_no_url_and_shown_as_its_row_live_and_when_opened_again()
    {
        // AC-11 and DQ-245.
        ThreadId thread = await HeldAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed;
        await using (ThreadView live = Fixture.Observe(thread))
        {
            await live.WaitForAsync(seen => seen.Header?.PublishStep is not null);
            committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
            await live.WaitForAsync(seen => seen.Items.OfType<PushItem>().Any());
            PushItem item = live.Items.OfType<PushItem>().Single();
            (item.Remote, item.Destination).ShouldBe(("origin", committed.Commit.Branch));
        }

        StoredEvent pushed = (await EventsAsync(thread, EventKinds.BranchPushed)).Single();
        BranchPushedPayload payload = JsonSerializer.Deserialize(pushed.PayloadJson, EventJson.Default.BranchPushedPayload)!;
        payload.ShouldBe(new BranchPushedPayload("origin", committed.Commit.Branch, committed.Commit.Branch, committed.Commit.Commit, HooksRan: false, SetUpstream: true));
        pushed.PayloadJson.ShouldNotContain(Remote);
        pushed.PayloadJson.ShouldNotContain("file:");

        await WaitForStateAsync(thread, ThreadState.Done);
        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForStateAsync(ThreadState.Done);
        PushItem row = reopened.Items.OfType<PushItem>().Single();
        (row.Remote, row.Destination, row.ShortCommit, row.SetUpstream).ShouldBe(("origin", committed.Commit.Branch, committed.Commit.Commit[..7], true));
    }

    [Fact]
    public async Task A_pushs_event_log_line_holds_the_remote_short_commit_hooks_and_upstream_and_never_a_url_or_branch()
    {
        // AC-11 and AC-14 (review of stream C, Major 4): exactly these fields, as SnapshotMomentTests and TurnTests assert theirs.
        ThreadId thread = await HeldAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
        committed.Push.ShouldBeOfType<BranchPushed>();

        EventLogBatch log = await TurnTests.FirstAsync(Fixture.Engine.Threads.ObserveEventLogAsync(thread, 200, Token));

        EventLogRow pushed = log.Rows.Single(row => row.Kind == EventKinds.BranchPushed);
        pushed.Fields.ShouldBe(
        [
            new EventLogField("remote", "origin"),
            new EventLogField("commit", committed.Commit.Commit[..12]),
            new EventLogField("hooks_ran", "false"),
            new EventLogField("set_upstream", "true"),
        ]);
        pushed.Fields.ShouldAllBe(field => !field.Value.Contains(Remote) && !field.Value.Contains(committed.Commit.Branch));
    }

    [Fact]
    public async Task A_push_refused_after_a_commit_reports_the_commit_and_the_refusal_and_leaves_the_stop()
    {
        ThreadId thread = await HeldAsync();
        StandInExecutable.Write(Path.Combine(Remote, "hooks", "pre-receive"), "#!/bin/sh\nexit 1\n");
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeOfType<PushRefused>().Reason.ShouldBe(PushRefusal.RejectedRemote);
        _world.PlainGit(_world.WorkingDirectory(thread), "rev-parse", "HEAD").Trim().ShouldBe(committed.Commit.Commit);
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
        (await EventsAsync(thread, EventKinds.BranchPushed)).ShouldBeEmpty();
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.PublishStep, after.HasChanges, after.Push.SomethingToPush).ShouldBe(("publish", false, true));
    }

    [Fact]
    public async Task Push_alone_at_the_stop_pushes_what_was_committed_and_completes_the_step()
    {
        // AC-2 and AC-10: a commit whose push was refused, then Push once the remote takes it.
        ThreadId thread = await HeldAsync();
        string hook = Path.Combine(Remote, "hooks", "pre-receive");
        StandInExecutable.Write(hook, "#!/bin/sh\nexit 1\n");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
        File.Delete(hook);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);

        pushed.ShouldBeOfType<BranchPushed>().Push.Commit.ShouldBe(committed.Commit.Commit);
        RemoteTip(committed.Commit.Branch).ShouldBe(committed.Commit.Commit);
        await WaitForStateAsync(thread, ThreadState.Done);
        JsonElement output = JsonElement.Parse(PublishOutputOf());
        (output.GetProperty("committed").GetBoolean(), output.GetProperty("pushed").GetBoolean()).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_push_naming_a_commit_the_branch_has_moved_from_is_refused_and_sends_nothing()
    {
        ThreadId thread = await HeldAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, new string('0', 40)), Token);

        pushed.ShouldBe(new PushRefused(PushRefusal.BranchMoved));
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
    }

    [Theory]
    [InlineData("remote")]
    [InlineData("branch")]
    [InlineData("destination")]
    [InlineData("host")]
    [InlineData("folder")]
    public async Task A_push_that_would_go_elsewhere_than_the_panel_showed_is_refused_and_sends_nothing(string part)
    {
        ThreadId thread = await HeldAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        PushShown now = state.Push.Shown;
        PushShown shown = part switch
        {
            "remote" => now with { Remote = "upstream" },
            "branch" => now with { Branch = "other" },
            "destination" => now with { DestinationBranch = "other" },
            "host" => now with { Host = "host.invalid" },
            _ => now with { LocalFolder = !now.LocalFolder },
        };

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true, PushShown = shown }, Token)).ShouldBeOfType<Committed>();
        PushResult alone = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit) { Shown = shown }, Token);

        (committed.Push, alone).ShouldBe((new PushRefused(PushRefusal.DestinationChanged), new PushRefused(PushRefusal.DestinationChanged)));
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
        (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit) { Shown = now }, Token)).ShouldBeOfType<BranchPushed>();
    }

    [Fact]
    public async Task Finish_without_publishing_completes_the_step_with_nothing_committed_or_pushed()
    {
        ThreadId thread = await HeldAsync();

        SendBlock finished = await Commits.FinishWithoutPublishingAsync(thread, Token);

        finished.ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Done);
        PublishOutputOf().ShouldBe(Nothing);
        (await Commits.ReadStateAsync(thread, Token)).HasChanges.ShouldBeTrue();
    }

    [Fact]
    public async Task Stop_at_the_stop_stops_the_thread_at_the_step()
    {
        ThreadId thread = await HeldAsync();

        SendBlock stopped = await Commits.StopAtPublishAsync(thread, Token);

        stopped.ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Stopped);
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'")
            .ShouldBe(["interrupted"]);
        (await Commits.ReadStateAsync(thread, Token)).PublishStep.ShouldBeNull();
    }

    [Fact]
    public async Task Stopped_at_the_stop_the_thread_says_the_user_stopped_it()
    {
        ThreadId thread = await HeldAsync();
        (await Commits.StopAtPublishAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Stopped);

        await AllThreadsRows.SaysWhoStoppedItAsync(Fixture, thread, byUser: true, Token);
    }

    [Fact]
    public async Task Stopped_after_the_stop_because_the_next_step_cannot_start_the_thread_does_not_say_the_user_did()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Published\nsteps:\n  - agent: developer\n  - agent: reviewer\n  - id: publish\n    publish: {}\n  - agent: reviewer\n    id: after\n");
        ThreadId thread = await HeldAsync();
        await Fixture.Secrets.DeleteAsync(Fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);
        await Commits.FinishWithoutPublishingAsync(thread, Token);
        await WaitForStateAsync(thread, ThreadState.Stopped);

        // DQ-438 (H-S1): the stop's own Needs you is gone, and this one is for the thread that can't go on.
        await Fixture.Notifier.SentAsync(2, Token);
        Fixture.Notifier.Sent.Select(sent => (sent.Thread, sent.Kind)).ShouldBe([(thread, NotificationKind.NeedsYou), (thread, NotificationKind.NeedsYou)]);
        Fixture.Notifier.Showing.ShouldHaveSingleItem().Id.ShouldBe(Fixture.Notifier.Sent[1].Id);
        await AllThreadsRows.SaysWhoStoppedItAsync(Fixture, thread, byUser: false, Token);
        Fixture.Notifier.Sent.Count.ShouldBe(2);
    }

    [Fact]
    public async Task An_answer_when_the_thread_is_not_held_at_publish_is_refused()
    {
        ThreadId thread = await HeldAsync();
        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Done);

        (await Commits.FinishWithoutPublishingAsync(thread, Token), await Commits.StopAtPublishAsync(thread, Token)).ShouldBe((SendBlock.ThreadBusy, SendBlock.ThreadBusy));
    }

    [Fact]
    public async Task A_push_and_its_refusal_are_logged_by_code_and_remote_name_never_the_url_the_branch_or_gits_words()
    {
        // AC-14. The remote's hook prints a canary, which git passes on as the remote's words.
        const string Canary = "remote-words-canary-6c1e";
        ThreadId thread = await HeldAsync();
        string hook = Path.Combine(Remote, "hooks", "pre-receive");
        StandInExecutable.Write(hook, $"#!/bin/sh\necho {Canary} >&2\nexit 1\n");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
        File.Delete(hook);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token)).ShouldBeOfType<BranchPushed>();
        await WaitForStateAsync(thread, ThreadState.Done);

        await Fixture.CloseAsync();
        string logs = string.Concat(Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        logs.ShouldContain("Branch not pushed");
        logs.ShouldContain("Branch pushed to remote");
        logs.ShouldNotContain(Canary);
        logs.ShouldNotContain(Remote);
        logs.ShouldNotContain(committed.Commit.Branch);
    }

    // AC-3 and AC-10: nothing to commit, yet something for the user to see; the thread holds, never skips.

    [Fact]
    public async Task With_nothing_to_commit_and_the_branch_ahead_of_its_remote_the_thread_holds()
    {
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        _world.Commit("ahead");

        CommitState state = await HeldWithNothingToCommitAsync();

        (state.HasChanges, state.Push.Unavailable, state.Push.SomethingToPush).ShouldBe((false, PushUnavailable.None, true));
    }

    [Fact]
    public async Task With_nothing_to_commit_and_several_remotes_none_of_them_the_upstream_the_thread_holds()
    {
        _world.MakeRepository();
        foreach (string name in new[] { "first", "second" })
        {
            _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Path.Combine(_world.Root, name + ".git"));
            _world.PlainGit(_world.Repository, "remote", "add", name, Path.Combine(_world.Root, name + ".git"));
        }

        CommitState state = await HeldWithNothingToCommitAsync();

        (state.HasChanges, state.Push.Unavailable).ShouldBe((false, PushUnavailable.SeveralRemotes));
    }

    [Fact]
    public async Task With_nothing_to_commit_and_an_upstream_of_another_name_the_thread_holds()
    {
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main:elsewhere");

        CommitState state = await HeldWithNothingToCommitAsync();

        (state.HasChanges, state.Push.Unavailable).ShouldBe((false, PushUnavailable.UpstreamNameDiffers));
    }

    [Fact]
    public async Task In_the_Scratchpad_the_step_is_skipped_as_nothing_to_publish()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = (await _world.Threads.StartAsync(new ScratchpadSource(), "Change it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.Header?.State == ThreadState.Done,
            refuted: seen => seen.Header?.State is ThreadState.NeedsYou or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null);
        Fixture.Column("SELECT json_extract(payload_json, '$.skipped') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'")
            .ShouldBe(["nothing_to_publish"]);
    }

    // AC-2: the answers' edges.

    [Fact]
    public async Task An_answer_given_before_the_stop_is_saved_is_refused_and_the_step_stays_open()
    {
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.Reason == ThreadStateReason.HeldPublish))
            {
                return null;
            }

            _store.HoldWrite = null;
            reached.SetResult();
            return held.Task;
        };
        EnqueueChangeAndPass();
        ThreadId thread = await StartAsync();
        await reached.Task.WaitAsync(Patience.Limit, Token);

        SendBlock finished;
        SendBlock stopped;
        try
        {
            // Without the guard the answer is taken and waits behind the held write: the wait runs out red.
            finished = await Commits.FinishWithoutPublishingAsync(thread, Token).WaitAsync(Patience.Limit, Token);
            stopped = await Commits.StopAtPublishAsync(thread, Token).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            held.SetResult();
        }

        (finished, stopped).ShouldBe((SendBlock.ThreadBusy, SendBlock.ThreadBusy));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'").ShouldBe(["0"]);
    }

    [Theory]
    [InlineData("handed over")]
    [InlineData("on its way")]
    public async Task An_answer_whose_write_throws_what_no_catch_names_leaves_the_stop_and_can_be_given_again(string when)
    {
        // Issue #56: the step after the stop begins with the answer; a thread left working with no turn would keep its slot and hold up the quit.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Published\nsteps:\n  - agent: developer\n  - agent: reviewer\n  - id: publish\n    publish: {}\n  - agent: reviewer\n    id: after\n");
        ThreadId thread = await HeldAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Working))
            {
                return null;
            }

            _store.HoldWrite = null;
            return when == "handed over" ? throw new TimeoutException() : Task.FromException(new TimeoutException());
        };

        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.NotSaved);

        (await Commits.ReadStateAsync(thread, Token)).PublishStep.ShouldBe("publish");
        TurnGate other = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(other).Emit(new TurnCompleted()));
        ThreadId working = await Fixture.StartThreadAsync("Takes the one slot");
        await other.Reached.WaitAsync(Patience.Limit, Token);
        other.Release();
        await WaitForStateAsync(working, ThreadState.Done);

        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Done);
        PublishOutputOf().ShouldBe(Nothing);
        Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}' AND kind = 'step_started'").ShouldBe(["4"]);

        // The stop's end is written under the execution that began it, which the answer put back.
        string Execution(string kind) => Fixture.Column($"SELECT step_execution_id FROM event WHERE thread_id = '{thread.Value}' AND kind = '{kind}' AND json_extract(payload_json, '$.step') = 'publish'").ShouldHaveSingleItem();
        Execution("step_finished").ShouldBe(Execution("step_started"));
    }

    [Fact]
    public async Task Stopped_at_publish_then_run_again_the_thread_holds_at_publish_once_more()
    {
        ThreadId thread = await HeldAsync();
        (await Commits.StopAtPublishAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Stopped);

        SendBlock again = await _world.Threads.RetryAsync(thread, note: null, Token);

        again.ShouldBe(SendBlock.None);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.Header?.PublishStep == "publish",
            refuted: seen => seen.Header?.State is ThreadState.Done or ThreadState.Failed ? $"Came to rest as {seen.Header.State}." : null);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'publish'").ShouldBe(["2"]);
    }

    [Fact]
    public async Task A_commit_made_before_the_step_began_is_not_what_the_step_committed()
    {
        // The commit is made while the thread is stopped at the step; Run it again begins the step anew, after it.
        ThreadId thread = await HeldAsync();
        (await Commits.StopAtPublishAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Stopped);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header?.PublishStep == "publish");
        }

        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);

        await WaitForStateAsync(thread, ThreadState.Done);
        Fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish' AND json_extract(payload_json, '$.outcome') = 'completed'")
            .ShouldBe([Nothing]);
    }

    [Fact]
    public async Task While_a_push_runs_a_second_push_is_refused_as_working()
    {
        // The user's pre-push hook says it has started through one pipe, then waits on another the test opens to let it go.
        _world.MakeRepository();
        string started = Path.Combine(_world.Root, "started.fifo");
        string release = Path.Combine(_world.Root, "release.fifo");
        MakeFifo(started);
        MakeFifo(release);
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{release}' > /dev/null\nexit 0\n");
        ThreadId thread = await HeldAsync(made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        // The commit at the stop ended the step and the thread is done; the push is the user's next press.
        await WaitForStateAsync(thread, ThreadState.Done);
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);

        PushResult second;
        try
        {
            second = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        }

        second.ShouldBe(new PushRefused(PushRefusal.ThreadWorking));
        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
    }

    [Fact]
    public async Task At_the_stop_finish_and_stop_are_refused_while_a_push_runs()
    {
        _world.MakeRepository();
        string started = Path.Combine(_world.Root, "started.fifo");
        string release = Path.Combine(_world.Root, "release.fifo");
        MakeFifo(started);
        MakeFifo(release);
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{release}' > /dev/null\nexit 0\n");
        string hook = Path.Combine(Remote, "hooks", "pre-receive");
        ThreadId thread = await HeldAsync(made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);

        // A refused push leaves the commit made and the stop in place; the user's next push is the one that waits.
        StandInExecutable.Write(hook, "#!/bin/sh\nexit 1\n");
        CommitState looked = await Commits.ReadStateAsync(thread, Token);
        Task<CommitResult> committing = Commits.CommitAsync(new CommitRequest(thread, looked.Tree!, Message) { Listed = looked.Listed, Push = true }, Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);
        await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        Committed committed = (await committing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<Committed>();
        committed.Push.ShouldBeOfType<PushRefused>();
        File.Delete(hook);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);

        SendBlock finished;
        SendBlock stopped;
        try
        {
            finished = await Commits.FinishWithoutPublishingAsync(thread, Token).WaitAsync(Patience.Limit, Token);
            stopped = await Commits.StopAtPublishAsync(thread, Token).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        }

        (finished, stopped).ShouldBe((SendBlock.ThreadBusy, SendBlock.ThreadBusy));
        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
        await WaitForStateAsync(thread, ThreadState.Done);
        JsonElement output = JsonElement.Parse(PublishOutputOf());
        output.GetProperty("pushed").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_push_whose_record_the_store_refused_is_flushed_and_shows_no_row()
    {
        // AC-11: the row is shown only once the store holds the event, in one flushed write.
        ThreadId thread = await HeldAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        bool? flushed = null;
        _store!.FailWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.BranchPushed))
            {
                return false;
            }

            flushed = command.Flush;
            return true;
        };
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        await using ThreadView view = Fixture.Observe(thread);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeOfType<BranchPushed>();
        await view.WaitForStateAsync(ThreadState.Done);

        // The thread's deltas come in order: a row posted before the write would be here by the time it is Done.
        (flushed, view.Items.OfType<PushItem>().Count()).ShouldBe(((bool?)true, 0));
    }

    [Fact]
    public async Task The_trees_own_pre_push_hook_as_it_was_when_the_thread_started_runs_on_the_push()
    {
        // The baseline reaches the push: without it, a hooks folder inside the tree is refused as changed.
        _world.MakeRepository();
        _world.MarkerScript("tracked-pre-push", Path.Combine(_world.Repository, ".githooks", "pre-push"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        ThreadId thread = await HeldAsync(made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeOfType<BranchPushed>().Push.HooksRan.ShouldBeTrue();
        File.Exists(Path.Combine(_world.Markers, "tracked-pre-push")).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Where_large_files_go_is_compared_with_the_threads_base_commit_or_first_snapshot(bool inWorktree, bool agentChangesIt)
    {
        // ADR 0075, amendment 5. A checkout's own uncommitted file is the user's: only the first snapshot knows it.
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Repository, ".lfsconfig"), "[lfs]\n\turl = https://committed.invalid/a\n");
        _world.Commit("large files");
        if (!inWorktree)
        {
            File.WriteAllText(Path.Combine(_world.Repository, ".lfsconfig"), "[lfs]\n\turl = https://mine.invalid/a\n");
        }

        AddRemote();
        _world.MarkerScript("pre-push", Path.Combine(_world.Repository, ".git", "hooks", "pre-push"));
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n");
            if (agentChangesIt)
            {
                File.WriteAllText(Path.Combine(folder, ".lfsconfig"), "[lfs]\n\turl = https://agent.invalid/a\n");
            }
        }).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync(inWorktree ? null : SnapshotWorld.Checkout);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        }

        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        if (agentChangesIt)
        {
            committed.Push.ShouldBe(new PushRefused(PushRefusal.LfsAddressChanged) { LfsHost = "agent.invalid" });
        }
        else
        {
            committed.Push.ShouldBeOfType<BranchPushed>();
        }
    }

    [Fact]
    public async Task The_hooks_folder_as_the_thread_started_reaches_the_push_and_a_changed_one_refuses_it()
    {
        // The tree's own hooks folder, recorded at the start (ADR 0063, point 9), changed before the push.
        _world.MakeRepository();
        _world.MarkerScript("tracked-pre-push", Path.Combine(_world.Repository, ".githooks", "pre-push"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        ThreadId thread = await HeldAsync(made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        _world.MarkerScript("planted-pre-push", Path.Combine(_world.WorkingDirectory(thread), ".githooks", "pre-push"));

        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);

        pushed.ShouldBe(new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true });
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
    }

    /// <summary>H-S8: the two causes of a push with nothing to leave out are told apart.</summary>
    [Theory]
    [InlineData(true, PushRefusal.HooksNotChanged)]
    [InlineData(false, PushRefusal.HooksAnswerChanged)]
    public async Task A_push_with_no_changed_hook_to_leave_out_says_which_of_the_two_causes_it_was(bool runs, PushRefusal cause)
    {
        ThreadId thread = await HeldAsync();
        await Commits.SetHooksAnswerAsync(thread, runs, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit) { WithoutHooks = true }, Token);

        (pushed, RemoteTip(committed.Commit.Branch)).ShouldBe((new PushRefused(cause), null));
    }

    /// <summary>ADR 0075, amendment 8: the engine holds it too, whatever the panel asks for.</summary>
    [Fact]
    public async Task A_push_without_hooks_opens_no_pull_request_though_one_is_asked_for()
    {
        ThreadId thread = await HeldWithChangedHooksAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, WithoutHooks = true }, Token)).ShouldBeOfType<Committed>();

        BranchPushed pushed = (await Commits.PushAsync(
            new PushRequest(thread, committed.Commit.Commit) { WithoutHooks = true, PullRequest = new PullRequestEdit("Title", "Body", Draft: false) }, Token)).ShouldBeOfType<BranchPushed>();

        (pushed.Push.WithoutHooks, pushed.PullRequest, RemoteTip(committed.Commit.Branch)).ShouldBe((true, null, committed.Commit.Commit));
        Fixture.PullRequestHost.Calls.ShouldBeEmpty();
    }

    private async Task<ThreadId> HeldWithChangedHooksAsync()
    {
        _world.MakeRepository();
        _world.MarkerScript("tracked-pre-push", Path.Combine(_world.Repository, ".githooks", "pre-push"));
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        AddRemote();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => _world.MarkerScript("planted-pre-push", Path.Combine(folder, ".githooks", "pre-push")))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync();
        await using (ThreadView held = Fixture.Observe(thread))
        {
            await held.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        }

        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        return thread;
    }

    /// <summary>ADR 0075, amendment 8 (issue #72): each press is for its one commit or push.</summary>
    [Fact]
    public async Task Commit_without_hooks_never_pushes_and_the_stop_waits_until_the_push_without_hooks_is_made()
    {
        ThreadId thread = await HeldWithChangedHooksAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true, WithoutHooks = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeNull();
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.Push.CanPush, after.PublishStep).ShouldBe((true, state.PublishStep));
        after.PublishStep.ShouldNotBeNull();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token)).ShouldBe(new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true });

        PushMade pushed = (await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit) { WithoutHooks = true }, Token)).ShouldBeOfType<BranchPushed>().Push;

        (pushed.WithoutHooks, pushed.HooksRan, RemoteTip(committed.Commit.Branch)).ShouldBe((true, false, committed.Commit.Commit));
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        view.Items.OfType<PushItem>().Single().WithoutHooks.ShouldBeTrue();
        JsonElement.Parse(PublishOutputOf()).GetProperty("without_hooks").GetBoolean().ShouldBeTrue();
        CommitState done = await Commits.ReadStateAsync(thread, Token);
        (after.PushedWithoutHooks, done.PushedWithoutHooks, done.LastCommit!.WithoutHooks).ShouldBe((false, true, true));
    }

    /// <summary>Infosec of round B, N-1: the hooks ran on the newest commit, and the one before it still counts.</summary>
    [Fact]
    public async Task The_output_says_so_when_only_the_first_of_two_commits_left_the_hooks_out()
    {
        ThreadId thread = await HeldWithChangedHooksAsync();
        CommitState first = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitAsync(new CommitRequest(thread, first.Tree!, Message) { Listed = first.Listed, Push = true, WithoutHooks = true }, Token)).ShouldBeOfType<Committed>();
        // The user puts the project's hook back as it was: from here on it runs.
        _world.PlainGit(_world.WorkingDirectory(thread), "restore", "--source=HEAD~1", "--worktree", "--", ".githooks");
        CommitState second = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, second.Tree!, Message) { Listed = second.Listed }, Token)).ShouldBeOfType<Committed>();

        committed.Commit.WithoutHooks.ShouldBeFalse();
        await WaitForStateAsync(thread, ThreadState.Done);
        JsonElement output = JsonElement.Parse(PublishOutputOf());
        (output.GetProperty("commit").GetString(), output.GetProperty("without_hooks").GetBoolean()).ShouldBe((committed.Commit.Commit, true));
    }

    [Fact]
    public async Task Held_at_publish_before_any_agent_ran_a_restart_holds_it_again_and_after_Stop_it_is_run_again()
    {
        // Issue #76. The user's own change is what there is to commit.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Published
            steps:
              - id: check
                run: "true"
              - id: publish
                publish: {}
              - agent: reviewer
            """);
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        ThreadId thread = await StartAsync(SnapshotWorld.Checkout);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            await File.WriteAllTextAsync(Path.Combine(_world.Repository, "src", "a.txt"), "one\nTWO\n", Token);
            (await _world.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        }

        await Fixture.RestartAsync();
        (await Commits.StopAtPublishAsync(thread, Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(thread, ThreadState.Stopped);
        await Fixture.RestartAsync();
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView again = Fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);
        await again.WaitForStateAsync(ThreadState.Done);

        Fixture.Provider.Requests.ShouldHaveSingleItem().AfterPreamble().ShouldEndWith("Change it");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_at_a_sign_off_that_failed_is_refused_while_the_threads_push_runs(bool endsMeanwhile)
    {
        // Ends meanwhile: Retry looked while the push ran, and the push is over before Retry would start a turn.
        // Issue #76 (ADR 0069, amendment 6): the question would otherwise be asked, and its answer refused, under the push.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Signed\nsteps:\n  - agent: developer\n  - id: ok\n    gate: {}\n  - agent: reviewer\n");
        _world.MakeRepository();
        AddRemote();
        string started = Path.Combine(_world.Root, "started.fifo");
        string release = Path.Combine(_world.Root, "release.fifo");
        MakeFifo(started);
        MakeFifo(release);
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{release}' > /dev/null\nexit 0\n");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        // Failed at the sign-off with nothing of the user's waiting, as an earlier build left it.
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("UPDATE thread SET state = 'failed', state_reason = NULL");
        Fixture.Execute("""
            INSERT INTO event (thread_id, seq, step_execution_id, kind, ts, payload_json)
            SELECT thread_id, max(seq) + 1, NULL, 'error', max(ts), '{"kind":"interrupted","retryable":true,"retry_after":null,"code":"app_closed"}' FROM event GROUP BY thread_id
            """);
        await Fixture.StartAsync();
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);

        TaskCompletionSource looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldRead = kinds =>
        {
            if (!endsMeanwhile || !kinds.SequenceEqual([EventKinds.StepFinished]))
            {
                return null;
            }

            looked.TrySetResult();
            return read.Task;
        };
        Task<SendBlock> retrying = _world.Threads.RetryAsync(thread, note: null, Token);
        try
        {
            await (endsMeanwhile ? looked.Task : retrying).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        }

        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
        _store.HoldRead = null;
        read.SetResult();
        (await retrying.WaitAsync(Patience.Limit, Token)).ShouldBe(SendBlock.ThreadBusy);
        (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView again = Fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);
        Fixture.Provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_rounds_note_waits_across_the_stop_for_the_agent_after_it()
    {
        // Issue #36: the loop runs a command alone, so the note is for the first agent after the publish step.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Published
            steps:
              - agent: developer
              - loop:
                  until: check.exit_code == 0
                  max_rounds: 1
                  steps:
                    - id: check
                      run: "exit 1"
              - id: publish
                publish: {}
              - agent: reviewer
            """);
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await RunCheckAsync(1);
        (await Fixture.Engine.Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, "Mind the tests.", Token)).ShouldBe(SendBlock.None);
        await RunCheckAsync(2);
        (await Fixture.Engine.Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Header?.PublishStep is not null);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        (await Commits.FinishWithoutPublishingAsync(thread, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Fixture.Provider.Requests[1].UserMessage.ShouldEndWith("\n\nMind the tests.");

        async Task RunCheckAsync(int round)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await Fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Rounds?.Rounds == round);
        }
    }

    // AC-3.

    [Fact]
    public async Task With_nothing_to_commit_and_no_remote_the_step_is_skipped_as_nothing_to_publish()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        ThreadId thread = await StartAsync();

        await WaitForStateAsync(thread, ThreadState.Done);
        Fixture.Column("SELECT json_extract(payload_json, '$.skipped') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'")
            .ShouldBe(["nothing_to_publish"]);
        PublishOutputOf().ShouldBe(Nothing);
    }

    [Fact]
    public async Task With_nothing_to_commit_and_the_branch_already_on_its_remote_the_step_is_skipped()
    {
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));

        // The thread works in the checkout, whose branch is on the remote already.
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        ThreadId thread = await StartAsync(SnapshotWorld.Checkout);

        await WaitForStateAsync(thread, ThreadState.Done);
        Fixture.Column("SELECT json_extract(payload_json, '$.skipped') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'")
            .ShouldBe(["nothing_to_publish"]);
    }

    // AC-8.

    [Fact]
    public async Task A_pre_push_hook_with_the_projects_hooks_unanswered_refuses_the_push_until_answered()
    {
        // The commit is made before the hook is there; the user's pre-push hook then appears in the repository's hooks folder.
        ThreadId thread = await HeldAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        _world.MarkerScript("pre-push", Path.Combine(_world.Repository, ".git", "hooks", "pre-push"));
        CommitState held = await Commits.ReadStateAsync(thread, Token);

        PushResult unanswered = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        await Commits.SetHooksAnswerAsync(thread, runHooks: false, Token);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        PushResult answered = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);

        (held.Hooks, held.HooksWillRun, held.Push.PrePushHookWillRun).ShouldBe((HooksAnswer.NotAsked, true, true));
        unanswered.ShouldBe(new PushRefused(PushRefusal.HooksNotAnswered));
        answered.ShouldBeOfType<BranchPushed>().Push.HooksRan.ShouldBeFalse();
        Directory.GetFiles(_world.Markers).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_configuration_the_user_includes_from_the_threads_folder_refuses_the_commit_and_the_push_saying_so()
    {
        // Issue #47: the panel names the configuration, not the repository.
        ThreadId thread = await HeldAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        _world.PlainGit(_world.Repository, "config", "--global", "include.path", Path.Combine(_world.WorkingDirectory(thread), "team.gitconfig"));

        CommitResult committed = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, _world.PlainGit(_world.WorkingDirectory(thread), "rev-parse", "HEAD").Trim()), Token);

        committed.ShouldBe(new CommitRefused(CommitRefusal.ConfigurationInTree));
        after.Push.Unavailable.ShouldBe(PushUnavailable.ConfigurationInTree);
        pushed.ShouldBe(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ConfigurationInTree));
    }

    [Theory]
    [InlineData("./tidy", ProgramCause.InTree)]
    [InlineData("python3 -m nbstripout", ProgramCause.PythonModule)]
    [InlineData("tidy '%f'", ProgramCause.QuotedFileName)]
    public async Task A_refused_program_reaches_the_panel_with_its_setting_and_its_cause(string clean, ProgramCause cause)
    {
        ThreadId thread = await HeldAsync();
        File.AppendAllText(Path.Combine(_world.Home, ".gitconfig"), $"[filter \"x\"]\n\tclean = {clean}\n");

        CommitState state = await Commits.ReadStateAsync(thread, Token);
        CommitResult committed = await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token);
        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, state.Push.Commit ?? "x"), Token);

        committed.ShouldBe(new CommitRefused(CommitRefusal.ProgramInTree) { Setting = "filter.x.clean", Cause = cause });
        pushed.ShouldBe(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ProgramInTree) { Setting = "filter.x.clean", Cause = cause });
        (state.Push.Setting, state.Push.Cause).ShouldBe(("filter.x.clean", cause));
    }

    [Fact]
    public async Task A_pre_push_hook_runs_when_the_project_answered_to_run_hooks()
    {
        _world.MakeRepository();
        _world.MarkerScript("pre-push", Path.Combine(_world.Repository, ".git", "hooks", "pre-push"));
        ThreadId thread = await HeldAsync(made: true);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeOfType<BranchPushed>().Push.HooksRan.ShouldBeTrue();
        File.Exists(Path.Combine(_world.Markers, "pre-push")).ShouldBeTrue();
    }

    // AC-9.

    [Fact]
    public async Task The_push_switch_is_off_at_first_and_remembered_for_the_project_across_a_restart()
    {
        ThreadId thread = await HeldAsync();
        bool before = (await Commits.ReadStateAsync(thread, Token)).PushOn;

        bool set = await Commits.SetPushSwitchAsync(thread, pushOn: true, Token);
        await Fixture.RestartAsync();

        (before, set, (await Commits.ReadStateAsync(thread, Token)).PushOn).ShouldBe((false, true, true));
        Fixture.Column("SELECT value_json FROM setting WHERE key LIKE 'commit.push.%'").ShouldBe(["true"]);
    }

    // AC-10: outside a workflow.

    [Fact]
    public async Task Push_alone_on_a_one_agent_thread_pushes_its_committed_branch()
    {
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        PushResult pushed = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        PushResult again = await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);

        pushed.ShouldBeOfType<BranchPushed>();
        again.ShouldBe(new PushRefused(PushRefusal.NothingToPush));
        RemoteTip(committed.Commit.Branch).ShouldBe(committed.Commit.Commit);
        (await Commits.ReadStateAsync(thread, Token)).Push.SomethingToPush.ShouldBeFalse();
    }

    // Infosec over feature 0035, L-3 and L-1.

    [Fact]
    public async Task Commit_without_review_never_pushes_even_when_the_request_asks_to()
    {
        _world.MakeRepository();
        AddRemote();
        ThreadId thread = await OneAgentThreadAsync(SnapshotWorld.Worktree);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();

        committed.Push.ShouldBeNull();
        RemoteTip(committed.Commit.Branch).ShouldBeNull();
    }

    [Fact]
    public async Task The_panels_push_facts_name_where_git_pushes_and_no_url()
    {
        // L-4: a host alone, or a folder on this computer; never the URL.
        _world.MakeRepository();
        AddRemote();
        _world.PlainGit(_world.Repository, "remote", "add", "spare", "https://ada:s3cret@git.example.org/a/b.git");
        ThreadId thread = await OneAgentThreadAsync(SnapshotWorld.Worktree);

        PushFacts local = (await Commits.ReadStateAsync(thread, Token)).Push;
        _world.PlainGit(_world.Repository, "config", "remote.origin.pushurl", "https://ada:s3cret@git.example.org/a/b.git");
        PushFacts hosted = (await Commits.ReadStateAsync(thread, Token)).Push;

        (local.Host, local.LocalFolder).ShouldBe(((string?)null, true));
        (hosted.Host, hosted.LocalFolder).ShouldBe(("git.example.org", false));
    }

    [Fact]
    public async Task While_a_push_runs_a_message_to_the_thread_is_refused_as_busy()
    {
        // A turn could rewrite the hooks after their fingerprint was checked, while git connects.
        (ThreadId thread, string commit, string started, string release) = await CommittedWithHeldPrePushAsync(SnapshotWorld.Worktree);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, commit), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);

        SendBlock sent;
        try
        {
            sent = await _world.Threads.SendAsync(thread, "One more thing", Token).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        }

        sent.ShouldBe(SendBlock.ThreadBusy);
        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
    }

    [Fact]
    public async Task A_turn_in_the_same_folder_waits_until_the_push_is_done()
    {
        (ThreadId thread, string commit, string started, string release) = await CommittedWithHeldPrePushAsync(SnapshotWorld.Checkout);
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, commit), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);
        TurnGate other = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(other));
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.CommitInFolderAwaited = () => waiting.TrySetResult();

        Task first;
        try
        {
            (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Another", SnapshotWorld.Checkout, "developer", AgentOrigin.EveryProject, Token))
                .ShouldBeOfType<ThreadStarted>();
            first = await Task.WhenAny(waiting.Task, other.Reached).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            Fixture.Signals.CommitInFolderAwaited = null;
            await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        }

        first.ShouldBeSameAs(waiting.Task);
        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
        await other.Reached.WaitAsync(Patience.Limit, Token);
        other.Release();
    }

    // Feature 0037, AC-1 and AC-3: the publish step and the running cap.

    [Fact]
    public async Task A_thread_that_stops_at_publish_gives_its_slot_to_a_queued_one()
    {
        _world.MakeRepository();
        AddRemote();
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        TurnGate reviewed = new();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(reviewed).Emit(new OutputReturned(Passed)).Emit(new TurnCompleted()));
        ThreadId publishing = await StartAsync();
        await reviewed.Reached.WaitAsync(Patience.Limit, Token);
        ThreadId waiting = await Fixture.StartThreadAsync("Waits");
        await WaitForStateAsync(waiting, ThreadState.Queued);
        TurnGate begun = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(begun).Emit(new TurnCompleted()));

        reviewed.Release();

        await begun.Reached.WaitAsync(Patience.Limit, Token);
        await WaitForStateAsync(publishing, ThreadState.NeedsYou);
        await WaitForStateAsync(waiting, ThreadState.Working);
        begun.Release();
    }

    [Theory]
    [InlineData("commit and push")]
    [InlineData("run it again")]
    public async Task An_answer_at_publish_goes_on_at_once_with_the_cap_full(string answer)
    {
        ThreadId thread = await HeldAsync();
        bool again = answer == "run it again";
        if (again)
        {
            (await Commits.StopAtPublishAsync(thread, Token)).ShouldBe(SendBlock.None);
            await WaitForStateAsync(thread, ThreadState.Stopped);
        }

        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        TurnGate other = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(other).Emit(new TurnCompleted()));
        ThreadId working = await Fixture.StartThreadAsync("Fills the cap");
        await other.Reached.WaitAsync(Patience.Limit, Token);
        ThreadId queued = await Fixture.StartThreadAsync("Waits");
        await WaitForStateAsync(queued, ThreadState.Queued);

        if (again)
        {
            (await _world.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
            await using ThreadView view = Fixture.Observe(thread);
            await view.WaitForAsync(seen => seen.Header?.PublishStep == "publish");
        }
        else
        {
            // Pushed, the condition after the step lets the second reviewer run: an agent's step, over the cap.
            TurnGate reviewer = new();
            Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(reviewer).Emit(new OutputReturned(Passed)).Emit(new TurnCompleted()));
            CommitState state = await Commits.ReadStateAsync(thread, Token);
            (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true }, Token)).ShouldBeOfType<Committed>();
            await reviewer.Reached.WaitAsync(Patience.Limit, Token);
            await WaitForStateAsync(thread, ThreadState.Working);
            reviewer.Release();
            await WaitForStateAsync(thread, ThreadState.Done);
        }

        await WaitForStateAsync(working, ThreadState.Working);
        await WaitForStateAsync(queued, ThreadState.Queued);
        other.Release();
    }

    /// <summary>
    /// A one-agent thread's change committed without review, the project's hooks answered Run, and a pre-push hook that says it has
    /// started through one pipe, then waits on another the test opens to let it go.
    /// </summary>
    private async Task<(ThreadId Thread, string Commit, string Started, string Release)> CommittedWithHeldPrePushAsync(Placement placement)
    {
        _world.MakeRepository();
        AddRemote();
        string started = Path.Combine(_world.Root, "started.fifo");
        string release = Path.Combine(_world.Root, "release.fifo");
        MakeFifo(started);
        MakeFifo(release);
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{release}' > /dev/null\nexit 0\n");
        ThreadId thread = await OneAgentThreadAsync(placement);
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        return (thread, committed.Commit.Commit, started, release);
    }

    /// <summary>A one-agent thread that changed <c>src/a.txt</c> and is done; the repository is made and has its remote.</summary>
    private async Task<ThreadId> OneAgentThreadAsync(Placement placement)
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", placement, "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        return thread;
    }

    /// <summary>A thread of the workflow held at its publish step with the developer's change; the repository has a remote.</summary>
    private async Task<ThreadId> HeldAsync(bool made = false)
    {
        if (!made)
        {
            _world.MakeRepository();
        }

        AddRemote();
        await _world.StartAsync();
        EnqueueChangeAndPass();
        ThreadId thread = await StartAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.Header?.PublishStep is not null,
            refuted: seen => seen.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null);
        return thread;
    }

    /// <summary>A Checkout thread of the workflow whose developer changes nothing, held at its publish step; its state there.</summary>
    private async Task<CommitState> HeldWithNothingToCommitAsync()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
        ThreadId thread = await StartAsync(SnapshotWorld.Checkout);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.Header?.PublishStep is not null,
            refuted: seen => seen.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null);
        return await Commits.ReadStateAsync(thread, Token);
    }

    private void EnqueueChangeAndPass()
    {
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Passed));
    }

    private static void MakeFifo(string path)
    {
        using System.Diagnostics.Process made = System.Diagnostics.Process.Start("mkfifo", [path]);
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }

    private async Task<ThreadId> StartAsync(Placement? placement = null) =>
        (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", placement ?? SnapshotWorld.Worktree, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;

    private void AddRemote()
    {
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Remote);
        _world.PlainGit(_world.Repository, "remote", "add", "origin", Remote);
    }

    private string? RemoteTip(string branch)
    {
        (int exit, string output, _) = _world.TryPlainGit(Remote, "rev-parse", "--verify", "-q", "refs/heads/" + branch);
        return exit == 0 ? output.Trim() : null;
    }

    private async Task WaitForStateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }

    /// <summary>The publish step's completed output as stored, its keys in order.</summary>
    private string PublishOutputOf() =>
        Fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'").Single();

    private IReadOnlyList<string> PublishOutcomes() =>
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish' ORDER BY seq");

    private async Task<IReadOnlyList<StoredEvent>> EventsAsync(ThreadId thread, string kind) =>
        await Fixture.Store.ReadEventsAfterAsync(thread.Value, 0, 1000, [kind], Token);
}
