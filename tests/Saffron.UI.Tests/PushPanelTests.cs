using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Testing;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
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
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard));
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
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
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

        await _harness.Ui.RunAsync(() => _panel.TogglePushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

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

    [Fact]
    public async Task The_caption_names_the_host_git_really_pushes_to()
    {
        // Infosec over feature 0035, L-4 (provisional, DQ-244): the host alone, from the effective push URL.
        await ShowAsync(WithChanges(ToOrigin with { Host = "github.com" }));

        _harness.Ui.Run(() => _panel.PushCaption).ShouldBe("To origin (github.com), as saffron/provider-interface");
    }

    [Fact]
    public async Task The_caption_says_a_local_remote_is_a_folder_on_this_computer()
    {
        await ShowAsync(WithChanges(ToOrigin with { LocalFolder = true }));

        _harness.Ui.Run(() => _panel.PushCaption).ShouldBe("To origin (a folder on this computer), as saffron/provider-interface");
    }

    [Theory]
    [InlineData(PushUnavailable.NoRemote, "No remote to push to")]
    [InlineData(PushUnavailable.SeveralRemotes, "Several remotes, and none is this branch's upstream. Set one with git branch --set-upstream-to")]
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

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.World.Commits.Requests.Single().Request.Push.ShouldBeTrue();
        _harness.World.Commits.Requests.Single().Request.PushShown.ShouldBe(ToOrigin.Shown);
        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.PushedLine)).ShouldBe((true, "Pushed to origin as saffron/provider-interface"));
    }

    [Fact]
    public async Task A_push_refused_after_the_commit_keeps_the_commit_and_says_why_with_gits_reason()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.RejectedRemote, "pre-receive hook declined");

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.RefusalLine, _panel.RefusalDetail))
            .ShouldBe((true, "The remote refused the push: a hook there, or a protected branch.", "pre-receive hook declined"));
    }

    // ADR 0075, amendment 8 (issue #72): Push without hooks.

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Push_without_hooks_pushes_the_refused_commit_once_without_them(bool afterACommit)
    {
        await ShowAsync(afterACommit ? WithChanges(ToOrigin, pushOn: true) : NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => (afterACommit ? _panel.CommitCommand : _panel.PushCommand).ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        _harness.Ui.Run(() => _panel.WithoutHooksText).ShouldBe("Push without hooks");
        string refused = _harness.World.Commits.Pushes.Single().Commit;
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        PushRequest pushed = _harness.World.Commits.Pushes[^1];
        (pushed.WithoutHooks, pushed.Commit, pushed.PullRequest).ShouldBe((true, refused, null));
        _harness.Ui.Run(() => (_panel.WithoutHooksText, _panel.Refusal)).ShouldBe((string.Empty, null));
    }

    /// <summary>H-S8 to H-S10, for a push.</summary>
    [Theory]
    [InlineData(PushRefusal.HooksNotChanged, "Any git hooks will run.")]
    [InlineData(PushRefusal.HooksAnswerChanged, "It goes by the answer as it is now.")]
    public async Task A_push_with_nothing_to_leave_out_is_not_tried_again_and_the_next_press_is_an_ordinary_one(PushRefusal reason, string next)
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextPushRefusal = new PushRefused(reason);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsPushing);

        _harness.Ui.Run(() => (_panel.Refusal!.DoText, _panel.WithoutHooksText)).ShouldBe(($"Press Push again. {next}", string.Empty));
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        _harness.World.Commits.Pushes.Count.ShouldBe(2);
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);
        _harness.World.Commits.Pushes.Select(push => push.WithoutHooks).ShouldBe([false, true, false]);
    }

    /// <summary>H-S10: files that change after the refusal make Push into Commit, so the refusal that names Push goes; another read leaves it.</summary>
    [Fact]
    public async Task A_refusal_that_names_push_goes_with_that_button()
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksNotChanged);
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsPushing);
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        _harness.Ui.Run(() => _panel.Refusal?.DoText).ShouldBe("Press Push again. Any git hooks will run.");

        _harness.World.Commits.Set(WithChanges(ToOrigin));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);

        _harness.Ui.Run(() => (_panel.ShowsPushOffer, _panel.ShowsCommitButton, _panel.RefusalLine)).ShouldBe((false, true, string.Empty));
    }

    /// <summary>Code review, minor: a press that would do nothing is not offered as one that does.</summary>
    [Fact]
    public async Task Push_without_hooks_is_disabled_when_the_read_after_the_refusal_finds_nothing_to_push()
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        List<string?> changed = [];
        _panel.PropertyChanged += (_, property) => changed.Add(property.PropertyName);

        _harness.World.Commits.Set(NothingToCommit(ToOrigin with { Unavailable = PushUnavailable.Failed }));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);

        _harness.Ui.Run(() => (_panel.CanGoWithoutHooks, changed.Contains(nameof(CommitViewModel.CanGoWithoutHooks)))).ShouldBe((false, true));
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
        await ShowAsync(NothingToCommit(ToOrigin with { Host = "github.com" }));

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.World.Commits.Pushes.Single().ShouldBe(new PushRequest(Thread, Head) { Shown = new PushShown("origin", Branch, Branch, "github.com", LocalFolder: false) });
        _harness.Ui.Run(() => _panel.PushedLine).ShouldBe("Pushed to origin as saffron/provider-interface");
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
        await push.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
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
        await push.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => !_panel.IsPushing && _panel.RefusalLine.Length > 0);

        (given.IsCancellationRequested, _harness.Ui.Run(() => _panel.RefusalLine)).ShouldBe((true, "You cancelled the push."));
    }

    [Theory]
    [InlineData("lfs.example.invalid", "Nothing was pushed: where large files go changed since this thread started. They would go to lfs.example.invalid. If that is right, push from a terminal. If not, undo the change to .lfsconfig.")]
    [InlineData(null, "Nothing was pushed: Saffron can't read where large files would go. It can't compare the address in .lfsconfig with this thread's start. If it is right, push from a terminal. If not, undo any change to .lfsconfig.")]
    public void A_push_refused_for_where_large_files_go_names_the_host_and_the_way_out(string? host, string line) =>
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.LfsAddressChanged) { LfsHost = host }).ShouldBe(line);

    [Theory]
    [InlineData(PushRefusal.NothingToPush, null, "There's nothing to push: the remote has this branch as it is.", "")]
    [InlineData(PushRefusal.BranchMoved, null, "The branch moved since you looked. Check it, then push again.", "")]
    [InlineData(PushRefusal.HooksChanged, null, "Nothing was pushed: the repository's hooks changed since this thread started. You can't push without hooks here. Saffron won't run them, and git's settings have a hook too, which Saffron can't leave out. Look at what changed, then start a new thread or push from a terminal, where they run.", "")]
    [InlineData(PushRefusal.ProgramLeftOut, "cannot run ssh", "Nothing was pushed: git couldn't find a program it runs. Install it outside the project, or give the full path of one that is outside in your git settings.", "cannot run ssh")]
    [InlineData(PushRefusal.ConfigurationInTree, null, "Nothing was pushed: an agent could change your git settings. Move the settings file, or the file it includes, out of this project, or push from a terminal. If it is outside already, or this project is your home folder, open Why.", "")]
    [InlineData(PushRefusal.DestinationChanged, null, "Where this branch goes changed as Saffron was about to push. Nothing was pushed. Check it, then push again.", "")]
    [InlineData(PushRefusal.RejectedNonFastForward, null, "The remote has commits this branch doesn't. Saffron never forces a push: bring them in by hand, then push again.", "")]
    [InlineData(PushRefusal.AuthFailed, "Permission denied (publickey).", "The remote didn't accept your credentials, or needed a terminal to ask for them.", "Permission denied (publickey).")]
    [InlineData(PushRefusal.Unreachable, "Could not resolve host: example.invalid", "Saffron couldn't reach the remote. Nothing was pushed.", "Could not resolve host: example.invalid")]
    [InlineData(PushRefusal.Failed, "pre-push: tests failed", "Git didn't push.", "pre-push: tests failed")]
    public async Task A_refused_push_says_why_and_shows_gits_reason_under_it(PushRefusal reason, string? gitReason, string line, string detail)
    {
        await ShowAsync(NothingToCommit(ToOrigin));
        _harness.World.Commits.NextPushRefusal = new PushRefused(reason, gitReason);

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.RefusalLine, _panel.RefusalDetail, _panel.ShowsRefusalDetail)).ShouldBe((line, detail, detail.Length > 0));
    }

    [Fact]
    public void Every_reason_for_no_destination_has_its_own_sentence() =>
        Enum.GetValues<PushUnavailable>().Select(CommitSentences.NoDestination).Distinct().Count().ShouldBe(Enum.GetValues<PushUnavailable>().Length);

    [Fact]
    public void Every_push_refusal_has_its_own_sentence() =>
        Enum.GetValues<PushRefusal>().Select(reason => CommitSentences.RefusedPush(new PushRefused(reason, Unavailable: PushUnavailable.NoRemote))).Distinct().Count()
            .ShouldBe(Enum.GetValues<PushRefusal>().Length);

    // AC-8, DQ-247: hooks.

    [Fact]
    public void The_hooks_question_covers_commits_and_pushes() =>
        CommitSentences.HooksQuestion.ShouldBe("Run your git hooks on Saffron's commits and pushes?");

    [Theory]
    [InlineData(HooksAnswer.Run, "Your pre-push hook will run, outside Saffron's sandbox.")]
    [InlineData(HooksAnswer.Skip, "Your pre-push hook is skipped on Saffron's pushes in this project. If this repository uses Git LFS, its large files aren't uploaded: only their pointers are sent.")]
    [InlineData(HooksAnswer.NotAsked, "Your pre-push hook would run, outside Saffron's sandbox. Saffron asks before the first push.")]
    public async Task The_panel_says_when_a_pre_push_hook_will_run(HooksAnswer answer, string line)
    {
        await ShowAsync(WithChanges(ToOrigin with { PrePushHookWillRun = true }, pushOn: true) with { Hooks = answer });

        _harness.Ui.Run(() => (_panel.PrePushLine, _panel.ShowsWarnings)).ShouldBe((line, true));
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
        await push.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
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

        await _harness.Ui.RunAsync(() => _panel.FinishWithoutPublishingCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.Commits.PublishAnswers.ShouldBe([(Thread, "finish")]);
    }

    [Fact]
    public async Task Stop_stops_the_thread_at_the_stop()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });

        await _harness.Ui.RunAsync(() => _panel.StopAtPublishCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.Commits.PublishAnswers.ShouldBe([(Thread, "stop")]);
    }

    [Fact]
    public async Task An_answer_the_engine_did_not_take_says_so()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });
        _harness.World.Commits.Set(WithChanges(ToOrigin));

        await _harness.Ui.RunAsync(() => _panel.FinishWithoutPublishingCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => _panel.RefusalLine).ShouldBe("The thread isn't waiting to publish any more.");
    }

    [Fact]
    public async Task A_refused_commit_at_a_publish_stop_leaves_the_stop_with_its_sentence()
    {
        await ShowAsync(WithChanges(ToOrigin) with { PublishStep = "publish" });
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.NoIdentity);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => (_panel.IsPublishStop, _panel.RefusalLine))
            .ShouldBe((true, "Git has no name or email for you. Set user.name and user.email, then commit again."));
    }

    // Review of stream C, Major 1 (AC-5; ADR 0075 point 2): the destination is named before anything is sent.

    [Fact]
    public async Task In_the_push_offer_the_caption_names_the_destination()
    {
        await ShowAsync(NothingToCommit(ToOrigin));

        _harness.Ui.Run(() => (_panel.ShowsPushRow, _panel.PushCaption)).ShouldBe((true, "To origin, as saffron/provider-interface"));
    }

    [Fact]
    public async Task With_nothing_to_commit_or_push_the_push_row_is_not_drawn()
    {
        await ShowAsync(NothingToCommit(ToOrigin with { SomethingToPush = false }));

        _harness.Ui.Run(() => _panel.ShowsPushRow).ShouldBeFalse();
    }

    [Fact]
    public void The_push_row_is_drawn_outside_the_block_only_shown_with_changes()
    {
        string xaml = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.UI", "Commits", "CommitView.xaml"));
        int caption = xaml.IndexOf("\"span:push caption\"", StringComparison.Ordinal);
        string around = xaml[xaml.LastIndexOf("Lines 132 to 134", caption, StringComparison.Ordinal)..caption];

        (around.Contains("IsVisible=\"{Binding ShowsPushRow}\"", StringComparison.Ordinal), around.Contains("HasChanges", StringComparison.Ordinal)).ShouldBe((true, false));
    }

    [Fact]
    public async Task The_push_button_names_the_destination_to_a_screen_reader()
    {
        await ShowAsync(NothingToCommit(ToOrigin));

        // Feature 0036: the button's name is PushPrimaryName, which is the push's own name unless it also opens a pull request.
        _harness.Ui.Run(() => (_panel.PushOfferName, _panel.PushPrimaryName))
            .ShouldBe(("Push to origin, as saffron/provider-interface", "Push to origin, as saffron/provider-interface"));
        XamlElementAround("button:Push primary", "<c:ContentButton").ShouldContain("SemanticProperties.Description=\"{Binding PushPrimaryName}\"");
    }

    // Review of stream C, Major 2 (decided on record by the main session): Commit without review never pushes.

    [Fact]
    public async Task Commit_without_review_never_pushes_and_the_push_offer_follows()
    {
        await ShowAsync(WithChanges(ToOrigin, pushOn: true) with { Review = new ReviewCheck(Met: false, []) });

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0 && _panel.ShowsPushOffer);

        (_harness.World.Commits.Requests.Single().Request.Push, _harness.World.Commits.Pushes.Count, _harness.Ui.Run(() => _panel.PushCaption))
            .ShouldBe((false, 0, "To origin, as saffron/provider-interface"));
    }

    // Review of stream C, minor 5, as DQ-244 has it: no switch is drawn, and the name and the reason are read as they stand.

    [Fact]
    public async Task Without_a_destination_no_switch_is_drawn_and_the_reason_is_read()
    {
        await ShowAsync(WithChanges(new PushFacts(PushUnavailable.NoRemote, null, null, null, null, SomethingToPush: false, UpstreamSet: false)));

        _harness.Ui.Run(() => (_panel.ShowsPushRow, _panel.ShowsPushToggle, _panel.PushCaption)).ShouldBe((true, false, "No remote to push to"));
    }

    // Review of stream C, minor 10: the stop's answers are off while a push runs, and Cancel takes the keyboard.

    [Fact]
    public async Task While_pushing_at_a_publish_stop_its_answers_are_off_and_cancel_takes_the_keyboard()
    {
        await ShowAsync(NothingToCommit(ToOrigin) with { PublishStep = "publish" });
        bool before = _harness.Ui.Run(() => _panel.CanAnswerPublish);
        int focusAsked = 0;
        _harness.Ui.Post(() => _panel.CancelPushFocusRequested += () => focusAsked++);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Commits.PushHold = hold;

        Task push = _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.World.Commits.PushStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.IsPushing);
        (bool During, int Focus) shown = _harness.Ui.Run(() => (_panel.CanAnswerPublish, focusAsked));
        hold.SetResult();
        await push.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (before, shown.During, shown.Focus).ShouldBe((true, false, 1));
        foreach (string id in new[] { "button:Stop at publish", "button:Finish without publishing" })
        {
            XamlElementAround(id, "<c:ContentButton").ShouldContain("IsEnabled=\"{Binding CanAnswerPublish}\"");
        }
    }

    // Review of stream C, suggestion: the pre-push line only when a push would happen.

    [Fact]
    public async Task No_pre_push_line_while_the_switch_is_off_and_nothing_is_offered()
    {
        await ShowAsync(WithChanges(ToOrigin with { PrePushHookWillRun = true }) with { Hooks = HooksAnswer.Run });

        _harness.Ui.Run(() => _panel.PrePushLine).ShouldBe(string.Empty);
    }

    /// <summary>The XAML element, opened with <paramref name="open"/>, whose attributes carry <paramref name="designId"/>.</summary>
    private static string XamlElementAround(string designId, string open)
    {
        string xaml = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.UI", "Commits", "CommitView.xaml"));
        for (int start = xaml.IndexOf(open, StringComparison.Ordinal); start >= 0; start = xaml.IndexOf(open, start + 1, StringComparison.Ordinal))
        {
            string element = xaml[start..xaml.IndexOf('>', start)];
            if (element.Contains("\"" + designId + "\"", StringComparison.Ordinal))
            {
                return element;
            }
        }

        throw new ShouldAssertException($"No {open} carries {designId}");
    }
}
