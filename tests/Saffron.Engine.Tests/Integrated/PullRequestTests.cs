using System.Runtime.Versioning;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.PullRequests;
using Saffron.Core.Secrets;
using Saffron.Core.Shells;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0036 (slice 5c): a thread's pull request through the engine, against a real SQLite file, the fake provider, Saffron's real
/// git in a real repository with a bare repository as its remote, and GitHub.com in memory (<see cref="FakePullRequestHost"/>). After
/// the push, <c>origin</c>'s address is set to a github.com one so the host recognises it; nothing is ever fetched or pushed there.
/// Every wait is on the engine's own manual clock and its signals (ADR 0056).
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class PullRequestTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it.","pr_draft":"PR-draft-text."}""";
    private const string Message = "Change a\n\nWhy it changed.";
    private const string SavedToken = "saved-pr-token-5c1e0a9d";
    private const string Title = "Title-9f1c2e: change a";
    private const string Body = "Body-4b7d0a: why it changed.";
    private const string Owner = "octo-7e21";
    private const string Name = "repo-3c90";

    private readonly ShiftableTimeProvider _time = new();
    private readonly RealGitWorld _world;

    public PullRequestTests()
    {
        _world = new RealGitWorld(time: _time);
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n  pr_draft: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Published
            steps:
              - agent: developer
              - id: publish
                publish:
                  pull_request: { body_from: developer.pr_draft }
            """);
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private ICommitService Commits => Fixture.Engine.Commits;

    private IPullRequestService PullRequests => Fixture.Engine.PullRequests;

    private FakePullRequestHost Host => Fixture.PullRequestHost;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Remote => Path.Combine(_world.Root, "origin.git");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PullRequestEdit Edit(bool draft = false) => new(Title, Body, draft);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // AC-1, AC-6, AC-7: the switches.

    [Fact]
    public async Task A_branch_pushed_to_github_offers_the_switch_off_the_first_time_and_then_as_last_left()
    {
        (ThreadId thread, _) = await PushedAsync();

        PullRequestFacts first = (await Commits.ReadStateAsync(thread, Token)).PullRequest;
        await PullRequests.SetPullRequestSwitchAsync(thread, pullRequestOn: true, Token);
        await PullRequests.SetDraftSwitchAsync(thread, draft: true, Token);
        PullRequestFacts then = (await Commits.ReadStateAsync(thread, Token)).PullRequest;

        (first.Unavailable, first.Host, first.Repository, first.On, first.Draft, first.RemoveWhenMergedOffered)
            .ShouldBe((PullRequestUnavailable.None, "github.com", $"{Owner}/{Name}", false, false, true));
        (then.On, then.Draft).ShouldBe((true, true));
        Fixture.Column("SELECT key FROM setting WHERE key LIKE 'commit.pull_request.%' OR key LIKE 'commit.draft.%' ORDER BY key").Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("https://gitlab.com/o/r.git", PullRequestUnavailable.OtherHost)]
    [InlineData("https://github.com/o", PullRequestUnavailable.NoRepository)]
    [InlineData("https://github.com/o/r.git?x=1", PullRequestUnavailable.NoRepository)]
    public async Task A_push_address_github_cannot_take_says_why_and_offers_no_switch(string address, PullRequestUnavailable why)
    {
        (ThreadId thread, _) = await PushedAsync(address);

        PullRequestFacts facts = (await Commits.ReadStateAsync(thread, Token)).PullRequest;

        (facts.Unavailable, facts.On, facts.Host, facts.Repository).ShouldBe((why, false, (string?)null, (string?)null));
    }

    [Fact]
    public async Task A_remote_that_is_a_folder_on_this_computer_offers_no_switch()
    {
        (ThreadId thread, _) = await PushedAsync(address: null);

        (await Commits.ReadStateAsync(thread, Token)).PullRequest.Unavailable.ShouldBe(PullRequestUnavailable.LocalFolder);
    }

    [Fact]
    public async Task Several_push_urls_offer_no_switch()
    {
        (ThreadId thread, _) = await PushedAsync();
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", $"https://github.com/{Owner}/{Name}.git");
        _world.PlainGit(_world.Repository, "remote", "set-url", "--add", "--push", "origin", $"https://github.com/{Owner}/other.git");

        PullRequestFacts facts = (await Commits.ReadStateAsync(thread, Token)).PullRequest;

        (facts.Unavailable, facts.On, facts.Host).ShouldBe((PullRequestUnavailable.SeveralPushUrls, false, (string?)null));
    }

    [Fact]
    public async Task Commit_push_and_open_opens_after_the_push_and_says_how_the_opening_went()
    {
        (ThreadId thread, _) = await DoneThenGithubFetchAsync(reviewed: true);
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true, PullRequest = Edit() }, Token)).ShouldBeOfType<Committed>();

        // The push went to the bare remote, a folder: the opening after it is attempted and refused for that, and the commit and push stand.
        (committed.Push.ShouldBeOfType<BranchPushed>().PullRequest, committed.PullRequest.ShouldBeOfType<PullRequestRefused>().Unavailable)
            .ShouldBe(((PullRequestResult?)null, PullRequestUnavailable.LocalFolder));
        RemoteTip(committed.Commit.Branch).ShouldBe(committed.Commit.Commit);
    }

    [Fact]
    public async Task Commit_without_review_with_a_pull_request_asked_for_pushes_and_opens_nothing()
    {
        (ThreadId thread, _) = await DoneThenGithubFetchAsync();
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed, Push = true, PullRequest = Edit() }, Token))
            .ShouldBeOfType<Committed>();

        (committed.Push, committed.PullRequest, Host.Calls.Count, RemoteTip(committed.Commit.Branch)).ShouldBe(((PushResult?)null, (PullRequestResult?)null, 0, (string?)null));
    }

    [Fact]
    public async Task With_nothing_to_commit_and_no_commit_of_the_threads_the_draft_comes_from_the_tips_message()
    {
        ThreadId thread = await DoneAsync(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"));
        _world.PlainGit(_world.WorkingDirectory(thread), "add", "-A");
        _world.PlainGit(_world.WorkingDirectory(thread), "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "Tip title\n\nTip body.");

        PullRequestText draft = await PullRequests.DraftAsync(thread, commitMessage: null, Token);

        (draft.Title, draft.Body).ShouldBe(("Tip title", "Tip body."));
    }

    // AC-5, AC-8: the opening.

    [Fact]
    public async Task Opening_sends_exactly_the_edited_text_for_the_pushed_branch_with_the_saved_token()
    {
        (ThreadId thread, PushMade pushed) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit(draft: true)), Token);

        result.ShouldBeOfType<PullRequestOpened>().PullRequest.Number.ShouldBe(12);
        FakeHostCall open = Host.Calls.Single(call => call.Method == "open");
        (open.Token, open.Repository, open.Draft).ShouldBe((SavedToken, new PullRequestRepository("github.com", Owner, Name), new PullRequestDraft(pushed.DestinationBranch, Title, Body, Draft: true)));
    }

    [Fact]
    public async Task An_opening_is_recorded_as_the_threads_row_and_event_in_the_store_with_no_title_or_body()
    {
        (ThreadId thread, PushMade pushed) = await OpenedAsync();

        Fixture.Column("SELECT host || ' ' || repository || ' ' || number || ' ' || url || ' ' || pushed_commit || ' ' || draft || ' ' || state FROM thread_pull_request")
            .ShouldBe([$"github.com {Owner}/{Name} 12 https://github.com/{Owner}/{Name}/pull/12 {pushed.Commit} 0 open"]);
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'pull_request_opened'")
            .ShouldBe([$$"""{"host":"github.com","number":12,"draft":false,"head_commit":"{{new string('a', 40)}}","already_open":false}"""]);
        string everything = string.Join("\n", Fixture.Column("SELECT payload_json FROM event"));
        (everything.Contains(Title, StringComparison.Ordinal), everything.Contains(Body, StringComparison.Ordinal)).ShouldBe((false, false));
        _ = thread;
    }

    [Fact]
    public async Task An_opening_shows_its_row_and_the_panels_part_to_the_thread()
    {
        (ThreadId thread, _) = await OpenedAsync();
        await using ThreadView view = Fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.PullRequest is not null && seen.Items.OfType<PullRequestItem>().Any());

        (view.PullRequest!.Number, view.PullRequest.Host, view.PullRequest.Watch.Status).ShouldBe((12, "github.com", MergeWatchStatus.Off));
        view.Items.OfType<PullRequestItem>().Single().Number.ShouldBe(12);
    }

    [Fact]
    public async Task A_thread_holds_one_pull_request_and_a_second_opening_sends_nothing()
    {
        (ThreadId thread, _) = await OpenedAsync();

        PullRequestResult again = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);

        (again.ShouldBeOfType<PullRequestOpened>().PullRequest.Number, Host.Calls.Count(call => call.Method == "open")).ShouldBe((12, 1));
    }

    [Fact]
    public async Task A_branch_with_commits_to_push_is_not_opened_and_the_host_is_not_asked()
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "src", "b.txt"), "new\n");
        _world.PlainGit(_world.WorkingDirectory(thread), "add", "-A");
        _world.PlainGit(_world.WorkingDirectory(thread), "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "more");

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);

        (result.ShouldBeOfType<PullRequestRefused>().Reason, Host.Calls.Count).ShouldBe((PullRequestRefusal.NotPushed, 0));
    }

    [Theory]
    [InlineData("github.com", "other/place")]
    [InlineData("other.invalid", Owner + "/" + Name)]
    public async Task An_opening_in_another_repository_than_the_panel_showed_is_refused_before_the_host_is_asked(string host, string repository)
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        PullRequestResult refused = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit() with { Host = host, Repository = repository }), Token);

        refused.ShouldBe(new PullRequestRefused(PullRequestRefusal.DestinationChanged));
        Host.Calls.Count.ShouldBe(0);
        (await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit() with { Host = "github.com", Repository = $"{Owner}/{Name}" }), Token)).ShouldBeOfType<PullRequestOpened>();
    }

    [Fact]
    public async Task Push_and_open_with_another_repository_than_the_panel_showed_pushes_nothing()
    {
        (ThreadId thread, string commit, string branch) = await CommittedAsync();

        PushResult result = await Commits.PushAsync(new PushRequest(thread, commit) { PullRequest = Edit() with { Host = "github.com", Repository = "other/place" } }, Token);

        result.ShouldBe(new PushRefused(PushRefusal.DestinationChanged));
        RemoteTip(branch).ShouldBeNull();
    }

    [Fact]
    public async Task With_no_token_anywhere_the_panel_is_asked_for_one()
    {
        (ThreadId thread, _) = await PushedAsync();

        PullRequestRefused refused = (await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token)).ShouldBeOfType<PullRequestRefused>();

        (refused.Reason, refused.NeedsToken, Host.Calls.Count).ShouldBe((PullRequestRefusal.NoToken, true, 0));
    }

    [Fact]
    public async Task A_refused_token_is_said_and_nothing_is_recorded()
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        Host.QueueOpen(new HostFailed<OpenedPullRequest>(PullRequestCodes.TokenRefused));

        PullRequestRefused refused = (await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token)).ShouldBeOfType<PullRequestRefused>();

        (refused.Reason, refused.NeedsToken).ShouldBe((PullRequestRefusal.TokenRefused, true));
        Fixture.Column("SELECT count(*) FROM thread_pull_request").ShouldBe(["0"]);
    }

    [Fact]
    public async Task An_edit_holding_a_hidden_character_is_refused_before_anything_is_sent()
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, new PullRequestEdit("Title\u202E", Body, false)), Token);

        (result.ShouldBeOfType<PullRequestRefused>().Reason, Host.Calls.Count).ShouldBe((PullRequestRefusal.HiddenCharacters, 0));
    }

    [Fact]
    public async Task Push_and_open_keeps_the_push_when_the_opening_is_refused()
    {
        (ThreadId thread, string commit, string branch) = await CommittedAsync();
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", Remote);
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        SetFetchAddress($"https://github.com/{Owner}/{Name}.git");

        PushResult result = await Commits.PushAsync(new PushRequest(thread, commit) { PullRequest = Edit() }, Token);

        result.ShouldBeOfType<BranchPushed>().PullRequest.ShouldBeOfType<PullRequestRefused>().Reason.ShouldBe(PullRequestRefusal.Unavailable);
        RemoteTip(branch).ShouldBe(commit);
    }

    [Fact]
    public async Task A_host_call_that_does_not_answer_in_sixty_seconds_is_refused_as_timed_out()
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        TaskCompletionSource never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Host.Hold = never.Task;

        Task<PullRequestResult> opening = PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        await _time.ArmedAsync(wait => wait == ThreadEngine.HostCallLimit, Token).WaitAsync(Patience.Limit, Token);
        _time.Advance(ThreadEngine.HostCallLimit);

        (await opening.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<PullRequestRefused>().Reason.ShouldBe(PullRequestRefusal.TimedOut);
        Fixture.Column("SELECT count(*) FROM thread_pull_request").ShouldBe(["0"]);
    }

    // AC-9: the publish step.

    [Fact]
    public async Task A_publish_step_asking_for_a_pull_request_waits_for_it_and_its_output_names_it()
    {
        ThreadId thread = await HeldAsync();
        CommitState tree = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, tree.Tree!, Message) { Listed = tree.Listed }, Token)).ShouldBeOfType<Committed>();
        await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        SetFetchAddress($"https://github.com/{Owner}/{Name}.git");
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        int finishedBefore = PublishFinishedCount();
        CommitState state = await Commits.ReadStateAsync(thread, Token);

        PullRequestText draft = await PullRequests.DraftAsync(thread, commitMessage: null, Token);
        await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        await WaitForStateAsync(thread, ThreadState.Done);

        (state.PullRequest.StepAsks, state.PullRequest.On, finishedBefore).ShouldBe((true, true, 0));
        draft.ShouldBe(new PullRequestText("Change a", "Why it changed.\n\nPR-draft-text.", "developer.pr_draft") { BodyFromLines = 1, BodyFromCharacters = 14 });
        Fixture.Column("SELECT json_extract(payload_json, '$.output.opened') || ' ' || json_extract(payload_json, '$.output.pull_request.number') || ' ' || json_extract(payload_json, '$.output.pushed') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'")
            .ShouldBe(["1 12 1"]);
    }

    [Fact]
    public async Task At_a_step_asking_for_a_pull_request_the_push_switch_is_on_and_nothing_is_saved_to_the_project()
    {
        ThreadId thread = await HeldAsync();
        SetFetchAddress($"https://github.com/{Owner}/{Name}.git");

        CommitState state = await Commits.ReadStateAsync(thread, Token);

        (state.PushOn, state.PullRequest.On, state.PullRequest.StepAsks).ShouldBe((true, true, true));
        Fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'commit.%'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_failed_opening_at_a_stop_leaves_the_stop_in_place()
    {
        ThreadId thread = await HeldAsync();
        CommitState tree = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, tree.Tree!, Message) { Listed = tree.Listed }, Token)).ShouldBeOfType<Committed>();
        await Commits.PushAsync(new PushRequest(thread, committed.Commit.Commit), Token);
        SetFetchAddress($"https://github.com/{Owner}/{Name}.git");
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        Host.QueueOpen(new HostFailed<OpenedPullRequest>(PullRequestCodes.Unreachable));

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        CommitState after = await Commits.ReadStateAsync(thread, Token);

        (result.ShouldBeOfType<PullRequestRefused>().Reason, after.PublishStep, PublishFinishedCount()).ShouldBe((PullRequestRefusal.Unreachable, "publish", 0));
    }

    // AC-10: the checks wait.

    [Fact]
    public async Task The_checks_are_read_every_30_seconds_until_they_finish_and_the_thread_is_left_as_it_was()
    {
        Host.QueueChecks(new HostSucceeded<ChecksReport>(new ChecksReport([new CheckResult("build-check-8d2f", CheckState.Running)], false)));
        Host.QueueChecks(new HostSucceeded<ChecksReport>(new ChecksReport([new CheckResult("build-check-8d2f", CheckState.Failed), new CheckResult("lint", CheckState.Passed)], false)));
        long before = _time.GetTimestamp();
        (ThreadId thread, _) = await OpenedAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks is { Status: ChecksStatus.Running, Total: 1 });

        await NextReadAsync(ThreadEngine.ChecksInterval);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks.Status == ChecksStatus.Failed);

        (view.PullRequest!.Checks.Failed, view.PullRequest.Checks.Passed, string.Join(",", view.PullRequest.Checks.FailedNames)).ShouldBe((1, 1, "build-check-8d2f"));
        long elapsed = (long)_time.GetElapsedTime(before).TotalMilliseconds;
        view.Header!.State.ShouldBe(ThreadState.Done);
        // The clock runs in real time as well as moved by hand: the wait took the one 30 s step, and no more than the test's own clock moved.
        Fixture.Column($"SELECT json_extract(payload_json, '$.conclusion') || ' ' || (json_extract(payload_json, '$.waited_ms') BETWEEN 30000 AND {elapsed}) FROM event WHERE kind = 'checks_finished'")
            .ShouldBe(["failed 1"]);
        Fixture.Column("SELECT count(*) FROM thread_pull_request WHERE checks_until IS NULL").ShouldBe(["1"]);
    }

    [Fact]
    public async Task With_no_check_reported_in_five_minutes_the_wait_ends_with_none()
    {
        (ThreadId thread, _) = await OpenedAsync();
        await using ThreadView view = Fixture.Observe(thread);

        for (int read = 0; read < 10; read++)
        {
            await NextReadAsync(ThreadEngine.ChecksInterval);
        }

        await view.WaitForAsync(seen => seen.PullRequest?.Checks.Status == ChecksStatus.NoChecks);
        Fixture.Column("SELECT json_extract(payload_json, '$.conclusion') FROM event WHERE kind = 'checks_finished'").ShouldBe(["none"]);
    }

    [Fact]
    public async Task After_sixty_minutes_the_wait_stops_and_wait_again_begins_another()
    {
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        await using ThreadView view = Fixture.Observe(thread);

        // The wait's next read is armed 30 s on; the clock moved past the wait's 60 minutes, that read is its last.
        await _time.ArmedAsync(wait => wait <= ThreadEngine.ChecksInterval && wait > ThreadEngine.ChecksInterval - TimeSpan.FromSeconds(5), Token).WaitAsync(Patience.Limit, Token);
        _time.Advance(ThreadEngine.ChecksWaitLength);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks.Status == ChecksStatus.StoppedWaiting);
        int reads = Host.Calls.Count(call => call.Method == "checks");
        int calls = Host.Calls.Count;
        (await PullRequests.WaitForChecksAgainAsync(thread, Token)).ShouldBeTrue();
        await Host.CalledAsync(calls + 1).WaitAsync(Patience.Limit, Token);

        (reads, Host.Calls[^1].Method, Fixture.Column("SELECT json_extract(payload_json, '$.conclusion') FROM event WHERE kind = 'checks_finished'").Single())
            .ShouldBe((2, "checks", "stopped_waiting"));
    }

    [Fact]
    public async Task A_wait_with_time_left_resumes_quietly_after_a_restart()
    {
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        await OpenedAsync();
        int before = Host.Calls.Count(call => call.Method == "checks");
        int calls = Host.Calls.Count;

        await Fixture.RestartAsync();
        await Host.CalledAsync(calls + 1).WaitAsync(Patience.Limit, Token);

        (Host.Calls.Count(call => call.Method == "checks"), Fixture.Secrets.Prompts[^1]).ShouldBe((before + 1, SecretPrompt.Never));
    }

    [Fact]
    public async Task A_quiet_wait_with_no_token_says_it_could_not_check_and_reads_again_at_the_next_interval()
    {
        // Decided on record (review of stream B): a wait the user did not start tries again, like the merge watch, until its time is up.
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        await Fixture.Secrets.DeleteAsync(HostTokens.KeyFor("github.com"), SecretPrompt.Never, Token);
        await Fixture.RestartAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks is { Status: ChecksStatus.CouldNotCheck, Problem: PullRequestCodes.NoToken });
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        int calls = Host.Calls.Count;

        await NextReadAsync(ThreadEngine.ChecksInterval);
        await Host.CalledAsync(calls + 1).WaitAsync(Patience.Limit, Token);

        (Host.Calls[^1].Method, Host.Calls[^1].Token).ShouldBe(("checks", SavedToken));
        await view.WaitForAsync(seen => seen.PullRequest?.Checks.Status == ChecksStatus.Running);
    }

    [Fact]
    public async Task A_token_saved_as_soon_as_the_wait_asks_for_one_begins_it_again()
    {
        // Re-review of stream B: the wait stops being the thread's before its line is shown, so a token saved on seeing it finds none running.
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        await Fixture.Secrets.DeleteAsync(HostTokens.KeyFor("github.com"), SecretPrompt.Never, Token);
        int calls = Host.Calls.Count;
        TokenSaveResult saved = TokenSaveResult.BadShape;
        Fixture.Signals.ChecksAskedForToken = async () =>
        {
            Fixture.Signals.ChecksAskedForToken = null;
            saved = await PullRequests.SaveTokenAsync(thread, new SecretText(SavedToken), Token);
        };

        (await PullRequests.WaitForChecksAgainAsync(thread, Token)).ShouldBeTrue();
        await Host.CalledAsync(calls + 2).WaitAsync(Patience.Limit, Token);

        (saved, string.Join(",", Host.Calls.Skip(calls).Select(call => call.Method))).ShouldBe((TokenSaveResult.Saved, "repository,checks"));
    }

    [Fact]
    public async Task A_quiet_wait_with_no_token_reads_again_at_the_merge_interval_after_its_second_miss()
    {
        // Decided on record (re-review of stream B): after two misses in a row, every ten minutes rather than every 30 seconds.
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        await Fixture.Secrets.DeleteAsync(HostTokens.KeyFor("github.com"), SecretPrompt.Never, Token);
        await Fixture.RestartAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks is { Status: ChecksStatus.CouldNotCheck, Problem: PullRequestCodes.NoToken });

        await NextReadAsync(ThreadEngine.ChecksInterval);
        // The second read's wait (30 seconds or ten minutes) and the merge watch's ten minutes, both armed: a definite signal.
        await _time.ArmedAsync(wait => IsAbout(wait, ThreadEngine.ChecksInterval) || IsAbout(wait, ThreadEngine.MergeInterval), 2, Token).WaitAsync(Patience.Limit, Token);

        _time.ArmedCount(wait => IsAbout(wait, ThreadEngine.MergeInterval)).ShouldBe(2);
    }

    [Fact]
    public async Task A_wait_the_user_started_with_no_token_ends_and_a_saved_token_begins_it_again()
    {
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        await Fixture.Secrets.DeleteAsync(HostTokens.KeyFor("github.com"), SecretPrompt.Never, Token);
        await using ThreadView view = Fixture.Observe(thread);
        (await PullRequests.WaitForChecksAgainAsync(thread, Token)).ShouldBeTrue();
        await view.WaitForAsync(seen => seen.PullRequest?.Checks is { Status: ChecksStatus.CouldNotCheck, Problem: PullRequestCodes.NoToken });
        int calls = Host.Calls.Count;

        (await PullRequests.SaveTokenAsync(thread, new SecretText(SavedToken), Token)).ShouldBe(TokenSaveResult.Saved);
        await Host.CalledAsync(calls + 2).WaitAsync(Patience.Limit, Token);

        string.Join(",", Host.Calls.Skip(calls).Select(call => call.Method)).ShouldBe("repository,checks");
    }

    [Fact]
    public async Task A_rate_limited_read_says_it_could_not_check_and_waits_until_the_host_says()
    {
        DateTimeOffset reset = _time.GetUtcNow() + TimeSpan.FromMinutes(5);
        Host.QueueChecks(new HostFailed<ChecksReport>(PullRequestCodes.RateLimited, reset));
        (ThreadId thread, _) = await OpenedAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Checks is { Status: ChecksStatus.CouldNotCheck, Problem: PullRequestCodes.RateLimited });

        // The next read is armed for the host's time, not 30 seconds on.
        await _time.ArmedAsync(wait => wait > TimeSpan.FromMinutes(4) && wait <= TimeSpan.FromMinutes(5), Token).WaitAsync(Patience.Limit, Token);
        int calls = Host.Calls.Count;
        _time.Advance(TimeSpan.FromMinutes(5));
        await Host.CalledAsync(calls + 1).WaitAsync(Patience.Limit, Token);

        Host.Calls[^1].Method.ShouldBe("checks");
    }

    // AC-11, AC-12: the merge watch and the removal.

    [Fact]
    public async Task A_merged_pull_request_has_its_worktree_and_local_branch_removed_and_the_remote_branch_kept()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        await using ThreadView view = Fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);

        (Directory.Exists(folder), LocalTip(pushed.Branch), RemoteTip(pushed.Branch)).ShouldBe((false, (string?)null, pushed.Commit));
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'worktree_removed_after_merge'").ShouldBe(["""{"branch_deleted":true}"""]);
        await view.WaitForAsync(seen => seen.Composer?.Block == SendBlock.WorktreeRemoved);
        view.Items.OfType<MergeOutcomeItem>().Single().Outcome.ShouldBe(MergeWatchStatus.Removed);
    }

    [Fact]
    public async Task A_merged_worktree_waits_for_the_users_shells_and_goes_as_the_last_one_closes()
    {
        // Feature 0045, AC-5a.
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        IUserShells shells = Fixture.Engine.Shells;
        ShellId first = await OpenShellAsync(thread);
        ShellId second = await OpenShellAsync(thread);
        TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Rounds follow each other (opening the thread's view is one too): the first to end without the folder is the one that removed it, or later.
        Fixture.Signals.MergeRoundEnded = () =>
        {
            if (!Directory.Exists(folder))
            {
                over.TrySetResult();
            }
        };
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.WaitsForShell);
        await shells.CloseAsync(first, endPrograms: true, Token);
        (Directory.Exists(folder), view.PullRequest!.Watch.Status).ShouldBe((true, MergeWatchStatus.WaitsForShell));

        await shells.CloseAsync(second, endPrograms: true, Token);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
        Directory.Exists(folder).ShouldBeFalse();
        await over.Task.WaitAsync(Patience.Limit, Token);
        (await shells.OpenAsync(new ShellOpenRequest(thread, new ShellSize(80, 24)), Token)).ShouldBe(new ShellRefused(ShellRefusal.FolderGone));
    }

    [Fact]
    public async Task A_shell_that_closes_as_the_merge_watch_finds_it_leaves_nothing_waiting()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        ShellId shell = await OpenShellAsync(thread);
        Fixture.Signals.AfterMergeFoundShell = async () =>
        {
            Fixture.Signals.AfterMergeFoundShell = null;
            await Fixture.Engine.Shells.CloseAsync(shell, endPrograms: true, Token);
        };
        Host.DefaultState = PullRequestState.Merged;
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.MergeRoundEnded = () => ended.TrySetResult();

        await NextReadAsync(ThreadEngine.MergeInterval);
        await ended.Task.WaitAsync(Patience.Limit, Token);

        Directory.Exists(_world.WorkingDirectory(thread)).ShouldBeFalse();
    }

    /// <summary>E-1: the last tab is closed, and what couldn't be ended with it, or anything else, still works in the worktree. Each round looks again, and says nothing new meanwhile.</summary>
    [Theory]
    [InlineData("a closed tab's program")]
    [InlineData("any program")]
    public async Task A_merged_worktree_waits_for_what_still_works_in_it(string which)
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        ShellId shell = await OpenShellAsync(thread);
        FakeShellProcess process = Fixture.ShellHost.Started[0];
        process.Exit = new ShellExit(ShellEndKind.Exited, 0);
        if (which == "any program")
        {
            Fixture.ShellHost.Used.Add(folder);
        }
        else
        {
            process.CantEnd = process.Programs = ["sudo"];
        }

        await Fixture.Engine.Shells.CloseAsync(shell, endPrograms: true, Token);
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await rounds.WaitAsync(Token);
        Directory.Exists(folder).ShouldBeTrue();
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.WaitsForProgram);

        process.Programs = [];
        Fixture.ShellHost.Used.Clear();
        await NextReadAsync(ThreadEngine.MergeInterval);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
        Directory.Exists(folder).ShouldBeFalse();
    }

    /// <summary>The reason is the shell for as long as one is open, and what its tab left after that; and the shell again once another is opened.</summary>
    [Fact]
    public async Task What_a_merged_worktree_waits_for_is_said_as_it_changes()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        ShellId shell = await OpenShellAsync(thread);
        FakeShellProcess process = Fixture.ShellHost.Started[0];
        process.Exit = new ShellExit(ShellEndKind.Exited, 0);
        process.CantEnd = process.Programs = ["sudo"];
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.WaitsForShell);

        await Fixture.Engine.Shells.CloseAsync(shell, endPrograms: true, Token);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.WaitsForProgram);

        ShellId another = await OpenShellAsync(thread);
        await NextReadAsync(ThreadEngine.MergeInterval);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.WaitsForShell);

        process.Programs = [];
        await Fixture.Engine.Shells.CloseAsync(another, endPrograms: true, Token);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
    }

    /// <summary>The last shell closes during a round that has passed its thread by: it is looked at again once that round is over.</summary>
    [Fact]
    public async Task A_shell_that_closes_during_a_round_that_passed_its_thread_is_not_forgotten()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        ShellId shell = await OpenShellAsync(thread);
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.AfterMergeLooked = async () =>
        {
            Fixture.Signals.AfterMergeLooked = null;
            await Fixture.Engine.Shells.CloseAsync(shell, endPrograms: true, Token);
            for (int read = 0; read < 100; read++)
            {
                // Work enough for a look that doesn't wait for this round to have given up.
                Fixture.Column("SELECT count(*) FROM thread");
            }

            Fixture.Signals.MergeRoundEnded = () =>
            {
                if (!Directory.Exists(_world.WorkingDirectory(thread)))
                {
                    closed.TrySetResult();
                }
            };
        };
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);

        // Nothing else has a round begin: no view is opened, and the next is ten minutes away on a clock that stands.
        await closed.Task.WaitAsync(Patience.Limit, Token);
    }

    [Fact]
    public async Task No_shell_starts_once_the_removal_after_a_merge_has_begun()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        ShellOpenResult? asked = null;
        Fixture.Signals.BeforeMergeRemovalGit = async () => asked = await Fixture.Engine.Shells.OpenAsync(new ShellOpenRequest(thread, new ShellSize(80, 24)), Token);
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
        asked.ShouldBe(new ShellRefused(ShellRefusal.ThreadEnding));
        Fixture.ShellHost.Started.ShouldBeEmpty();
    }

    private async Task<ShellId> OpenShellAsync(ThreadId thread) =>
        (await Fixture.Engine.Shells.OpenAsync(new ShellOpenRequest(thread, new ShellSize(80, 24)), Token)).ShouldBeOfType<ShellOpened>().Shell;

    [Fact]
    public async Task A_thread_whose_worktree_was_removed_can_still_be_deleted_with_remove()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
        }

        await Fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        Fixture.Column("SELECT count(*) FROM thread_pull_request").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_branch_moved_since_the_push_keeps_everything()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        _world.PlainGit(folder, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "--allow-empty", "-m", "later");

        await KeptAsync(thread, MergeWatchStatus.KeptBranchMoved);

        (Directory.Exists(folder), LocalTip(pushed.Branch) is not null).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_pull_request_merged_at_another_head_than_the_push_keeps_everything()
    {
        // Infosec over feature 0036, L-3: a commit added to the pull request on GitHub, or a merge of another head.
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        Host.SetHead(Host.NextNumber, new string('b', 40));
        Host.DefaultState = PullRequestState.Merged;

        await NextReadAsync(ThreadEngine.MergeInterval);
        await KeptAsync(thread, MergeWatchStatus.KeptBranchMoved);

        (Directory.Exists(_world.WorkingDirectory(thread)), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
    }

    [Fact]
    public async Task Commits_on_a_detached_head_keep_everything_after_the_merge_and_are_counted_before_a_deletion()
    {
        // Feature 0057, AC-3: the branch is where Saffron pushed it, and the work tree is clean.
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        _world.PlainGit(folder, "checkout", "-q", "--detach");
        _world.PlainGit(folder, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "--allow-empty", "-m", "later");

        await KeptAsync(thread, MergeWatchStatus.KeptHeadElsewhere);

        (Directory.Exists(folder), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
        (await Fixture.Engine.Threads.DescribeDeletionAsync(thread, Token)).CommitsOnNoBranch.ShouldBe(1);
    }

    [Fact]
    public async Task An_untracked_file_in_the_work_tree_keeps_everything()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        File.WriteAllText(Path.Combine(_world.WorkingDirectory(thread), "notes.txt"), "mine\n");

        await KeptAsync(thread, MergeWatchStatus.KeptWorkTreeChanged);

        Directory.Exists(_world.WorkingDirectory(thread)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_pull_request_closed_without_merging_ends_the_watch_keeping_everything()
    {
        Host.DefaultState = PullRequestState.Closed;
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);

        await KeptAsync(thread, MergeWatchStatus.KeptClosedUnmerged);

        Fixture.Column("SELECT state FROM thread_pull_request").ShouldBe(["closed"]);
    }

    [Fact]
    public async Task Fourteen_days_on_the_watch_ends_keeping_everything()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        _time.Advance(ThreadEngine.WatchLength);

        await KeptAsync(thread, MergeWatchStatus.KeptWatchExpired);

        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'worktree_kept'").ShouldBe(["""{"reason":"watch_expired"}"""]);
    }

    [Fact]
    public async Task The_watch_checks_every_ten_minutes_quietly()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        int before = Host.Calls.Count(call => call.Method == "pull_request");
        int prompts = Fixture.Secrets.Prompts.Count;
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Host.Calls.Count(call => call.Method == "pull_request"), Fixture.Secrets.Prompts.Skip(prompts).Distinct().Single()).ShouldBe((before + 1, SecretPrompt.Never));
        _ = thread;
    }

    [Fact]
    public async Task A_thread_with_the_switch_off_is_never_watched()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, _) = await OpenedAsync();
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Host.Calls.Any(call => call.Method == "pull_request"), Directory.Exists(_world.WorkingDirectory(thread))).ShouldBe((false, true));
    }

    [Fact]
    public async Task One_threads_failed_merge_check_neither_stops_the_round_nor_the_watch_nor_the_engines_stop()
    {
        (ThreadId first, _) = await OpenedAsync(removeWhenMerged: true);
        ThreadId second = await AnotherOpenedAsync(number: 13);
        Host.ThrowNextPullRequestRead = true;
        Host.DefaultState = PullRequestState.Merged;
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();

        // The round's first check throws, whichever thread it is; the other is still checked, and removed.
        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        int kept = new[] { first, second }.Count(thread => Directory.Exists(_world.WorkingDirectory(thread)));
        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        int keptAfter = new[] { first, second }.Count(thread => Directory.Exists(_world.WorkingDirectory(thread)));
        await Fixture.Engine.StopAsync(Token);

        (kept, keptAfter).ShouldBe((1, 0));
    }

    [Fact]
    public async Task After_a_restart_the_watch_checks_at_once()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        Host.DefaultState = PullRequestState.Merged;
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();

        await Fixture.RestartAsync();
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Directory.Exists(_world.WorkingDirectory(thread)), Fixture.Column("SELECT state FROM thread_pull_request").Single()).ShouldBe((false, PullRequestStates.Removed));
    }

    [Fact]
    public async Task One_round_reads_one_token_for_a_repository_however_many_threads_it_checks()
    {
        await OpenedAsync(removeWhenMerged: true);
        await AnotherOpenedAsync(number: 13);
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();
        int reads = Fixture.Secrets.Reads;
        int calls = Host.Calls.Count(call => call.Method == "pull_request");

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Host.Calls.Count(call => call.Method == "pull_request") - calls, Fixture.Secrets.Reads - reads).ShouldBe((2, 1));
    }

    [Fact]
    public async Task Switching_remove_once_merged_off_stops_the_watch_for_the_thread()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        (await PullRequests.SetRemoveWhenMergedAsync(thread, removeOn: false, Token)).ShouldBeFalse();
        Host.DefaultState = PullRequestState.Merged;
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();
        int calls = Host.Calls.Count(call => call.Method == "pull_request");

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Host.Calls.Count(call => call.Method == "pull_request") - calls, Directory.Exists(_world.WorkingDirectory(thread))).ShouldBe((0, true));
    }

    [Fact]
    public async Task Deleting_the_thread_stops_its_checks_wait()
    {
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync();
        static bool NextRead(TimeSpan wait) => wait <= ThreadEngine.ChecksInterval && wait > ThreadEngine.ChecksInterval - TimeSpan.FromSeconds(5);
        await _time.ArmedAsync(NextRead, Token).WaitAsync(Patience.Limit, Token);

        await Fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token);

        _time.ArmedCount(NextRead).ShouldBe(0);
    }

    [Fact]
    public async Task A_removal_git_cannot_make_keeps_everything_and_says_so()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        string parent = Path.GetDirectoryName(folder)!;
        UnixFileMode was = File.GetUnixFileMode(parent);
        File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await KeptAsync(thread, MergeWatchStatus.KeptRemovalFailed);
        }
        finally
        {
            File.SetUnixFileMode(parent, was);
        }

        (Directory.Exists(folder), Fixture.Column("SELECT payload_json FROM event WHERE kind = 'worktree_kept'").Single()).ShouldBe((true, """{"reason":"removal_failed"}"""));
    }

    // Review of stream B, M1: the race guards, each shown red by removing it.

    [Fact]
    public async Task A_merge_seen_while_a_turn_runs_removes_nothing_and_a_later_round_removes_the_worktree()
    {
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        TurnGate hold = await TurnHeldAsync(thread);
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();
        Host.DefaultState = PullRequestState.Merged;

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        (bool keptWhileWorking, int outcomes) = (Directory.Exists(folder), OutcomeEvents());
        hold.Release();
        await WaitForStateAsync(thread, ThreadState.Done);
        await NextReadAsync(ThreadEngine.MergeInterval);
        await RemovedAsync(thread);

        (keptWhileWorking, outcomes, Directory.Exists(folder)).ShouldBe((true, 0, false));
    }

    [Fact]
    public async Task A_push_after_the_opening_holds_off_the_removal_then_its_commit_is_the_one_removed_at_and_checked()
    {
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        string started = Path.Combine(_world.Root, "started.fifo");
        string release = Path.Combine(_world.Root, "release.fifo");
        MakeFifo(started);
        MakeFifo(release);
        StandInExecutable.Write(Path.Combine(_world.Repository, ".git", "hooks", "pre-push"), $"#!/bin/sh\necho go > '{started}'\ncat '{release}' > /dev/null\nexit 0\n");
        await Commits.SetHooksAnswerAsync(thread, runHooks: true, Token);
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", Remote);
        File.WriteAllText(Path.Combine(folder, "src", "b.txt"), "more\n");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string second = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, "More") { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>().Commit.Commit;
        Task<PushResult> pushing = Commits.PushAsync(new PushRequest(thread, second), Token);
        await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience.Limit, Token);
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();
        Host.DefaultState = PullRequestState.Merged;

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        (bool keptWhilePushing, int outcomes) = (Directory.Exists(folder), OutcomeEvents());
        await Task.Run(() => File.WriteAllText(release, "go\n"), Token).WaitAsync(Patience.Limit, Token);
        (await pushing.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<BranchPushed>();
        Host.SetHead(Host.NextNumber, second);
        int calls = Host.Calls.Count;
        await NextReadAsync(ThreadEngine.ChecksInterval);
        await Host.CalledAsync(calls + 1).WaitAsync(Patience.Limit, Token);
        string? checkedCommit = Host.Calls.Last(call => call.Method == "checks").Commit;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await RemovedAsync(thread);

        (keptWhilePushing, outcomes, checkedCommit, Directory.Exists(folder)).ShouldBe((true, 0, second, false));
        Fixture.Column("SELECT kind FROM event WHERE kind IN ('worktree_kept', 'worktree_removed_after_merge')").ShouldBe(["worktree_removed_after_merge"]);
    }

    [Fact]
    public async Task An_opening_while_a_turn_runs_is_refused_as_working_and_sends_nothing()
    {
        (ThreadId thread, _) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        TurnGate hold = await TurnHeldAsync(thread);

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        hold.Release();

        (result.ShouldBeOfType<PullRequestRefused>().Reason, Host.Calls.Count).ShouldBe((PullRequestRefusal.ThreadWorking, 0));
        await WaitForStateAsync(thread, ThreadState.Done);
    }

    [Fact]
    public async Task An_opening_while_another_thread_works_in_the_same_folder_is_refused_as_working_and_sends_nothing()
    {
        // Re-review of stream B: on My checkout, the other thread's turn is looked for under the folder's hold.
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", new Placement(WorkspaceKind.Checkout, null), "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        TurnGate hold = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId other = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Another", new Placement(WorkspaceKind.Checkout, null), "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await hold.Reached.WaitAsync(Patience.Limit, Token);

        PullRequestResult result = await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        hold.Release();

        (result.ShouldBeOfType<PullRequestRefused>().Reason, Host.Calls.Count).ShouldBe((PullRequestRefusal.ThreadWorking, 0));
        await WaitForStateAsync(other, ThreadState.Done);
    }

    [Fact]
    public async Task A_deletion_that_begins_during_a_removal_keeps_the_worktree_as_the_user_chose()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        Fixture.Signals.BeforeMergeRemovalHold = async () =>
        {
            Fixture.Signals.BeforeMergeRemovalHold = null;
            await Fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token);
        };
        using SemaphoreSlim rounds = new(0);
        Fixture.Signals.MergeRoundEnded = () => rounds.Release();

        await NextReadAsync(ThreadEngine.MergeInterval);
        (await rounds.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (Directory.Exists(folder), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
    }

    // Infosec over feature 0036, M-1: the removal after the merge never forces, and never deletes directly.

    [Fact]
    public async Task An_untracked_file_written_after_the_checks_survives_and_the_worktree_is_kept_as_removal_failed()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string notes = Path.Combine(_world.WorkingDirectory(thread), "notes.txt");
        Fixture.Signals.BeforeMergeRemovalGit = () =>
        {
            Fixture.Signals.BeforeMergeRemovalGit = null;
            File.WriteAllText(notes, "written after the checks\n");
            return Task.CompletedTask;
        };

        await KeptAsync(thread, MergeWatchStatus.KeptRemovalFailed);

        (File.ReadAllText(notes), LocalTip(pushed.Branch)).ShouldBe(("written after the checks\n", pushed.Commit));
    }

    [Fact]
    public async Task A_hook_of_the_users_that_reaches_the_worktree_keeps_it_after_the_merge_and_in_the_delete_question()
    {
        // Issue #48: the merge's removal and the question before deleting both say so; nothing is removed.
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        _world.PlainGit(_world.Repository, "config", "--global", "hook.tx.command", Path.Combine(folder, "hook.sh"));

        await KeptAsync(thread, MergeWatchStatus.KeptHooksReachTree);
        DeletionPrompt prompt = await Fixture.Engine.Threads.DescribeDeletionAsync(thread, Token);

        (prompt.HasWorktree, prompt.RemovalRefused, prompt.RefusedSetting).ShouldBe((true, true, "hook.tx.command"));
        (Directory.Exists(folder), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
    }

    [Fact]
    public async Task A_filter_of_the_users_an_agent_could_change_keeps_the_worktree_after_the_merge_and_says_its_changes_were_not_checked()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        _world.PlainGit(_world.Repository, "config", "--global", "filter.mine.clean", Path.Combine(_world.Repository, "filter.sh"));

        await KeptAsync(thread, MergeWatchStatus.KeptFiltersReachTree);
        DeletionPrompt prompt = await Fixture.Engine.Threads.DescribeDeletionAsync(thread, Token);

        (prompt.ChangesUnknown, prompt.RemovalRefused).ShouldBe((true, false));
        (Directory.Exists(folder), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Git_settings_in_the_project_keep_the_worktree_after_the_merge_and_the_delete_question_says_so(bool afterTheLook)
    {
        // Owner, 2026-12-23.
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        Task IncludeAsync()
        {
            Fixture.Signals.BeforeMergeRemovalGit = null;
            _world.PlainGit(_world.Repository, "config", "--global", "include.path", Path.Combine(_world.Repository, "team.gitconfig"));
            return Task.CompletedTask;
        }

        if (afterTheLook)
        {
            Fixture.Signals.BeforeMergeRemovalGit = IncludeAsync;
        }
        else
        {
            await IncludeAsync();
        }

        await KeptAsync(thread, MergeWatchStatus.KeptSettingsInProject);
        DeletionPrompt prompt = await Fixture.Engine.Threads.DescribeDeletionAsync(thread, Token);

        (prompt.SettingsInProject, prompt.ChangesUnknown, prompt.RemovalRefused).ShouldBe((true, true, false));
        (Directory.Exists(folder), LocalTip(pushed.Branch)).ShouldBe((true, pushed.Commit));
    }

    [Fact]
    public async Task A_configuration_refused_after_the_checks_deletes_nothing()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        string config = Path.Combine(_world.Repository, ".git", "config");
        string was = File.ReadAllText(config);
        Fixture.Signals.BeforeMergeRemovalGit = () =>
        {
            Fixture.Signals.BeforeMergeRemovalGit = null;
            File.AppendAllText(config, "[include]\n\tpath = elsewhere\n");
            return Task.CompletedTask;
        };

        await KeptAsync(thread, MergeWatchStatus.KeptRemovalFailed);
        File.WriteAllText(config, was);

        (Directory.Exists(folder), File.Exists(Path.Combine(folder, "src", "a.txt")), LocalTip(pushed.Branch)).ShouldBe((true, true, pushed.Commit));
    }

    [Fact]
    public async Task A_nested_repository_with_uncommitted_work_keeps_the_worktree()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, _) = await OpenedAsync(removeWhenMerged: true);
        string folder = _world.WorkingDirectory(thread);
        string work = Path.Combine(folder, "nested", "a.txt");
        Fixture.Signals.BeforeMergeRemovalHold = () =>
        {
            Fixture.Signals.BeforeMergeRemovalHold = null;
            Directory.CreateDirectory(Path.GetDirectoryName(work)!);
            _world.PlainGit(Path.GetDirectoryName(work)!, "init", "-q", "-b", "main");
            File.WriteAllText(work, "one\n");
            _world.PlainGit(Path.GetDirectoryName(work)!, "add", "-A");
            _world.PlainGit(Path.GetDirectoryName(work)!, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "nested");
            File.WriteAllText(work, "uncommitted\n");
            return Task.CompletedTask;
        };

        await KeptAsync(thread, MergeWatchStatus.KeptWorkTreeChanged);

        File.ReadAllText(work).ShouldBe("uncommitted\n");
    }

    [Fact]
    public async Task Deleting_with_remove_after_the_removal_leaves_a_new_branch_of_the_same_name_alone()
    {
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed);
        }

        _world.PlainGit(_world.Repository, "branch", pushed.Branch, "main");
        string mine = LocalTip(pushed.Branch)!;
        await Fixture.Engine.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        LocalTip(pushed.Branch).ShouldBe(mine);
    }

    [Fact]
    public async Task A_link_the_host_builds_outside_its_own_prefix_is_not_opened()
    {
        (ThreadId thread, _) = await OpenedAsync();
        Host.LinkBase = "https://github.com.example.invalid/";

        LinkOpening opened = await PullRequests.OpenLinkAsync(thread, Token);

        (opened, Fixture.LinkOpener.Opened.Count).ShouldBe((LinkOpening.NoLink, 0));
    }

    // AC-17: the Actions warning.

    [Fact]
    public async Task A_workflow_file_among_the_files_to_commit_shows_the_actions_warning()
    {
        ThreadId thread = await DoneAsync(folder => WriteWorkflowFile(folder));

        (await Commits.ReadStateAsync(thread, Token)).PullRequest.TouchesActions.ShouldBeTrue();
    }

    [Fact]
    public async Task A_workflow_file_only_in_a_commit_waiting_to_be_pushed_shows_the_actions_warning()
    {
        ThreadId thread = await DoneAsync(folder => WriteWorkflowFile(folder));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        (after.Files.Count, after.Push.SomethingToPush, after.PullRequest.TouchesActions).ShouldBe((0, true, true));
    }

    [Fact]
    public async Task Commits_waiting_to_be_pushed_whose_names_cannot_be_read_show_the_actions_warning()
    {
        // Re-review of stream B: names git cannot read warn, as a touch would. A base commit the repository lacks cannot be compared from.
        ThreadId thread = await DoneAsync(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        Fixture.Execute($"UPDATE thread_workspace SET base_commit = '{new string('b', 40)}'");
        await Fixture.RestartAsync();

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        (after.Push.SomethingToPush, after.PullRequest.TouchesActions).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_workflow_file_committed_after_the_last_push_shows_the_warning_until_it_is_pushed()
    {
        (ThreadId thread, _) = await PushedAsync(address: null);
        WriteWorkflowFile(_world.WorkingDirectory(thread));
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string commit = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, "CI") { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>().Commit.Commit;

        CommitState waiting = await Commits.ReadStateAsync(thread, Token);
        (await Commits.PushAsync(new PushRequest(thread, commit), Token)).ShouldBeOfType<BranchPushed>();
        CommitState pushed = await Commits.ReadStateAsync(thread, Token);

        (waiting.Files.Count, waiting.Push.SomethingToPush, waiting.PullRequest.TouchesActions, pushed.PullRequest.TouchesActions).ShouldBe((0, true, true, false));
    }

    [Fact]
    public async Task A_workflow_file_a_moved_record_of_the_remote_hides_is_still_said_and_one_already_pushed_is_not()
    {
        // Feature 0057: a command could have moved the ref that says what the remote has; the thread's start, and what Saffron pushed, are Saffron's own.
        ThreadId thread = await DoneAsync(WriteWorkflowFile);
        string worktree = _world.WorkingDirectory(thread);
        await CommitItAsync("CI");
        string branch = _world.PlainGit(worktree, "symbolic-ref", "--short", "HEAD").Trim();
        _world.PlainGit(worktree, "update-ref", "refs/remotes/origin/" + branch, "HEAD");
        File.WriteAllText(Path.Combine(worktree, "src", "a.txt"), "one\nTWO\n");
        CommitMade second = await CommitItAsync("Other");

        CommitState moved = await Commits.ReadStateAsync(thread, Token);
        (moved.Push.SomethingToPush, moved.PullRequest.TouchesActions, moved.PullRequest.ActionsAlreadyThere).ShouldBe((true, false, true));

        (await Commits.PushAsync(new PushRequest(thread, second.Commit), Token)).ShouldBeOfType<BranchPushed>();
        File.WriteAllText(Path.Combine(worktree, "src", "a.txt"), "one\nTWO\nthree\n");
        await CommitItAsync("Another");
        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.Push.SomethingToPush, after.PullRequest.TouchesActions).ShouldBe((true, false));

        async Task<CommitMade> CommitItAsync(string message)
        {
            CommitState state = await Commits.ReadStateAsync(thread, Token);
            return (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>().Commit;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_my_checkout_a_workflow_file_committed_with_no_known_remote_branch_shows_the_warning(bool touched)
    {
        ThreadId thread = await DoneAsync(folder => { if (touched) { WriteWorkflowFile(folder); } else { File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"); } }, placement: SnapshotWorld.Checkout);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        (after.Push.SomethingToPush, after.PullRequest.TouchesActions).ShouldBe((true, touched));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_colleagues_workflow_file_that_a_pull_brought_is_a_fact_and_one_of_the_users_own_is_the_warning(bool pulled)
    {
        // Second code review of feature 0057: the remote had it first, by its record.
        ThreadId thread = await DoneAsync(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"), placement: SnapshotWorld.Checkout);
        _world.PlainGit(_world.Repository, "push", "-q", "-u", "origin", "main");
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        string by = _world.Repository;
        if (pulled)
        {
            by = Path.Combine(_world.Root, "colleague");
            _world.PlainGit(_world.Root, "-c", "protocol.file.allow=always", "clone", "-q", Remote, by);
        }

        WriteWorkflowFile(by);
        _world.PlainGit(by, "add", "-A");
        _world.PlainGit(by, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "CI");
        if (pulled)
        {
            _world.PlainGit(by, "push", "-q", "origin", "main");
            _world.PlainGit(_world.Repository, "-c", "protocol.file.allow=always", "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "pull", "-q", "--no-rebase", "--no-edit");
        }

        CommitState after = await Commits.ReadStateAsync(thread, Token);

        (after.Push.SomethingToPush, after.PullRequest.TouchesActions, after.PullRequest.ActionsAlreadyThere).ShouldBe((true, !pulled, pulled));
    }

    [Theory]
    [InlineData("the first commit")]
    [InlineData("a later one")]
    public async Task A_workflow_file_from_before_the_thread_that_the_push_sends_shows_the_warning(string where)
    {
        ThreadId thread = await DoneAsync(
            folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"), placement: SnapshotWorld.Checkout,
            before: () =>
            {
                WriteWorkflowFile(_world.Repository);
                _world.PlainGit(_world.Repository, "add", "-A");
                _world.PlainGit(_world.Repository, ["-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", .. where == "the first commit" ? (string[])["--amend"] : [], "-m", "CI"]);
            });
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();

        CommitState after = await Commits.ReadStateAsync(thread, Token);
        (after.Push.Outside?.Earlier, after.PullRequest.TouchesActions).ShouldBe((where == "the first commit" ? 1 : 2, true));

        // And not once the remote has them.
        _world.PlainGit(_world.Repository, "push", "-q", "origin", "HEAD~1:refs/heads/main");
        CommitState there = await Commits.ReadStateAsync(thread, Token);
        (there.Push.SomethingToPush, there.PullRequest.TouchesActions, there.PullRequest.ActionsAlreadyThere).ShouldBe((true, false, false));
    }

    // AC-14: the link.

    [Fact]
    public async Task The_link_Saffron_built_itself_is_opened_through_the_platforms_launcher()
    {
        (ThreadId thread, _) = await OpenedAsync();

        LinkOpening opened = await PullRequests.OpenLinkAsync(thread, Token);

        (opened, Fixture.LinkOpener.Opened.Single().AbsoluteUri).ShouldBe((LinkOpening.Opened, $"https://github.com/{Owner}/{Name}/pull/12"));
    }

    // AC-3: the pasted token.

    [Fact]
    public async Task A_pasted_token_is_checked_with_the_host_then_kept_in_the_keychain_only()
    {
        (ThreadId thread, _) = await PushedAsync();

        TokenSaveResult saved = await PullRequests.SaveTokenAsync(thread, new SecretText(SavedToken), Token);
        HostTokenState state = await PullRequests.ReadTokenStateAsync(thread, Token);

        (saved, state, Host.Calls.Single().Method, Host.Calls.Single().Token).ShouldBe((TokenSaveResult.Saved, HostTokenState.Saved, "repository", SavedToken));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("")]
    public async Task A_pasted_token_of_the_wrong_shape_is_never_sent(string token)
    {
        (ThreadId thread, _) = await PushedAsync();

        (await PullRequests.SaveTokenAsync(thread, new SecretText(token), Token), Host.Calls.Count).ShouldBe((TokenSaveResult.BadShape, 0));
    }

    [Fact]
    public async Task A_pasted_token_the_host_refuses_is_not_kept()
    {
        (ThreadId thread, _) = await PushedAsync();
        Host.QueueRepository(new HostFailed<HostedRepository>(PullRequestCodes.TokenRefused));

        (await PullRequests.SaveTokenAsync(thread, new SecretText(SavedToken), Token), await PullRequests.ReadTokenStateAsync(thread, Token))
            .ShouldBe((TokenSaveResult.Refused, HostTokenState.None));
    }

    // AC-15: the log.

    [Fact]
    public async Task No_token_title_body_repository_or_check_name_reaches_the_log()
    {
        Host.QueueChecks(new HostSucceeded<ChecksReport>(new ChecksReport([new CheckResult("check-name-61be", CheckState.Failed)], false)));
        Host.DefaultState = PullRequestState.Merged;
        (ThreadId thread, PushMade pushed) = await OpenedAsync(removeWhenMerged: true);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.PullRequest is { Watch.Status: MergeWatchStatus.Removed, Checks.Status: ChecksStatus.Failed });
        }

        await Fixture.Engine.StopAsync(Token);
        string log = string.Join("\n", Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText));

        foreach (string secret in new[] { SavedToken, Title, Body, Owner, Name, "check-name-61be", pushed.Branch, pushed.Branch.Split('/')[^1] })
        {
            log.ShouldNotContain(secret);
        }

        log.ShouldContain("1274");
    }

    // AC-18: agents never.

    [Fact]
    public async Task Neither_the_helpers_token_nor_the_saved_one_reaches_an_agent_a_command_an_event_the_store_or_the_log()
    {
        // ADR 0076: a token is never logged, written to a file, put on a command line or in an event or the store, or given to an agent
        // or a command. Two canaries, the helper's and the saved one, go through an opening, a checks wait (with an agent turn in the
        // same thread while the wait holds the helper's token: infosec over feature 0036, L-4) and a merge round; then a workflow step
        // runs a command in the project. The log folder is searched too. Core gives the provider no environment (TurnRequest has none),
        // so the CLI child's environment is the adapter's fixed list (SpawnContractTests).
        const string HelperCanary = "helper-canary-7d1f0b";
        File.AppendAllText(Path.Combine(_world.Home, ".gitconfig"), $"[credential]\n\thelper = \"!f() {{ echo username=x-access-token; echo password={HelperCanary}; }}; f\"\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "canary.yml"), """
            name: Canary
            steps:
              - agent: developer
              - id: env
                run: "env"
            """);
        Host.QueueOpen(new HostFailed<OpenedPullRequest>(PullRequestCodes.TokenRefused));
        Host.DefaultChecks = new ChecksReport([new CheckResult("slow", CheckState.Running)], false);
        (ThreadId first, _) = await OpenedAsync(removeWhenMerged: true);

        // The checks wait is running with the helper's token in hand: an agent turn in the same thread now.
        int turns = Fixture.Provider.Requests.Count;
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "later.txt"), "later\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        (await _world.Threads.SendAsync(first, "One more thing", Token)).ShouldBe(SendBlock.None);
        await WaitForStateAsync(first, ThreadState.Done);
        (Fixture.Provider.Requests.Count - turns, Host.Calls.Any(call => call.Method == "checks")).ShouldBe((1, true));
        File.Delete(Path.Combine(_world.WorkingDirectory(first), "src", "later.txt"));
        Host.DefaultChecks = new ChecksReport([new CheckResult("lint", CheckState.Passed)], false);
        Host.DefaultState = PullRequestState.Merged;
        await NextReadAsync(ThreadEngine.MergeInterval);
        await RemovedAsync(first);
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId second = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:canary", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(second))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await _world.Threads.AnswerAsync(second, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        await Fixture.Engine.StopAsync(Token);

        // The tokens went where they should: the opening the helper's then the saved one after the host refused it; every checks read
        // (the user's wait) the helper's; the quiet merge check the saved one, with no helper asked (L-1).
        static string Of(FakeHostCall call) => call.Token == HelperCanary ? "helper" : call.Token == SavedToken ? "saved" : "other";
        string.Join(";", Host.Calls.GroupBy(call => call.Method).OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => group.Key + ":" + string.Join(",", group.Select(Of).Distinct())))
            .ShouldBe("checks:helper;open:helper,saved;pull_request:saved");
        Fixture.Column("SELECT json_extract(payload_json, '$.output.exit_code') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'env'").ShouldBe(["0"]);
        string sent = string.Join("\n", Fixture.Provider.Requests.SelectMany(request => (string?[])[
            request.UserMessage, request.InstructionsFile is string file && File.Exists(file) ? File.ReadAllText(file) : null]));
        string commands = string.Join("\n", Fixture.CommandSandbox.Started.SelectMany(policy => policy.Environment.Select(pair => pair.Key + "=" + pair.Value)));
        string events = string.Join("\n", Fixture.Column("SELECT payload_json FROM event"));
        string files = string.Join("\n", Directory.EnumerateFiles(_world.Root, "*", SearchOption.AllDirectories)
            .Where(path => path != Path.Combine(_world.Home, ".gitconfig"))
            .Select(path => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path))));
        string logs = string.Join("\n", Directory.EnumerateFiles(Fixture.LogDirectory, "*", SearchOption.AllDirectories).Select(path => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path))));
        (Fixture.CommandSandbox.Started.Count > 1, sent.Contains(SaffronPreamble.Heading, StringComparison.Ordinal), sent.Contains("One more thing", StringComparison.Ordinal), logs.Contains("1271", StringComparison.Ordinal))
            .ShouldBe((true, true, true, true));
        foreach (string canary in new[] { HelperCanary, SavedToken })
        {
            (sent.Contains(canary, StringComparison.Ordinal), commands.Contains(canary, StringComparison.Ordinal), events.Contains(canary, StringComparison.Ordinal),
                files.Contains(canary, StringComparison.Ordinal), logs.Contains(canary, StringComparison.Ordinal)).ShouldBe((false, false, false, false, false), canary);
        }
    }

    // Helpers.

    /// <summary>A one-agent New worktree thread's change committed without review; the repository has its bare remote.</summary>
    private async Task<(ThreadId Thread, string Commit, string Branch)> CommittedAsync()
    {
        _world.MakeRepository();
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Remote);
        _world.PlainGit(_world.Repository, "remote", "add", "origin", Remote);
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        Committed committed = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>();
        return (thread, committed.Commit.Commit, committed.Commit.Branch);
    }

    /// <summary>The thread's branch pushed to the bare remote, then <c>origin</c>'s address set to <paramref name="address"/> (null: left a folder).</summary>
    private async Task<(ThreadId Thread, PushMade Pushed)> PushedAsync(string? address = $"https://github.com/{Owner}/{Name}.git")
    {
        (ThreadId thread, string commit, _) = await CommittedAsync();
        PushMade pushed = (await Commits.PushAsync(new PushRequest(thread, commit), Token)).ShouldBeOfType<BranchPushed>().Push;
        if (address is not null)
        {
            SetFetchAddress(address);
        }

        return (thread, pushed);
    }

    /// <summary>A pull request opened for the pushed thread, with a saved token; its first checks read made.</summary>
    private async Task<(ThreadId Thread, PushMade Pushed)> OpenedAsync(bool removeWhenMerged = false)
    {
        (ThreadId thread, PushMade pushed) = await PushedAsync();
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        if (removeWhenMerged)
        {
            (await PullRequests.SetRemoveWhenMergedAsync(thread, removeOn: true, Token)).ShouldBeTrue();
        }

        int calls = Host.Calls.Count;
        Host.HeadCommit = null;
        Host.SetHead(Host.NextNumber, pushed.Commit);
        await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token);
        await Host.CalledAsync(calls + 2).WaitAsync(Patience.Limit, Token);
        return (thread, pushed);
    }

    /// <summary>A workflow thread held at its publish step, which asks for a pull request; the developer returned a draft.</summary>
    private async Task<ThreadId> HeldAsync()
    {
        _world.MakeRepository();
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Remote);
        _world.PlainGit(_world.Repository, "remote", "add", "origin", Remote);
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"))
            .Emit(new OutputReturned("""{"summary":"Made it.","pr_draft":"PR-draft-text."}""")).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.Header?.PublishStep is not null,
            refuted: seen => seen.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped ? $"Came to rest as {seen.Header.State}." : null);
        return thread;
    }

    /// <summary>A merge check of the thread, started by the user opening it, kept everything for <paramref name="status"/>.</summary>
    private async Task KeptAsync(ThreadId thread, MergeWatchStatus status)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.PullRequest?.Watch.Status == status);
        view.Items.OfType<MergeOutcomeItem>().Single().Outcome.ShouldBe(status);
    }

    /// <summary>Waits until the engine has armed its next wait <paramref name="interval"/> from now, then moves the clock to it.</summary>
    private async Task NextReadAsync(TimeSpan interval)
    {
        await _time.ArmedAsync(wait => IsAbout(wait, interval), Token).WaitAsync(Patience.Limit, Token);
        _time.Advance(interval);
    }

    /// <summary>Whether a timer's <paramref name="wait"/> is <paramref name="interval"/>, less the moments a read took.</summary>
    private static bool IsAbout(TimeSpan wait, TimeSpan interval) => wait <= interval && wait > interval - TimeSpan.FromSeconds(5);

    /// <summary>A one-agent New worktree thread that made its change with <paramref name="act"/>; the repository has its bare remote.</summary>
    private async Task<ThreadId> DoneAsync(Action<string> act, string? workflow = null, Placement? placement = null, Action? before = null)
    {
        _world.MakeRepository();
        before?.Invoke();
        _world.PlainGit(_world.Root, "init", "-q", "--bare", "-b", "main", Remote);
        _world.PlainGit(_world.Repository, "remote", "add", "origin", Remote);
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Acting(act).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        if (workflow is not null)
        {
            Fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass","summary":"Fine."}"""));
        }

        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", placement ?? SnapshotWorld.Worktree, workflow ?? "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        return thread;
    }

    private static void WriteWorkflowFile(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, ".github", "workflows"));
        File.WriteAllText(Path.Combine(folder, ".github", "workflows", "ci.yml"), "on: push\n");
    }

    /// <summary>A second worktree thread in the same project, its change committed, pushed to the bare remote and opened as <paramref name="number"/>, watched.</summary>
    private async Task<ThreadId> AnotherOpenedAsync(int number)
    {
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", Remote);
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "src", "c.txt"), "three\n")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it too", SnapshotWorld.Worktree, "developer", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await WaitForStateAsync(thread, ThreadState.Done);
        CommitState state = await Commits.ReadStateAsync(thread, Token);
        string commit = (await Commits.CommitWithoutReviewAsync(new CommitRequest(thread, state.Tree!, Message) { Listed = state.Listed }, Token)).ShouldBeOfType<Committed>().Commit.Commit;
        (await Commits.PushAsync(new PushRequest(thread, commit), Token)).ShouldBeOfType<BranchPushed>();
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", $"https://github.com/{Owner}/{Name}.git");
        (await PullRequests.SetRemoveWhenMergedAsync(thread, removeOn: true, Token)).ShouldBeTrue();
        Host.NextNumber = number;
        Host.SetHead(number, commit);
        int calls = Host.Calls.Count;
        (await PullRequests.OpenAsync(new OpenPullRequestRequest(thread, Edit()), Token)).ShouldBeOfType<PullRequestOpened>().PullRequest.Number.ShouldBe(number);
        await Host.CalledAsync(calls + 2).WaitAsync(Patience.Limit, Token);
        return thread;
    }

    /// <summary>A thread's change made, the repository's <c>origin</c> fetching from github.com and pushing to the bare remote, with a saved token.</summary>
    /// <param name="reviewed">A developer then a reviewer that passes, so the change can be committed with review.</param>
    private async Task<(ThreadId Thread, string Branch)> DoneThenGithubFetchAsync(bool reviewed = false)
    {
        string? workflow = null;
        if (reviewed)
        {
            WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [pass, pass_with_comments, block] }\n  summary: { type: text }\n");
            WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "reviewed.yml"), "name: Reviewed\nsteps:\n  - agent: developer\n  - agent: reviewer\n");
            workflow = "workflow:reviewed";
        }

        ThreadId thread = await DoneAsync(folder => File.WriteAllText(Path.Combine(folder, "src", "a.txt"), "one\nTWO\n"), workflow);
        _world.PlainGit(_world.Repository, "remote", "set-url", "--push", "origin", Remote);
        SetFetchAddress($"https://github.com/{Owner}/{Name}.git");
        Fixture.Secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        return (thread, string.Empty);
    }

    /// <summary>A follow-up turn of the thread, running and held until the test releases it; it then returns the developer's output.</summary>
    private async Task<TurnGate> TurnHeldAsync(ThreadId thread)
    {
        TurnGate hold = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        (await _world.Threads.SendAsync(thread, "One more thing", Token)).ShouldBe(SendBlock.None);
        await hold.Reached.WaitAsync(Patience.Limit, Token);
        return hold;
    }

    /// <summary>Waits for the watch to remove the thread's worktree; fails at once if it kept everything instead.</summary>
    private async Task RemovedAsync(ThreadId thread)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(
            seen => seen.PullRequest?.Watch.Status == MergeWatchStatus.Removed,
            refuted: seen => seen.Items.OfType<MergeOutcomeItem>().FirstOrDefault(item => item.Outcome != MergeWatchStatus.Removed) is MergeOutcomeItem kept ? $"Kept: {kept.Outcome}." : null);
    }

    /// <summary>How many times the watch has ended keeping or removing: <c>worktree_kept</c> and <c>worktree_removed_after_merge</c> events.</summary>
    private int OutcomeEvents() =>
        int.Parse(Fixture.Column("SELECT count(*) FROM event WHERE kind IN ('worktree_kept', 'worktree_removed_after_merge')").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private static void MakeFifo(string path)
    {
        using System.Diagnostics.Process made = System.Diagnostics.Process.Start("mkfifo", [path]);
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }

    private void SetFetchAddress(string address) => _world.PlainGit(_world.Repository, "remote", "set-url", "origin", address);

    private int PublishFinishedCount() =>
        int.Parse(Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'publish'").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private string? RemoteTip(string branch)
    {
        (int exit, string output, _) = _world.TryPlainGit(Remote, "rev-parse", "--verify", "-q", "refs/heads/" + branch);
        return exit == 0 ? output.Trim() : null;
    }

    private string? LocalTip(string branch)
    {
        (int exit, string output, _) = _world.TryPlainGit(_world.Repository, "rev-parse", "--verify", "-q", "refs/heads/" + branch);
        return exit == 0 ? output.Trim() : null;
    }

    private async Task WaitForStateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }
}
