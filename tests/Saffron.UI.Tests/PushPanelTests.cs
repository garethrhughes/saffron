using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0035 (slice 5b; frame WsDone): the Commit panel's push. The switch starts as the project last left it and is kept when
/// pressed (AC-9); its caption names the destination, or says why there is none (AC-5, DQ-244); the primary button reads "Commit
/// and push" with it on; a Push offer with nothing to commit (AC-10); progress and Cancel, and a sentence for each refusal with
/// git's own reason under it (AC-6, DQ-246); the pre-push line and the hooks question's wording (AC-8, DQ-247); and the publish
/// stop's answers (AC-2, DQ-248).
/// </summary>
public sealed class PushPanelTests : IDisposable
{
    private const string Tree = "tree-1";

    private const string Head = "0123456789abcdef0123456789abcdef01234567";

    private const string Branch = "saffron/provider-interface";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly IReadOnlyList<ChangedFile> OneFile = [new("1", ChangeKind.Modified, "src/core/session.ts")];

    private static readonly PushFacts ToOrigin = new(PushUnavailable.None, "origin", Branch, Branch, Head, SomethingToPush: true, UpstreamSet: false);

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public PushPanelTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread);
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState WithChanges(PushFacts push, bool pushOn = false) =>
        new(Thread, CommitUnavailable.None, Tree, OneFile, MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null)
        {
            Push = push,
            PushOn = pushOn,
        };

    private static CommitState NothingToCommit(PushFacts push) =>
        new(Thread, CommitUnavailable.None, Tree, [], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null) { Push = push };

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
    }

    // AC-9: the switch is remembered per project.

    [Fact]
    public async Task The_push_switch_starts_as_the_project_last_left_it()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));

        _harness.Ui.Run(() => (_panel.ShowsPushSwitch, _panel.PushOn)).ShouldBe((true, true));
    }

    [Fact]
    public async Task The_push_switch_is_off_the_first_time_in_a_project()
    {
        await ShowAsync(WithChanges(ToOrigin));

        _harness.Ui.Run(() => _panel.PushOn).ShouldBeFalse();
    }

    [Fact]
    public async Task Pressing_the_push_switch_turns_it_on_and_keeps_it_for_the_project()
    {
        await ShowAsync(WithChanges(ToOrigin));

        await _harness.Ui.RunAsync(() => _panel.TogglePushCommand.ExecuteAsync(null));

        (_harness.Ui.Run(() => _panel.PushOn), string.Join(",", _harness.World.Commits.PushSwitches)).ShouldBe((true, "True"));
    }

    [Fact]
    public async Task The_switch_says_whether_it_is_on_to_a_screen_reader()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));

        _harness.Ui.Run(() => _panel.PushSwitchName).ShouldBe("Push the branch, on. To origin, as saffron/provider-interface");
    }

    // AC-5, DQ-244: the caption names the destination, or says why there is none.

    [Fact]
    public async Task The_caption_names_the_remote_and_the_destination_branch()
    {
        await ShowAsync(WithChanges(ToOrigin));

        _harness.Ui.Run(() => _panel.PushCaption).ShouldBe("To origin, as saffron/provider-interface");
    }

    [Theory]
    [InlineData(PushUnavailable.NoRemote, "No remote to push to")]
    [InlineData(PushUnavailable.SeveralRemotes, "Several remotes and none set as this branch's upstream: set one with git branch --set-upstream-to")]
    [InlineData(PushUnavailable.Detached, "Not on a branch")]
    [InlineData(PushUnavailable.UpstreamNameDiffers, "This branch tracks a branch of another name: push it by hand")]
    public async Task Without_a_destination_the_switch_is_not_offered_and_the_row_says_why(PushUnavailable why, string caption)
    {
        await ShowAsync(WithChanges(new PushFacts(why, null, null, null, null, SomethingToPush: false, UpstreamSet: false), pushOn: true));

        _harness.Ui.Run(() => (_panel.ShowsPushSwitch, _panel.PushCaption, _panel.CommitButtonText)).ShouldBe((false, caption, CommitSentences.Commit));
    }

    [Fact]
    public void Every_reason_without_a_destination_has_its_own_sentence() =>
        Enum.GetValues<PushUnavailable>().Where(why => why != PushUnavailable.None).Select(CommitSentences.NoDestination).Distinct().Count()
            .ShouldBe(Enum.GetValues<PushUnavailable>().Length - 1);

    // AC-9 (WsDone): the primary button's words.

    [Fact]
    public async Task With_push_on_and_something_to_commit_the_button_reads_commit_and_push()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));

        _harness.Ui.Run(() => _panel.CommitButtonText).ShouldBe("Commit and push");
    }

    [Fact]
    public async Task With_push_off_the_button_reads_commit()
    {
        await ShowAsync(WithChanges(ToOrigin));

        _harness.Ui.Run(() => _panel.CommitButtonText).ShouldBe("Commit");
    }

    [Fact]
    public async Task Commit_and_push_asks_the_engine_to_push_after_the_commit_and_says_both()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.World.Commits.Requests.Single().Request.Push.ShouldBeTrue();
        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.PushedLine)).ShouldBe((true, "Pushed to origin as saffron/provider-interface."));
    }

    [Fact]
    public async Task A_push_refused_after_the_commit_keeps_the_commit_and_says_why_with_gits_reason()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.RejectedRemote, "pre-receive hook declined");

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.RefusalLine, _panel.RefusalDetail))
            .ShouldBe((true, "The remote refused the push: a hook there, or a protected branch.", "pre-receive hook declined"));
    }

    // AC-10: Push with nothing to commit.

    [Fact]
    public async Task With_nothing_to_commit_but_commits_to_push_the_panel_offers_push()
    {
        await ShowAsync(NothingToCommit(ToOrigin));

        _harness.Ui.Run(() => (_panel.ShowsPushOffer, _panel.IsOffered)).ShouldBe((true, true));
    }

    [Fact]
    public async Task With_nothing_to_commit_and_nothing_to_push_there_is_no_push_offer()
    {
        await ShowAsync(NothingToCommit(ToOrigin with { SomethingToPush = false }));

        _harness.Ui.Run(() => _panel.ShowsPushOffer).ShouldBeFalse();
    }

    [Fact]
    public async Task Push_pushes_the_commit_the_panel_showed_and_says_where_it_went()
    {
        await ShowAsync(NothingToCommit(ToOrigin));

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.World.Commits.Pushes.Single().ShouldBe(new PushRequest(Thread, Head));
        _harness.Ui.Run(() => _panel.PushedLine).ShouldBe("Pushed to origin as saffron/provider-interface.");
    }

    // AC-6, DQ-246: progress, Cancel, refusals.

    [Fact]
    public async Task While_pushing_the_panel_says_so_and_offers_cancel()
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Commits.PushHold = hold;

        Task push = _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.World.Commits.PushStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.IsPushing);

        (string Progress, bool Offered, bool Cancel) shown = _harness.Ui.Run(() => (_panel.PushProgressLine, _panel.ShowsPushOffer, _panel.CancelPushCommand.CanExecute(null)));
        hold.SetResult();
        await push;
        shown.ShouldBe(("Pushing to origin…", false, true));
    }

    [Fact]
    public async Task Cancel_cancels_the_push_in_flight_and_says_it_was_cancelled()
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.PushHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task push = _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        CancellationToken given = await _harness.World.Commits.PushStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.IsPushing);
        _harness.Ui.Post(() => _panel.CancelPushCommand.Execute(null));
        await push;
        await _harness.Ui.Until(() => !_panel.IsPushing && _panel.RefusalLine.Length > 0);

        (given.IsCancellationRequested, _harness.Ui.Run(() => _panel.RefusalLine)).ShouldBe((true, "You cancelled the push."));
    }

    [Theory]
    [InlineData(PushRefusal.NothingToPush, null, "There's nothing to push: the remote has this branch as it is.", "")]
    [InlineData(PushRefusal.BranchMoved, null, "The branch moved since you looked. Check it, then push again.", "")]
    [InlineData(PushRefusal.RejectedNonFastForward, null, "The remote has commits this branch doesn't. Saffron never forces a push: bring them in by hand, then push again.", "")]
    [InlineData(PushRefusal.AuthFailed, "Permission denied (publickey).", "The remote didn't accept your credentials, or needed a terminal to ask for them.", "Permission denied (publickey).")]
    [InlineData(PushRefusal.Unreachable, "Could not resolve host: example.invalid", "Saffron couldn't reach the remote. Nothing was pushed.", "Could not resolve host: example.invalid")]
    [InlineData(PushRefusal.Failed, "pre-push: tests failed", "Git didn't push.", "pre-push: tests failed")]
    public async Task A_refused_push_says_why_and_shows_gits_reason_under_it(PushRefusal reason, string? gitReason, string line, string detail)
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(reason, gitReason);

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.RefusalLine, _panel.RefusalDetail, _panel.ShowsRefusalDetail)).ShouldBe((line, detail, detail.Length > 0));
    }

    [Fact]
    public void Every_push_refusal_has_its_own_sentence() =>
        Enum.GetValues<PushRefusal>().Select(reason => CommitSentences.RefusedPush(new PushRefused(reason, Unavailable: PushUnavailable.NoRemote))).Distinct().Count()
            .ShouldBe(Enum.GetValues<PushRefusal>().Length);

    // AC-8, DQ-247: hooks.

    [Fact]
    public void The_hooks_question_covers_commits_and_pushes() =>
        CommitSentences.HooksQuestion.ShouldBe("Run my git hooks on Saffron's commits and pushes?");

    [Theory]
    [InlineData(HooksAnswer.Run, "Your pre-push hook will run, outside Saffron's sandbox.")]
    [InlineData(HooksAnswer.Skip, "Your pre-push hook is skipped on Saffron's pushes in this project.")]
    [InlineData(HooksAnswer.NotAsked, "Your pre-push hook would run, outside Saffron's sandbox. Saffron asks before the first push.")]
    public async Task The_panel_says_when_a_pre_push_hook_will_run(HooksAnswer answer, string line)
    {
        await ShowAsync(WithChanges(ToOrigin with { PrePushHookWillRun = true }, pushOn: true) with { Hooks = answer });

        _harness.Ui.Run(() => (_panel.PrePushLine, _panel.ShowsStatus)).ShouldBe((line, true));
    }

    [Fact]
    public async Task No_pre_push_line_when_no_pre_push_hook_would_run()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));

        _harness.Ui.Run(() => _panel.PrePushLine).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Push_asks_the_hooks_question_first_when_a_pre_push_hook_would_run_and_it_was_not_answered()
    {
        await ShowAsync(NothingToCommit(ToOrigin with { PrePushHookWillRun = true }));

        Task push = _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(2));
        await push;
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        (asked.Title, _harness.World.Commits.Pushes.Count).ShouldBe((CommitSentences.HooksQuestion, 1));
    }

    // AC-2, DQ-248: the publish stop.

    [Fact]
    public async Task At_a_publish_stop_the_panel_offers_finish_without_publishing_and_stop()
    {
        await ShowAsync(NothingToCommit(ToOrigin with { SomethingToPush = false }) with { PublishStep = "publish" });

        _harness.Ui.Run(() => (_panel.IsPublishStop, _panel.IsOffered)).ShouldBe((true, true));
    }

    [Fact]
    public async Task Away_from_a_publish_stop_there_are_no_stop_answers()
    {
        await ShowAsync(WithChanges(ToOrigin));

        _harness.Ui.Run(() => _panel.IsPublishStop).ShouldBeFalse();
    }

    [Fact]
    public async Task Finish_without_publishing_answers_the_stop()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });

        await _harness.Ui.RunAsync(() => _panel.FinishWithoutPublishingCommand.ExecuteAsync(null));

        _harness.World.Commits.PublishAnswers.ShouldBe([(Thread, "finish")]);
    }

    [Fact]
    public async Task Stop_stops_the_thread_at_the_stop()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });

        await _harness.Ui.RunAsync(() => _panel.StopAtPublishCommand.ExecuteAsync(null));

        _harness.World.Commits.PublishAnswers.ShouldBe([(Thread, "stop")]);
    }

    [Fact]
    public async Task An_answer_the_engine_did_not_take_says_so()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });
        _harness.World.Commits.Set(WithChanges(ToOrigin));

        await _harness.Ui.RunAsync(() => _panel.FinishWithoutPublishingCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => _panel.RefusalLine).ShouldBe("The thread isn't waiting to publish any more.");
    }

    [Fact]
    public async Task A_refused_commit_at_a_publish_stop_leaves_the_stop_with_its_sentence()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.NoIdentity);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.IsPublishStop, _panel.RefusalLine))
            .ShouldBe((true, "Git has no name or email for you. Set user.name and user.email, then commit again."));
    }
}
