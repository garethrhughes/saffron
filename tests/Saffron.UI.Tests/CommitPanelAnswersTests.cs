using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0047, round B (CommitPanel.dc.html): who is waited for, the marks, what was done as a list, and what the footer holds in each state.</summary>
public sealed class CommitPanelAnswersTests : IDisposable
{
    private const string Head = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly CommitMade Made = new(Head, Head[..7], "feat/provider-interface", "Put model calls behind a Provider", WithoutReview: false, [], DateTimeOffset.UnixEpoch);

    private static readonly PushFacts ToOrigin = new(PushUnavailable.None, "origin", "feat/provider-interface", "feat/provider-interface", Head, SomethingToPush: true, UpstreamSet: false);

    private static readonly PullRequestFacts OnGitHub = new(PullRequestUnavailable.None) { Host = "github.com", Repository = "saffron-app/saffron", RemoveWhenMergedOffered = true };

    private static readonly PullRequestView Open12 = new(12, "github.com", Draft: true, AlreadyOpen: false, ChecksLine.Waiting, MergeWatchLine.Off);

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public CommitPanelAnswersTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            PullRequests = _harness.World.PullRequests,
        };
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState WithChanges(params ReviewerCheck[] reviewers) =>
        new(Thread, CommitUnavailable.None, "tree-1", [new ChangedFile("1", ChangeKind.Modified, "src/a.ts")], MoreFiles: 0,
            new ReviewCheck(reviewers.All(check => check.Status == ReviewerStatus.Passed), reviewers), LastCommit: null)
        {
            Push = ToOrigin,
        };

    private static CommitState NothingLeft(PullRequestView? opened = null, bool pushed = true) =>
        new(Thread, CommitUnavailable.None, "tree-1", [], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: Made)
        {
            Push = ToOrigin with { SomethingToPush = !pushed, UpstreamSet = pushed },
            PullRequest = OnGitHub with { Opened = opened },
        };

    private static ReviewerCheck Reviewer(string agent, ReviewerStatus status) => new(agent, ReviewRuleView.DefaultCondition, status, null);

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting && !_panel.IsDraftingPullRequest);
    }

    // DQ-202, DQ-211.

    [Theory]
    [InlineData("Waiting for infosec to pass these changes.", "infosec")]
    [InlineData("Waiting for reviewer and infosec to pass these changes.", "reviewer", "infosec")]
    [InlineData("Waiting for reviewer, infosec and mine\uFFFD to pass these changes.", "reviewer", "infosec", "mine\u202E")]
    public async Task The_strip_names_who_is_waited_for(string words, params string[] waitedFor)
    {
        await ShowAsync(WithChanges([Reviewer("done", ReviewerStatus.Passed), .. waitedFor.Select(agent => Reviewer(agent, ReviewerStatus.NotReviewed))]));

        _harness.Ui.Run(() => (_panel.ShowsRuleLine, _panel.RuleLine)).ShouldBe((true, words));
    }

    [Fact]
    public async Task A_reviewers_line_has_the_ok_tick_once_it_passed_and_the_warn_triangle_until_then()
    {
        await ShowAsync(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed), Reviewer("infosec", ReviewerStatus.ChangedSinceReview)));

        _harness.Ui.Run(() => _panel.Reviewers.Select(line => (line.Mark, line.Text)).ToList()).ShouldBe(
        [
            (StatusMarkKind.Done, "reviewer passed these changes"),
            (StatusMarkKind.Caution, "infosec passed an earlier version, and the files changed since"),
        ]);
    }

    // DQ-203, DQ-213: the line about who runs git makes room for the button.

    [Theory]
    [InlineData(ReviewerStatus.NotReviewed, true, false)]
    [InlineData(ReviewerStatus.Passed, false, true)]
    public async Task Commit_without_review_stands_in_place_of_the_line_about_git_while_the_rule_is_not_met(ReviewerStatus status, bool button, bool line)
    {
        await ShowAsync(WithChanges(Reviewer("reviewer", status)));

        _harness.Ui.Run(() => (_panel.ShowsCommitWithoutReview, _panel.ShowsGitLine, _panel.ShowsCommitButton)).ShouldBe((button, line, true));
    }

    // DQ-205, DQ-210, DQ-255: what was done, as a list.

    [Fact]
    public async Task With_everything_committed_what_was_done_is_listed_and_no_commit_is_offered()
    {
        await ShowAsync(NothingLeft(Open12));

        _harness.Ui.Run(() => (_panel.ShowsNothingToCommit, _panel.ShowsBranchList, Said(_panel.CommittedRuns), Said(_panel.PushedRuns), _panel.PullRequestLinkText, _panel.IsDraftPullRequest, _panel.ShowsCommitButton))
            .ShouldBe((true, true, "Committed a1b2c3d on feat/provider-interface", "Pushed to origin as feat/provider-interface", "#12 on GitHub", true, false));
        _harness.Ui.Run(() => _panel.CommittedRuns.Single(run => run.Style == DialogRunStyle.Literal).Text).ShouldBe("a1b2c3d");
    }

    /// <summary>Infosec, L-4: the marks of the thread's own rows, in the same warn ink.</summary>
    [Theory]
    [InlineData(false, false, "", "")]
    [InlineData(true, false, "without review", "")]
    [InlineData(false, true, "without hooks", "without hooks")]
    [InlineData(true, true, "without review, without hooks", "without hooks")]
    public async Task What_was_left_out_of_a_commit_and_a_push_is_marked_in_warn(bool withoutReview, bool withoutHooks, string committed, string pushed)
    {
        await ShowAsync(NothingLeft() with { LastCommit = Made with { WithoutReview = withoutReview, WithoutHooks = withoutHooks }, PushedWithoutHooks = withoutHooks });

        _harness.Ui.Run(() => (Marks(_panel.CommittedRuns), Marks(_panel.PushedRuns))).ShouldBe((committed, pushed));
        _harness.Ui.Run(() => Said(_panel.CommittedRuns)).ShouldBe("Committed a1b2c3d on feat/provider-interface" + (committed.Length > 0 ? ", " + committed : string.Empty));
        _harness.Ui.Run(() => Said(_panel.PushedRuns)).ShouldBe("Pushed to origin as feat/provider-interface" + (pushed.Length > 0 ? ", " + pushed : string.Empty));

        static string Marks(IReadOnlyList<DialogRun> runs) => string.Join(", ", runs.Where(run => run.Style == DialogRunStyle.Warn).Select(run => run.Text));
    }

    [Fact]
    public async Task A_push_just_made_without_hooks_is_marked_before_any_state_says_so()
    {
        await ShowAsync(NothingLeft(pushed: false));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CanGoWithoutHooks && _panel.WithoutHooksText.Length > 0);
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.Ui.Run(() => (_panel.PushedRuns[^1], _panel.PushedLine.EndsWith(", without hooks", StringComparison.Ordinal))).ShouldBe((new DialogRun("without hooks", DialogRunStyle.Warn), true));
    }

    /// <summary>Infosec, L-2: a project's own agent is never read as the user's of the same name.</summary>
    [Fact]
    public void A_projects_own_reviewer_is_marked_wherever_the_rule_is_said()
    {
        CommitSentences.Reviewer(Reviewer("triage", ReviewerStatus.Passed) with { FromProject = true }).ShouldBe("triage · project passed these changes");
        CommitSentences.Reviewer(Reviewer("triage", ReviewerStatus.Passed)).ShouldBe("triage passed these changes");
        CommitSentences.RuleSummary(new ReviewRuleView("p", [new("reviewer", "ok == true"), new("triage", "ok == true", FromProject: true)], IsDefault: false, null, null))
            .ShouldBe("reviewer, triage · project");
    }

    [Fact]
    public async Task A_commit_that_is_not_pushed_is_listed_without_a_push()
    {
        await ShowAsync(NothingLeft(pushed: false));

        _harness.Ui.Run(() => (Said(_panel.CommittedRuns).Length > 0, Said(_panel.PushedRuns), _panel.ShowsPushOffer)).ShouldBe((true, string.Empty, true));
    }

    [Fact]
    public async Task When_something_changes_again_the_files_come_back_and_the_list_stays()
    {
        await ShowAsync(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed)) with { LastCommit = Made });

        _harness.Ui.Run(() => (_panel.HasChanges, _panel.ShowsBranchList, _panel.ShowsNothingToCommit)).ShouldBe((true, true, false));
    }

    [Fact]
    public async Task A_thread_that_did_nothing_yet_has_no_list()
    {
        await ShowAsync(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed)));

        _harness.Ui.Run(() => _panel.ShowsBranchList).ShouldBeFalse();
    }

    // DQ-256, DQ-257: the marks.

    [Theory]
    [InlineData(ChecksStatus.Running, StatusMarkKind.Working)]
    [InlineData(ChecksStatus.Passed, StatusMarkKind.Done)]
    [InlineData(ChecksStatus.Failed, StatusMarkKind.Stopped)]
    [InlineData(ChecksStatus.NoChecks, StatusMarkKind.Waiting)]
    [InlineData(ChecksStatus.StoppedWaiting, StatusMarkKind.Waiting)]
    [InlineData(ChecksStatus.CouldNotCheck, StatusMarkKind.Caution)]
    public async Task The_checks_have_the_mark_of_where_they_stand(ChecksStatus status, StatusMarkKind mark)
    {
        await ShowAsync(NothingLeft(Open12 with { Checks = new ChecksLine(status, 4, 1, 1, 2, ["build"]) }));

        _harness.Ui.Run(() => _panel.ChecksMark).ShouldBe(mark);
    }

    [Theory]
    [InlineData(MergeWatchStatus.Removed, StatusMarkKind.Done)]
    [InlineData(MergeWatchStatus.KeptWorkTreeChanged, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.KeptBranchMoved, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.KeptRemovalFailed, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.KeptHooksReachTree, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.KeptHeadElsewhere, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.CouldNotCheck, StatusMarkKind.Caution)]
    [InlineData(MergeWatchStatus.KeptClosedUnmerged, StatusMarkKind.Waiting)]
    [InlineData(MergeWatchStatus.KeptWatchExpired, StatusMarkKind.Waiting)]
    public async Task The_merge_has_the_mark_of_how_it_ended(MergeWatchStatus status, StatusMarkKind mark)
    {
        await ShowAsync(NothingLeft(Open12 with { Watch = new MergeWatchLine(status), RemoveWhenMerged = true }));

        _harness.Ui.Run(() => (_panel.ShowsMergeWatchLine, _panel.MergeWatchMark)).ShouldBe((true, mark));
    }

    [Theory]
    [InlineData(MergeWatchStatus.Watching, "Watching for the merge")]
    [InlineData(MergeWatchStatus.WaitsForShell, "Kept while your shell is open")]
    [InlineData(MergeWatchStatus.Off, "The thread and its history stay")]
    public async Task While_the_merge_is_watched_for_the_switch_says_so_under_its_name(MergeWatchStatus status, string caption)
    {
        await ShowAsync(NothingLeft(Open12 with { Watch = new MergeWatchLine(status), RemoveWhenMerged = status != MergeWatchStatus.Off }));

        _harness.Ui.Run(() => (_panel.ShowsRemoveToggle, _panel.RemoveCaption, _panel.ShowsMergeWatchLine)).ShouldBe((true, caption, false));
    }

    // DQ-204, DQ-216, DQ-244, DQ-249: a switch that can't be used isn't drawn.

    [Fact]
    public async Task With_several_remotes_the_command_to_set_one_is_a_literal_and_the_pull_request_does_not_repeat_the_reason()
    {
        await ShowAsync(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed)) with
        {
            Push = new PushFacts(PushUnavailable.SeveralRemotes, null, null, null, null, SomethingToPush: false, UpstreamSet: false),
            PullRequest = new PullRequestFacts(PullRequestUnavailable.NoPushDestination),
        });

        _harness.Ui.Run(() => _panel.PushCaptionRuns.Select(run => (run.Text, run.Style)).ToList()).ShouldBe(
        [
            ("Several remotes, and none is this branch's upstream. Set one with ", DialogRunStyle.Plain),
            ("git branch --set-upstream-to", DialogRunStyle.Literal),
        ]);
        _harness.Ui.Run(() => (_panel.ShowsPushToggle, _panel.ShowsPullRequestRow, _panel.ShowsPullRequestToggle, _panel.PullRequestCaption, _panel.ShowsRemoveRow))
            .ShouldBe((false, true, false, "Nothing to push to yet", false));
    }

    [Fact]
    public async Task What_a_head_can_not_do_yet_keeps_its_name_and_says_so()
    {
        using CommitViewModel panel = new(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard));
        _harness.World.Commits.Set(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed)));
        await _harness.Ui.RunAsync(panel.RefreshAsync).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Ui.Run(() => (panel.ShowsPullRequestRow, panel.ShowsPullRequestToggle, panel.PullRequestCaption, panel.ShowsRemoveRow, panel.ShowsRemoveToggle, panel.RemoveCaption))
            .ShouldBe((true, false, "Comes in a later update", true, false, "Comes in a later update"));
    }

    // DQ-253: where the saved token's line stands.

    [Fact]
    public async Task The_saved_tokens_line_is_in_the_footer_with_nothing_to_commit_and_under_the_fields_otherwise()
    {
        _harness.World.PullRequests.TokenState = HostTokenState.Saved;
        await ShowAsync(NothingLeft(Open12));
        (bool Footer, bool Body, bool Git) nothing = _harness.Ui.Run(() => (_panel.ShowsTokenInFooter, _panel.ShowsTokenInBody, _panel.ShowsGitLine));
        await ShowAsync(WithChanges(Reviewer("reviewer", ReviewerStatus.Passed)) with { PushOn = true, PullRequest = OnGitHub with { On = true } });

        (nothing, _harness.Ui.Run(() => (_panel.ShowsTokenInFooter, _panel.ShowsTokenInBody, _panel.ShowsGitLine))).ShouldBe(((true, false, false), (false, true, true)));
    }

    // DQ-246: the progress and Cancel take the footer.

    [Fact]
    public async Task While_a_push_runs_the_footer_holds_its_progress_and_cancel_alone()
    {
        await ShowAsync(NothingLeft(pushed: false));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Commits.PushHold = hold;

        Task push = _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.World.Commits.PushStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.IsPushing);
        (string, bool, bool, bool) during = _harness.Ui.Run(() => (_panel.PushProgressLine, _panel.ShowsGitLine, _panel.ShowsPushOffer, _panel.ShowsNothingToCommit));
        hold.SetResult();
        await push.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        during.ShouldBe(("Pushing to origin…", false, false, false));
    }

    private static string Said(IReadOnlyList<DialogRun> runs) => string.Concat(runs.Select(run => run.Text));
}
