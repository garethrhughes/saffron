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

/// <summary>
/// Feature 0020, AC-3, AC-4, AC-5 and AC-12 (frame WsDone): the Commit panel of a thread with changes: its files, where each
/// reviewer of the rule stands in plain words, the message drafted from the diff, Commit only when the rule is met and the
/// message is not empty, "Commit without review" behind a dialog that says it is recorded, the hooks question asked once, and one
/// line for each refusal.
/// </summary>
public sealed class CommitPanelTests : IDisposable
{
    private const string Tree = "tree-1";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly ReviewRef Review = new("exec-1", "review", DateTimeOffset.UnixEpoch);

    private static readonly IReadOnlyList<ChangedFile> TwoFiles =
    [
        new("1", ChangeKind.Modified, "src/core/session.ts"),
        new("2", ChangeKind.Added, "src/providers/registry.ts"),
    ];

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public CommitPanelTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard));
    }

    public void Dispose()
    {
        _panel.Dispose();
        _disposables.ForEach(disposable => disposable.Dispose());
        _harness.Dispose();
    }

    private static CommitState State(bool met, params ReviewerCheck[] reviewers) =>
        new(Thread, CommitUnavailable.None, Tree, TwoFiles, MoreFiles: 0, new ReviewCheck(met, reviewers.Length > 0 ? reviewers : [Passed("reviewer")]), LastCommit: null);

    private static ReviewerCheck Passed(string agent) => new(agent, ReviewRuleView.DefaultCondition, ReviewerStatus.Passed, Review);

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
    }

    [Fact]
    public async Task The_files_a_commit_takes_are_listed_with_their_marks()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => _panel.FileRows.Select(file => $"{file.Mark} {file.Path} {file.IsAdded}").ToList())
            .ShouldBe(["M src/core/session.ts False", "A src/providers/registry.ts True"]);
    }

    [Fact]
    public async Task Each_reviewer_of_the_rule_says_where_it_stands_in_plain_words()
    {
        await ShowAsync(State(
            met: false,
            Passed("reviewer"),
            new ReviewerCheck("infosec", "verdict == \"approved\"", ReviewerStatus.NotReviewed, null),
            new ReviewerCheck("checker", "ok == true", ReviewerStatus.ChangedSinceReview, Review),
            new ReviewerCheck("mine", "ok == true", ReviewerStatus.NotTrusted, Review),
            new ReviewerCheck("strict", "ok == true", ReviewerStatus.DidNotPass, Review)));

        _harness.Ui.Run(() => _panel.Reviewers.Select(line => line.Text).ToList()).ShouldBe(
        [
            "reviewer passed these changes",
            "infosec hasn't reviewed these changes",
            "checker passed an earlier version, and the files changed since",
            "mine reviewed them, but from this project, not trusted",
            "strict didn't pass these changes",
        ]);
    }

    [Fact]
    public async Task The_message_box_is_filled_with_the_draft()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => (_panel.Message, _panel.DraftLine))
            .ShouldBe((_harness.World.CommitDrafts.Draft!, CommitSentences.Drafted));
    }

    [Fact]
    public async Task The_draft_is_asked_for_when_the_ui_thread_runs_the_state_later()
    {
        // On the real UI thread a post runs after the poster goes on: the draft must still be asked for (regression, WsDone capture).
        _harness.World.Commits.Set(State(met: true));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        Task refresh;
        using (_harness.Ui.Hold())
        {
            Task queued = _harness.Ui.QueuedAsync();
            refresh = _panel.RefreshAsync();
            await queued;
        }

        await refresh;
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);

        _harness.Ui.Run(() => _panel.Message).ShouldBe(_harness.World.CommitDrafts.Draft!);
    }

    [Fact]
    public async Task A_draft_that_could_not_be_made_leaves_the_box_empty_and_says_so()
    {
        _harness.World.CommitDrafts.Draft = null;

        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => (_panel.Message, _panel.DraftLine, _panel.CanCommit)).ShouldBe((string.Empty, CommitSentences.NotDrafted, false));
    }

    [Fact]
    public async Task A_held_draft_says_it_is_not_drafted_and_draft_a_message_starts_it()
    {
        // Feature 0047, DQ-268.
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(State(met: true));
        _harness.Ui.Run(() => (_panel.ShowsDraftOffer, _panel.IsDrafting, _panel.DraftLine, _panel.Message)).ShouldBe((true, false, string.Empty, string.Empty));
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();

        _harness.Ui.Post(() => _panel.DraftMessageCommand.Execute(null));

        _harness.Ui.Run(() => _panel.ShowsDraftOffer).ShouldBeFalse();
        await _harness.Ui.Until(() => _panel.DraftLine == CommitSentences.Drafted);
        _harness.World.CommitDrafts.Asked.Count.ShouldBe(1);
        _harness.Ui.Run(() => (_panel.ShowsDraftOffer, _panel.Message)).ShouldBe((false, _harness.World.CommitDrafts.Draft!));
    }

    [Theory]
    [InlineData("typed")]
    [InlineData("hidden")]
    [InlineData("working")]
    [InlineData("nothing to commit")]
    public async Task A_held_draft_is_offered_only_while_there_is_one_to_make(string what)
    {
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(State(met: true));
        _harness.Ui.Run(() => _panel.ShowsDraftOffer).ShouldBeTrue();

        switch (what)
        {
            case "typed":
                _harness.Ui.Post(() => _panel.Message = "Mine");
                break;
            case "hidden":
                _harness.Ui.Post(() => _panel.SetShown(false, open: false));
                break;
            case "working":
                _harness.Ui.Post(_panel.Withdraw);
                break;
            default:
                _harness.World.Commits.Set(State(met: true) with { Files = [] });
                await _harness.Ui.RunAsync(_panel.RefreshAsync);
                break;
        }

        _harness.Ui.Run(() => _panel.ShowsDraftOffer).ShouldBeFalse();
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task Commit_waits_for_the_rule_and_a_message()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.CanCommitWithoutReview, _panel.RuleLine)).ShouldBe((false, true, "Waiting for reviewer to pass these changes."));
    }

    [Fact]
    public async Task An_empty_message_keeps_commit_off_even_when_the_rule_is_met()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Post(() => _panel.Message = "  \n ");

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.RuleLine)).ShouldBe((false, CommitSentences.RuleMet));
    }

    [Fact]
    public async Task Commit_commits_the_tree_shown_with_the_message_and_says_what_it_made()
    {
        await ShowAsync(State(met: true));

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0);

        (CommitRequest request, bool withoutReview) = _harness.World.Commits.Requests.Single();
        (request.Tree, request.Message, withoutReview).ShouldBe((Tree, _harness.World.CommitDrafts.Draft!, false));
        _harness.Ui.Run(() => (_panel.CommittedLine, _panel.HasChanges)).ShouldBe(("Committed 0101010 on saffron/fixture.", false));
    }

    [Fact]
    public async Task Commit_without_review_asks_first_and_cancel_commits_nothing()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await commit;

        (asked.Title, string.Concat(asked.Body.Select(run => run.Text)), asked.Width).ShouldBe((CommitSentences.WithoutReviewTitle, CommitSentences.WithoutReviewBody, DialogWidth.Review));
        _harness.World.Commits.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Commit_without_review_once_confirmed_is_committed_as_without_review()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit;

        _harness.World.Commits.Requests.Single().WithoutReview.ShouldBeTrue();
    }

    [Fact]
    public async Task Commit_without_review_says_the_hooks_run_outside_the_sandbox_when_they_will()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)) with { HooksWillRun = true, Hooks = HooksAnswer.Run });

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await commit;

        asked.Warnings.Select(warning => string.Concat(warning.Select(run => run.Text))).ShouldBe([CommitWarnings.HooksRun]);
    }

    [Fact]
    public async Task Hooks_not_answered_are_asked_once_and_skip_commits_with_them_skipped()
    {
        await ShowAsync(State(met: true) with { HooksWillRun = true, Hooks = HooksAnswer.NotAsked });

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit;
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0);

        asked.Title.ShouldBe(CommitSentences.HooksQuestion);
        (await _harness.World.Commits.ReadStateAsync(Thread, CancellationToken.None)).Hooks.ShouldBe(HooksAnswer.Skip);
        _harness.World.Commits.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Hooks_that_will_run_are_always_said_to_run_outside_the_sandbox()
    {
        await ShowAsync(State(met: true) with { HooksWillRun = true, Hooks = HooksAnswer.Run });

        _harness.Ui.Run(() => _panel.HooksLine).ShouldBe(CommitWarnings.HooksRun);
    }

    /// <summary>The designer's words as infosec settled them (2026-12-28).</summary>
    [Fact]
    public void Each_warning_says_what_can_run_and_where() =>
        new[] { CommitWarnings.HooksRun, CommitWarnings.HooksOrAttributes, CommitWarnings.ProjectCommands, CommitWarnings.Actions }.ShouldBe([
            "Your git hooks run on this commit, outside the sandbox.",
            "A git hook or .gitattributes changed: what git runs because of it, now or later, runs outside the sandbox.",
            ".saffron/commands.yml changed: it says what agents can be allowed to run for a whole thread.",
            "GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets.",
        ]);

    [Fact]
    public async Task Changes_to_hooks_or_attributes_are_flagged()
    {
        await ShowAsync(State(met: true) with { TouchesHooksOrAttributes = true });

        _harness.Ui.Run(() => _panel.AttributesWarning).ShouldBe(CommitWarnings.HooksOrAttributes);
    }

    [Theory]
    [InlineData(CommitRefusal.TreeChanged, null, "The files changed since you looked. Check them, then commit again.")]
    [InlineData(CommitRefusal.AnotherThreadWorking, null, "Another thread is working in this folder. Commit when it has finished.")]
    [InlineData(CommitRefusal.HooksChanged, null, "Nothing was committed: the repository's hooks changed since this thread started. You can't commit without hooks here. Saffron won't run them, and git's settings have a hook too, which Saffron can't leave out. Look at what changed, then start a new thread or commit from a terminal, where they run.")]
    [InlineData(CommitRefusal.ProgramLeftOut, "cannot run gpg: No such file or directory", "Nothing was committed: git couldn't find a program it runs. Install it outside the project, or give the full path of one that is outside in your git settings.")]
    [InlineData(CommitRefusal.ConfigurationInTree, null, "Nothing was committed: an agent could change your git settings. Move the settings file, or the file it includes, out of this project, or commit from a terminal. If it is outside already, or this project is your home folder, open Why.")]
    [InlineData(CommitRefusal.NoIdentity, null, "Git has no name or email for you. Set user.name and user.email, then commit again.")]
    [InlineData(CommitRefusal.Failed, "pre-commit: lint failed", "Git didn't commit: pre-commit: lint failed")]
    public async Task A_refused_commit_says_why_in_one_line(CommitRefusal reason, string? gitReason, string line)
    {
        await ShowAsync(State(met: true));
        _harness.World.Commits.NextRefusal = new CommitRefused(reason, gitReason);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => _panel.RefusalLine).ShouldBe(line);
    }

    // ADR 0075, amendment 8 (issue #72).

    private async Task RefuseForHooksAsync(bool offers = true)
    {
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = offers };
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.ShowsRefusal && !_panel.IsBusy);
    }

    /// <summary>Infosec, L-1: "your hooks run" beside "Saffron won't run them" contradicts it. The lines come back, and are said again, once the refusal is over.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_changed_hooks_are_refused_no_line_says_that_hooks_run(bool offers)
    {
        PushFacts push = PushFacts.None with { Unavailable = PushUnavailable.None, Remote = "origin", DestinationBranch = "b", Commit = "c1", SomethingToPush = true, PrePushHookWillRun = true };
        await ShowAsync(State(met: true) with { Hooks = HooksAnswer.Run, HooksWillRun = true, PushOn = true, Push = push });
        string[] before = _harness.Ui.Run(() => new[] { _panel.HooksLine, _panel.PrePushLine });
        before.ShouldAllBe(line => line.Length > 0);

        await RefuseForHooksAsync(offers);

        _harness.Ui.Run(() => (_panel.HooksLine, _panel.PrePushLine, _panel.ShowsWarnings)).ShouldBe((string.Empty, string.Empty, false));
        List<string> said = [];
        _panel.Announced += said.Add;
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.IndexLocked);
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.ShowsRefusal && _panel.HooksLine.Length > 0);

        _harness.Ui.Run(() => new[] { _panel.HooksLine, _panel.PrePushLine }).ShouldBe(before);
        _harness.Ui.Run(() => said.ToArray()).ShouldBe([_panel.RefusalLine, .. before]);
    }

    [Fact]
    public async Task A_commit_made_without_hooks_is_never_said_to_run_them()
    {
        await ShowAsync(State(met: true) with { Hooks = HooksAnswer.Run, HooksWillRun = true });
        await RefuseForHooksAsync();
        List<string> said = [];
        _panel.Announced += said.Add;
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0 && !_panel.IsBusy);

        _harness.Ui.Run(() => said.ToArray()).ShouldNotContain(CommitWarnings.HooksRun);
    }

    [Fact]
    public async Task Commit_without_hooks_sends_the_refused_commit_once_more_without_them_and_the_next_with_them()
    {
        await ShowAsync(State(met: true) with { Hooks = HooksAnswer.Run, HooksWillRun = true, PushOn = true, Push = PushFacts.None with { Unavailable = PushUnavailable.None, Remote = "origin" } });
        await RefuseForHooksAsync();
        _harness.Ui.Run(() => _panel.WithoutHooksText).ShouldBe("Commit without hooks");
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0);

        _harness.World.Commits.Requests.Select(asked => (asked.Request.Tree, asked.Request.WithoutHooks, asked.Request.PullRequest)).ShouldBe([(Tree, false, null), (Tree, true, null)]);
        (_harness.World.Commits.Pushes.Count, _harness.Dialogs.Current).ShouldBe((0, null));
        (await _harness.World.Commits.ReadStateAsync(Thread, CancellationToken.None)).Hooks.ShouldBe(HooksAnswer.Run);
        _harness.Ui.Run(() => (_panel.WithoutHooksText, _panel.Refusal)).ShouldBe((string.Empty, null));

        await ShowAsync(State(met: true) with { Tree = "tree-2", Hooks = HooksAnswer.Run });
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        _harness.World.Commits.Requests[^1].Request.WithoutHooks.ShouldBeFalse();
    }

    [Fact]
    public async Task Commit_without_hooks_of_a_refused_commit_without_review_is_without_review_too_and_asks_nothing_more()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit;
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && !_panel.IsBusy);
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));

        _harness.World.Commits.Requests.Select(asked => (asked.WithoutReview, asked.Request.WithoutHooks)).ShouldBe([(true, false), (true, true)]);
        _harness.Dialogs.Current.ShouldBeNull();
    }

    /// <summary>H-S9 and H-S10: nothing is tried again by itself, the press without hooks is over, and the next one is an ordinary press of the button that is named.</summary>
    [Theory]
    [InlineData(CommitRefusal.HooksNotChanged, "Any git hooks will run.")]
    [InlineData(CommitRefusal.HooksAnswerChanged, "It goes by the answer as it is now.")]
    public async Task A_commit_with_nothing_to_leave_out_is_not_tried_again_and_the_next_press_is_an_ordinary_one(CommitRefusal reason, string next)
    {
        await ShowAsync(State(met: true));
        await RefuseForHooksAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextRefusal = new CommitRefused(reason);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsBusy);

        _harness.Ui.Run(() => (_panel.Refusal!.DoText, _panel.WithoutHooksText)).ShouldBe(($"Press Commit again. {next}", string.Empty));
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        _harness.World.Commits.Requests.Count.ShouldBe(2);
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        _harness.World.Commits.Requests.Select(asked => asked.Request.WithoutHooks).ShouldBe([false, true, false]);
    }

    /// <summary>H-S10: the name is the button's, also when the button gets another.</summary>
    [Fact]
    public async Task The_sentence_names_the_button_as_it_is_now()
    {
        PushFacts push = PushFacts.None with { Unavailable = PushUnavailable.None, Remote = "origin", DestinationBranch = "b", Commit = "c1" };
        await ShowAsync(State(met: true) with { PushOn = true, Push = push });
        await RefuseForHooksAsync();
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksNotChanged);
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsBusy);
        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.Refusal!.DoText)).ShouldBe(("Commit and push", "Press Commit and push again. Any git hooks will run."));

        await _harness.Ui.RunAsync(() => _panel.TogglePushCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.Refusal!.DoText)).ShouldBe(("Commit", "Press Commit again. Any git hooks will run."));
    }

    /// <summary>H-S10: it was the commit without review that was refused, and that is the button to press.</summary>
    [Fact]
    public async Task A_commit_without_review_with_nothing_to_leave_out_names_that_button()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit;
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && !_panel.IsBusy);
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksNotChanged);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true });

        _harness.Ui.Run(() => _panel.Refusal!.DoText).ShouldBe("Press Commit without review again. Any git hooks will run.");
    }

    /// <summary>H-S10: once the rule is met there is no Commit without review, so the refusal that names it goes; another read leaves it.</summary>
    [Fact]
    public async Task A_refusal_that_names_commit_without_review_goes_with_that_button()
    {
        await RefuseWithoutReviewAsync(CommitRefusal.HooksNotChanged);
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        _harness.Ui.Run(() => (_panel.ShowsCommitWithoutReview, _panel.Refusal?.DoText)).ShouldBe((true, "Press Commit without review again. Any git hooks will run."));

        _harness.World.Commits.Set(State(met: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);

        _harness.Ui.Run(() => (_panel.ShowsCommitWithoutReview, _panel.RefusalLine)).ShouldBe((false, string.Empty));
    }

    /// <summary>And when the rule was met while the commit was under way, the sentence names no button at all.</summary>
    [Fact]
    public async Task A_commit_without_review_refused_once_its_button_has_gone_names_none()
    {
        await RefuseWithoutReviewAsync(CommitRefusal.HooksAnswerChanged, met: true);

        _harness.Ui.Run(() => (_panel.ShowsCommitWithoutReview, _panel.RefusalLine)).ShouldBe((false, "Nothing was committed yet: this project's answer about git hooks changed."));
    }

    private async Task RefuseWithoutReviewAsync(CommitRefusal reason, bool met = false)
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit;
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && !_panel.IsBusy);
        if (met)
        {
            _harness.World.Commits.Set(State(met: true));
            await _harness.Ui.RunAsync(_panel.RefreshAsync);
        }

        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.World.Commits.NextRefusal = new CommitRefused(reason);
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsBusy);
    }

    /// <summary>DQ-445: the last commit has its line, the others are counted over it.</summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "1 earlier commit")]
    [InlineData(2, "2 earlier commits")]
    public async Task Earlier_commits_are_counted_over_the_last_one(int earlier, string line)
    {
        await ShowAsync(State(met: true) with { LastCommit = new CommitMade("a1b2c3d4", "a1b2c3d", "feat/x", "First line", WithoutReview: false, [], DateTimeOffset.UnixEpoch), EarlierCommits = earlier });

        _harness.Ui.Run(() => (_panel.EarlierCommitsText, _panel.CommittedRuns.Count > 0)).ShouldBe((line, true));
    }

    /// <summary>The changes the panel shows by then are others: the engine is asked for the ones that were refused, and says so when the folder holds no such tree now.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commit_without_hooks_asks_for_the_tree_that_was_refused_and_not_for_the_one_read_since(bool withoutReview)
    {
        CommitState state = State(met: !withoutReview, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, withoutReview ? ReviewerStatus.NotReviewed : ReviewerStatus.Passed, null));
        await ShowAsync(state);
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        Task commit = _harness.Ui.RunAsync(() => (withoutReview ? _panel.CommitWithoutReviewCommand : _panel.CommitCommand).ExecuteAsync(null));
        if (withoutReview)
        {
            await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
            _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        }

        await commit;
        await ShowAsync(state with { Tree = "tree-read-since" });
        _harness.Time.Advance(CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));

        _harness.World.Commits.Requests.Select(asked => (asked.WithoutReview, asked.Request.WithoutHooks, asked.Request.Tree)).ShouldBe([(withoutReview, false, Tree), (withoutReview, true, Tree)]);
        await _harness.Ui.Until(() => _panel.RefusalLine.StartsWith("The files changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_hooks_is_offered_by_no_other_refusal_nor_where_a_hook_cannot_be_left_out()
    {
        await ShowAsync(State(met: true));
        await RefuseForHooksAsync(offers: false);
        _harness.Ui.Run(() => _panel.WithoutHooksText).ShouldBeEmpty();
        foreach (CommitRefusal reason in Enum.GetValues<CommitRefusal>().Where(reason => reason != CommitRefusal.HooksChanged))
        {
            await RefuseForHooksAsync();
            _harness.World.Commits.NextRefusal = new CommitRefused(reason) { OffersWithoutHooks = true };
            await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
            await _harness.Ui.Until(() => _panel.ShowsRefusal && !_panel.IsBusy);

            _harness.Ui.Run(() => _panel.WithoutHooksText).ShouldBeEmpty(reason.ToString());
        }
    }

    [Fact]
    public async Task The_offer_goes_with_its_refusal_and_takes_no_press_begun_before_it_was_drawn()
    {
        await ShowAsync(State(met: true));
        await RefuseForHooksAsync();

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        _harness.World.Commits.Requests.Count.ShouldBe(1);

        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Ui.Post(_panel.Withdraw);
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        (_harness.World.Commits.Requests.Count, _harness.Ui.Run(() => _panel.WithoutHooksText)).ShouldBe((1, string.Empty));
    }

    [Fact]
    public async Task Read_them_again_reads_the_changes_the_read_after_a_commit_could_not()
    {
        await ShowAsync(State(met: true));
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.ShowsReadFailed);
        _harness.World.Commits.ReadFailure = null;
        _harness.World.Commits.Set(State(met: true) with { Tree = "tree-2" });

        await _harness.Ui.RunAsync(() => _panel.ReadChangesAgainCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CanCommit);

        _harness.Ui.Run(() => _panel.ReadFailed).ShouldBeNull();
    }

    [Fact]
    public void A_refusal_for_a_program_names_its_setting_and_the_way_out()
    {
        const string Sentence = "Nothing was {}: an agent could change what git would run. filter.x.clean Use a script outside the project instead. For sed, use a delimiter other than /.";

        CommitSentences.Refusal(new CommitRefused(CommitRefusal.ProgramInTree) { Setting = "filter.x.clean" }).ShouldBe(Sentence.Replace("{}", "committed", StringComparison.Ordinal));
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.ProgramInTree) { Setting = "filter.x.clean" }).ShouldBe(Sentence.Replace("{}", "pushed", StringComparison.Ordinal));
        CommitSentences.PushCaption(PushFacts.None with { Unavailable = PushUnavailable.ProgramInTree, Setting = "filter.x.clean" })
            .ShouldBe("A program your git configuration runs (filter.x.clean) is in a folder an agent can change, or takes its code or a file from there. Use a script outside the project instead; for sed, a delimiter other than /.");
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ProgramInTree) { Setting = "filter.x.clean" })
            .ShouldBe(Sentence.Replace("{}", "pushed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ProgramCause.PythonModule, "Add -P (Python 3.11 or later) or -I before -m or -c, or use the tool's own command, such as nbstripout, instead of python -m.")]
    [InlineData(ProgramCause.QuotedFileName, "Remove the quotes around %f.")]
    public void A_refused_program_is_told_what_works_by_its_cause(ProgramCause cause, string wayOut)
    {
        CommitSentences.Refusal(new CommitRefused(CommitRefusal.ProgramInTree) { Setting = "filter.x.clean", Cause = cause }).ShouldEndWith("what git would run. filter.x.clean " + wayOut);
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.ProgramInTree) { Setting = "filter.x.clean", Cause = cause }).ShouldEndWith("what git would run. filter.x.clean " + wayOut);
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ProgramInTree) { Setting = "filter.x.clean", Cause = cause }).ShouldEndWith("what git would run. filter.x.clean " + wayOut);
        CommitSentences.PushCaption(PushFacts.None with { Unavailable = PushUnavailable.ProgramInTree, Setting = "filter.x.clean", Cause = cause }).ShouldEndWith("from there. " + wayOut);
    }

    [Fact]
    public void Every_refusal_has_its_own_sentence() =>
        Enum.GetValues<CommitRefusal>().Select(reason => CommitSentences.Refusal(new CommitRefused(reason))).Distinct().Count()
            .ShouldBe(Enum.GetValues<CommitRefusal>().Length);

    [Fact]
    public async Task A_message_the_user_typed_is_never_replaced_by_the_draft()
    {
        _harness.World.Commits.Set(State(met: true));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        _harness.Ui.Post(() => _panel.Message = "Mine");

        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);

        _harness.Ui.Run(() => _panel.Message).ShouldBe("Mine");
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_scratchpad_thread_offers_no_commit()
    {
        await ShowAsync(CommitState.Without(Thread, CommitUnavailable.Scratchpad));

        _harness.Ui.Run(() => _panel.IsOffered).ShouldBeFalse();
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
    }

    // Reviewer, Major 1: the diff leaves the machine only once the panel is shown.

    [Fact]
    public async Task Reading_the_state_while_the_panel_is_not_shown_asks_for_no_draft()
    {
        _harness.World.Commits.Set(State(met: true));

        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived);

        (_harness.World.CommitDrafts.Asked.Count, _harness.Ui.Run(() => _panel.IsDrafting)).ShouldBe((0, false));
    }

    [Fact]
    public async Task Showing_the_panel_asks_for_the_draft_once()
    {
        _harness.World.Commits.Set(State(met: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived);

        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.Until(() => _panel.Message.Length > 0);
        _harness.Ui.Post(() => _panel.SetShown(false, open: false));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);

        _harness.World.CommitDrafts.Asked.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Disposing_the_panel_cancels_a_draft_in_flight()
    {
        _harness.World.CommitDrafts.Hold = new TaskCompletionSource();
        _harness.World.Commits.Set(State(met: true));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Ui.Post(_panel.Dispose);

        _harness.World.CommitDrafts.LastToken.IsCancellationRequested.ShouldBeTrue();
    }

    // Reviewer, Major 2: a draft made for a tree that is gone goes with it.

    [Fact]
    public async Task A_draft_is_cleared_when_the_thread_works_again_and_a_new_one_is_asked_for_after()
    {
        await ShowAsync(State(met: true));
        _harness.World.CommitDrafts.Draft = "Second draft";

        _harness.Ui.Post(_panel.Withdraw);
        _harness.Ui.Run(() => (_panel.Message, _panel.DraftLine)).ShouldBe((string.Empty, string.Empty));
        _harness.World.Commits.Set(State(met: true) with { Tree = "tree-2" });
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.Message == "Second draft");

        (_harness.World.CommitDrafts.Asked.Count, _harness.Ui.Run(() => _panel.DraftLine)).ShouldBe((2, CommitSentences.Drafted));
    }

    [Fact]
    public async Task A_draft_for_a_tree_that_changed_is_replaced_by_one_for_the_new_tree()
    {
        await ShowAsync(State(met: true));
        _harness.World.CommitDrafts.Draft = "Second draft";
        _harness.World.Commits.Set(State(met: true) with { Tree = "tree-2" });

        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.Message == "Second draft");

        _harness.World.CommitDrafts.Asked.Count.ShouldBe(2);
    }

    /// <summary>Feature 0049, AC-16: why nothing is being drafted is told as a code, once for each change of the reason and not for each key.</summary>
    [Fact]
    public async Task Why_no_draft_is_started_is_told_once_for_each_change_of_the_reason()
    {
        List<string> told = [];
        using CommitViewModel panel = new(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            DraftNotStarted = why => told.Add(why.Code()),
        };
        _harness.World.Commits.Set(State(met: true));
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        _harness.Ui.Post(panel.HoldDrafts);
        _harness.Ui.Post(() => panel.SetShown(true, open: true));
        _harness.Ui.Post(() =>
        {
            panel.Message = "M";
            panel.Message = "Mi";
            panel.Message = "Mine";
        });
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        _harness.Ui.Post(panel.Withdraw);
        _harness.Ui.Post(() => panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        _harness.Ui.Post(() => panel.Message = string.Empty);
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        _harness.Ui.Post(() => panel.SetShown(false, open: false));
        _harness.Ui.Run(() => panel.IsDrafting || panel.DraftLine == CommitSentences.Drafted).ShouldBeTrue();

        _harness.Ui.Run(() => told.ToList()).ShouldBe(["not_shown", "held", "typed", "no_changes", "typed"], "the draft that did start is not one held back");
    }

    [Fact]
    public async Task A_message_typed_before_the_thread_works_again_is_kept()
    {
        await ShowAsync(State(met: true));
        _harness.Ui.Post(() => _panel.Message = "Mine");

        _harness.Ui.Post(_panel.Withdraw);

        _harness.Ui.Run(() => _panel.Message).ShouldBe("Mine");
    }

    [Fact]
    public async Task A_draft_that_arrives_after_the_thread_works_again_is_dropped()
    {
        // Working again cancels the draft (issue #64); this one's reply was in by then, so the panel must drop it itself.
        _harness.World.CommitDrafts.AnswersWhenCancelled = true;
        _harness.World.CommitDrafts.Hold = new TaskCompletionSource();
        _harness.World.Commits.Set(State(met: true));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.Ui.Post(_panel.Withdraw);

        using (_harness.Ui.Hold())
        {
            Task applied = _harness.Ui.QueuedAsync();
            _harness.World.CommitDrafts.Hold.SetResult();
            await applied;
        }

        _harness.Ui.Run(() => (_panel.Message, _panel.DraftLine)).ShouldBe((string.Empty, string.Empty));
    }

    // Reviewer, Major 5: each of these fails when the guard it names is taken out.

    [Fact]
    public async Task A_message_typed_while_the_draft_is_on_its_way_is_kept()
    {
        _harness.World.CommitDrafts.Hold = new TaskCompletionSource();
        _harness.World.Commits.Set(State(met: true));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.Ui.Post(() => _panel.Message = "Mine");

        using (_harness.Ui.Hold())
        {
            Task applied = _harness.Ui.QueuedAsync();
            _harness.World.CommitDrafts.Hold.SetResult();
            await applied;
        }

        _harness.Ui.Run(() => (_panel.Message, _panel.DraftLine, _panel.IsDrafting)).ShouldBe(("Mine", CommitSentences.OwnMessage, false));
    }

    [Fact]
    public async Task Commit_without_review_is_not_offered_while_the_rule_is_met()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.CanCommitWithoutReview)).ShouldBe((true, false));
    }

    [Fact]
    public async Task Commit_is_off_while_a_commit_is_under_way()
    {
        await ShowAsync(State(met: true) with { HooksWillRun = true, Hooks = HooksAnswer.NotAsked });

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        bool canCommit = _harness.Ui.Run(() => _panel.CanCommit);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await commit;

        canCommit.ShouldBeFalse();
    }

    [Fact]
    public async Task A_draft_that_throws_says_it_was_not_drafted_and_stops_drafting()
    {
        _harness.World.CommitDrafts.Failure = new InvalidOperationException("The fake was told to fail.");

        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => (_panel.IsDrafting, _panel.DraftLine, _panel.Message)).ShouldBe((false, CommitSentences.NotDrafted, string.Empty));
    }

    [Fact]
    public async Task A_state_that_cannot_be_read_still_arrives_with_nothing_offered()
    {
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");

        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived);

        (_harness.Ui.Run(() => _panel.IsOffered), _harness.World.CommitDrafts.Asked.Count).ShouldBe((false, 0));
    }

    // The rule section (AC-1, DQ-218).

    [Fact]
    public async Task Change_shows_the_rule_in_rows()
    {
        CommitViewModel panel = WithRules();
        await _harness.World.ReviewRules.SetAsync(Project, [new("reviewer", "verdict == \"pass\""), new("mine", "ok == true", FromProject: true)], CancellationToken.None);

        ReviewRuleEditor editor = await EditRuleAsync(panel);

        _harness.Ui.Run(() => editor.Rows.Select(row => (row.Agent, row.Condition, row.FromProject)).ToArray())
            .ShouldBe([("reviewer", "verdict == \"pass\"", false), ("mine", "ok == true", true)]);
    }

    [Fact]
    public async Task Save_sets_the_rule_the_rows_say_and_closes_them()
    {
        CommitViewModel panel = WithRules();
        ReviewRuleEditor editor = await EditRuleAsync(panel);
        _harness.Ui.Run(() => editor.Rows[0].Condition = "verdict == \"approved\"");
        await CheckedAsync(editor);

        await _harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null));

        (await _harness.World.ReviewRules.ReadAsync(Project, CancellationToken.None)).Reviewers.ShouldBe([new("reviewer", "verdict == \"approved\"")]);
        _harness.Ui.Run(() => panel.IsEditingRule).ShouldBeFalse();
    }

    [Fact]
    public async Task Cancel_closes_the_rows_and_sets_nothing()
    {
        CommitViewModel panel = WithRules();
        ReviewRuleEditor editor = await EditRuleAsync(panel);
        _harness.Ui.Run(() => editor.Rows[0].Condition = "ok == true");

        _harness.Ui.Post(() => editor.CancelCommand.Execute(null));

        _harness.Ui.Run(() => panel.IsEditingRule).ShouldBeFalse();
        (await _harness.World.ReviewRules.ReadAsync(Project, CancellationToken.None)).IsDefault.ShouldBeTrue();
    }

    [Fact]
    public async Task A_rule_the_engine_refuses_keeps_the_rows_open_with_its_reason()
    {
        CommitViewModel panel = WithRules();
        ReviewRuleEditor editor = await EditRuleAsync(panel);
        _harness.World.ReviewRules.RefuseNextSet = "Mine is not an agent's name.";

        await _harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (editor.Problem, ReferenceEquals(panel.RuleEditor, editor), panel.RuleProblem)).ShouldBe(("Mine is not an agent's name.", true, string.Empty));
    }

    private async Task<ReviewRuleEditor> EditRuleAsync(CommitViewModel panel)
    {
        await ShowAsync(panel, State(met: true));
        await _harness.Ui.RunAsync(() => panel.EditRuleCommand.ExecuteAsync(null));
        ReviewRuleEditor editor = _harness.Ui.Run(() => panel.RuleEditor).ShouldNotBeNull();
        await CheckedAsync(editor);
        return editor;
    }

    private Task CheckedAsync(ReviewRuleEditor editor) => _harness.Ui.RunAsync(() => editor.Checking);

    [Fact]
    public async Task The_suggestion_says_each_reviewer_with_its_condition_and_accepting_adds_them()
    {
        CommitViewModel panel = WithRules();
        _harness.World.ReviewRules.Suggest(Project, new RuleSuggestion("s1", [new("infosec", "verdict == \"approved\"")], Problem: null));
        await ShowAsync(panel, State(met: true));
        _harness.Ui.Run(() => (string.Concat(panel.SuggestionLine.Select(run => run.Text)), panel.SuggestedConditions))
            .ShouldBe(("This repository suggests adding infosec to the review rule.", "verdict == \"approved\""));

        await _harness.Ui.RunAsync(() => panel.AcceptSuggestionCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !panel.ShowsSuggestion);

        (await _harness.World.ReviewRules.ReadAsync(Project, CancellationToken.None)).Reviewers.Select(reviewer => reviewer.Agent).ShouldBe(["reviewer", "infosec"]);
    }

    /// <summary>DQ-501: it stands where the rule is chosen, behind Change.</summary>
    [Fact]
    public async Task The_suggestion_stands_behind_Change()
    {
        CommitViewModel panel = WithRules();
        _harness.World.ReviewRules.Suggest(Project, new RuleSuggestion("s1", [new("infosec", "verdict == \"approved\"")], Problem: null));
        await ShowAsync(panel, State(met: true));
        List<string?> changed = [];
        _harness.Ui.Post(() => panel.PropertyChanged += (_, args) => changed.Add(args.PropertyName));
        _harness.Ui.Run(() => panel.ShowsSuggestion).ShouldBeFalse();

        await _harness.Ui.RunAsync(() => panel.EditRuleCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => (panel.ShowsSuggestion, changed.Contains(nameof(CommitViewModel.ShowsSuggestion)))).ShouldBe((true, true));

        _harness.Ui.Post(() => panel.RuleEditor!.CancelCommand.Execute(null));
        _harness.Ui.Run(() => panel.ShowsSuggestion).ShouldBeFalse();
    }

    [Fact]
    public async Task Refusing_the_suggestion_hides_it_and_leaves_the_rule()
    {
        CommitViewModel panel = WithRules();
        _harness.World.ReviewRules.Suggest(Project, new RuleSuggestion("s1", [new("infosec", "verdict == \"approved\"")], Problem: null));
        await ShowAsync(panel, State(met: true));

        await _harness.Ui.RunAsync(() => panel.RefuseSuggestionCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !panel.ShowsSuggestion);

        (await _harness.World.ReviewRules.ReadAsync(Project, CancellationToken.None)).IsDefault.ShouldBeTrue();
    }

    /// <summary>Code review, minor: the rows the user has not saved are never dropped by another press on the same section.</summary>
    [Fact]
    public async Task Change_pressed_again_keeps_the_rows_as_they_are()
    {
        CommitViewModel panel = WithRules();
        ReviewRuleEditor editor = await EditRuleAsync(panel);
        _harness.Ui.Run(() => editor.Rows[0].Condition = "mine == true");
        int brought = 0;
        panel.PropertyChanged += (_, changed) => brought += changed.PropertyName == nameof(CommitViewModel.RuleEditor) ? 1 : 0;

        await _harness.Ui.RunAsync(() => panel.EditRuleCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (ReferenceEquals(panel.RuleEditor, editor), editor.Rows[0].Condition, brought)).ShouldBe((true, "mine == true", 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answering_the_suggestion_keeps_the_rows_and_Add_it_adds_its_reviewers_to_them(bool accept)
    {
        CommitViewModel panel = WithRules();
        _harness.World.ReviewRules.Suggest(Project, new RuleSuggestion("s1", [new("infosec", "verdict == \"approved\"")], Problem: null));
        ReviewRuleEditor editor = await EditRuleAsync(panel);
        _harness.Ui.Run(() => editor.Rows[0].Condition = "mine == true");

        await _harness.Ui.RunAsync(() => (accept ? panel.AcceptSuggestionCommand : panel.RefuseSuggestionCommand).ExecuteAsync(null));
        await _harness.Ui.Until(() => !panel.ShowsSuggestion);

        _harness.Ui.Run(() => (ReferenceEquals(panel.RuleEditor, editor), string.Join(", ", editor.Rows.Select(row => row.Agent + ": " + row.Condition))))
            .ShouldBe((true, accept ? "reviewer: mine == true, infosec: verdict == \"approved\"" : "reviewer: mine == true"));
        await CheckedAsync(editor);
        await _harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => panel.IsEditingRule).ShouldBeFalse();
        (await _harness.World.ReviewRules.ReadAsync(Project, CancellationToken.None)).Reviewers.Count.ShouldBe(accept ? 2 : 1);
    }

    [Fact]
    public void A_suggestion_draws_a_hidden_character_as_a_replacement() =>
        CommitSentences.SuggestedConditions(new RuleSuggestion("s1", [new("infosec", "verdict == \"a\u202Eb\"")], Problem: null)).ShouldBe("verdict == \"a\uFFFDb\"");

    [Fact]
    public void Two_suggested_reviewers_are_named_and_each_condition_says_whose_it_is()
    {
        RuleSuggestion suggestion = new("s1", [new("infosec", "ok == true"), new("triage", "findings == 0")], Problem: null);

        CommitSentences.Suggestion(suggestion).ShouldBe(
            [new("This repository suggests adding "), new("infosec", DialogRunStyle.Strong), new(" and "), new("triage", DialogRunStyle.Strong), new(" to the review rule.")]);
        CommitSentences.SuggestedConditions(suggestion).ShouldBe("infosec: ok == true\ntriage: findings == 0");
    }

    [Fact]
    public async Task A_suggestion_that_cannot_be_read_says_why_and_offers_nothing()
    {
        CommitViewModel panel = WithRules();
        _harness.World.ReviewRules.Suggest(Project, new RuleSuggestion("s1", [], Problem: "It has no reviewers."));
        await ShowAsync(panel, State(met: true));

        _harness.Ui.Run(() => (string.Concat(panel.SuggestionLine.Select(run => run.Text)), panel.SuggestedConditions, panel.CanAcceptSuggestion))
            .ShouldBe(("The repository's review suggestion can't be read: It has no reviewers.", string.Empty, false));
    }

    // Saving the workflow's report (AC-13).

    [Fact]
    public async Task Save_report_saves_the_reports_name_into_the_folder_named_and_says_where()
    {
        CommitViewModel panel = WithRules();
        _harness.World.Files.SaveAnswer = new ReportSaved("docs/reports/provider-interface.md");
        _harness.Ui.Post(() => panel.ReportName = "provider-interface.md");
        await ShowAsync(panel, State(met: true));
        _harness.Ui.Post(() => panel.ReportFolder = " docs/reports ");

        await _harness.Ui.RunAsync(() => panel.SaveReportCommand.ExecuteAsync(null));

        _harness.World.Files.Saves.ShouldBe([(Thread, "provider-interface.md", "docs/reports")]);
        _harness.Ui.Run(() => panel.ReportLine).ShouldBe("Saved as docs/reports/provider-interface.md.");
    }

    [Fact]
    public async Task A_second_save_while_one_is_under_way_does_nothing()
    {
        CommitViewModel panel = WithRules();
        _harness.World.Files.HoldSave = new TaskCompletionSource();
        _harness.Ui.Post(() => panel.ReportName = "provider-interface.md");
        await ShowAsync(panel, State(met: true));

        Task first = _harness.Ui.RunAsync(() => panel.SaveReportCommand.ExecuteAsync(null));
        await _harness.World.Files.FirstSave.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        Task second = _harness.Ui.RunAsync(() => panel.SaveReportCommand.ExecuteAsync(null));
        _harness.World.Files.HoldSave.SetResult();
        await Task.WhenAll(first, second);

        _harness.World.Files.Saves.Count.ShouldBe(1);
    }

    // What a screen reader is told.

    [Fact]
    public async Task A_commit_made_is_announced()
    {
        List<string> said = [];
        _panel.Announced += said.Add;
        await ShowAsync(State(met: true));

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.CommittedLine.Length > 0);

        said.ShouldBe(["Committed 0101010 on saffron/fixture."]);
    }

    [Fact]
    public async Task A_refused_commit_is_announced()
    {
        List<string> said = [];
        _panel.Announced += said.Add;
        await ShowAsync(State(met: true));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.TreeChanged);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        said.ShouldBe([CommitSentences.Refusal(new CommitRefused(CommitRefusal.TreeChanged))]);
    }

    [Fact]
    public async Task Each_file_row_says_its_change_in_words_to_a_screen_reader()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => _panel.FileRows.Select(file => file.AccessibleName).ToList())
            .ShouldBe(["Modified src/core/session.ts", "Added src/providers/registry.ts"]);
    }

    [Fact]
    public async Task The_hooks_line_alone_shows_the_status_strip()
    {
        await ShowAsync(State(met: true) with { HooksWillRun = true, Hooks = HooksAnswer.Skip });

        _harness.Ui.Run(() => (_panel.ShowsRuleLine, _panel.ShowsHooksLine, _panel.ShowsWarnings)).ShouldBe((false, true, true));
    }

    [Fact]
    public async Task The_attributes_warning_alone_shows_the_status_strip()
    {
        await ShowAsync(State(met: true) with { TouchesHooksOrAttributes = true });

        _harness.Ui.Run(() => _panel.ShowsWarnings).ShouldBeTrue();
    }

    // --- Feature 0034, AC-10: a change to the project's .saffron/commands.yml is called out beside the hooks warning (DQ-240)

    [Fact]
    public async Task A_change_to_the_projects_commands_file_is_called_out()
    {
        await ShowAsync(State(met: true) with { TouchesProjectCommands = true });

        _harness.Ui.Run(() => (_panel.CommandsWarning, _panel.ShowsCommandsWarning)).ShouldBe((CommitWarnings.ProjectCommands, true));
    }

    [Fact]
    public async Task Changes_without_the_projects_commands_file_say_nothing_of_it()
    {
        await ShowAsync(State(met: true) with { TouchesHooksOrAttributes = true });

        _harness.Ui.Run(() => (_panel.CommandsWarning, _panel.ShowsCommandsWarning)).ShouldBe((string.Empty, false));
    }

    [Fact]
    public async Task The_commands_warning_alone_shows_the_status_strip()
    {
        await ShowAsync(State(met: true) with { TouchesProjectCommands = true });

        _harness.Ui.Run(() => (_panel.ShowsRuleLine, _panel.ShowsHooksLine, _panel.ShowsAttributesWarning, _panel.ShowsWarnings)).ShouldBe((false, false, false, true));
    }

    private const string Project = "project-1";

    private CommitViewModel WithRules()
    {
        CommitViewModel panel = new(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            Rules = _harness.World.ReviewRules,
            ThreadFiles = _harness.World.Files,
        };
        _disposables.Add(panel);
        return panel;
    }

    private readonly List<IDisposable> _disposables = [];

    private async Task ShowAsync(CommitViewModel panel, CommitState state)
    {
        _harness.World.Commits.Set(state with { ProjectId = Project });
        _harness.Ui.Post(() => panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(panel.RefreshAsync);
        await _harness.Ui.Until(() => panel.HasArrived && !panel.IsDrafting);
    }

    [Fact]
    public async Task The_panel_says_which_steps_ran_on_these_changes_a_missing_reviewer_first()
    {
        await ShowAsync(State(met: false) with
        {
            Steps = [new StepRan("infosec", StepRanStatus.NotRun), new StepRan("build", StepRanStatus.Ran), new StepRan("checks", StepRanStatus.Failed), new StepRan("review", StepRanStatus.ChangedSince)],
        });

        _harness.Ui.Run(() => _panel.StepsLine).ShouldBe("Steps: infosec didn't run, build ran, checks failed, review ran on an earlier version.");
    }

    [Fact]
    public async Task No_step_ran_draws_no_steps_line()
    {
        await ShowAsync(State(met: true));

        _harness.Ui.Run(() => _panel.ShowsStepsLine).ShouldBeFalse();
    }
}
