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
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread);
    }

    public void Dispose() => _harness.Dispose();

    private static CommitState State(bool met, params ReviewerCheck[] reviewers) =>
        new(Thread, CommitUnavailable.None, Tree, TwoFiles, MoreFiles: 0, new ReviewCheck(met, reviewers.Length > 0 ? reviewers : [Passed("reviewer")]), LastCommit: null);

    private static ReviewerCheck Passed(string agent) => new(agent, ReviewRuleView.DefaultCondition, ReviewerStatus.Passed, Review);

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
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
            "checker passed an earlier version; the files changed since",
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
    public async Task Commit_waits_for_the_rule_and_a_message()
    {
        await ShowAsync(State(met: false, new ReviewerCheck("reviewer", ReviewRuleView.DefaultCondition, ReviewerStatus.NotReviewed, null)));

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.CanCommitWithoutReview, _panel.RuleLine)).ShouldBe((false, true, CommitSentences.RuleNotMet));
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

        (asked.Title, string.Concat(asked.Body.Select(run => run.Text))).ShouldBe((CommitSentences.WithoutReviewTitle, CommitSentences.WithoutReviewBody));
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

        asked.Warnings.Select(warning => string.Concat(warning.Select(run => run.Text))).ShouldBe([CommitSentences.HooksRunOutsideSandbox]);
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

        _harness.Ui.Run(() => _panel.HooksLine).ShouldBe(CommitSentences.HooksRunOutsideSandbox);
    }

    [Fact]
    public async Task Changes_to_hooks_or_attributes_are_flagged()
    {
        await ShowAsync(State(met: true) with { TouchesHooksOrAttributes = true });

        _harness.Ui.Run(() => _panel.AttributesWarning).ShouldBe(CommitSentences.TouchesHooksOrAttributes);
    }

    [Theory]
    [InlineData(CommitRefusal.TreeChanged, null, "The files changed since you looked. Check them, then commit again.")]
    [InlineData(CommitRefusal.AnotherThreadWorking, null, "Another thread is working in this folder. Commit when it has finished.")]
    [InlineData(CommitRefusal.HooksChanged, null, "The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was committed.")]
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

    [Fact]
    public void Every_refusal_has_its_own_sentence() =>
        Enum.GetValues<CommitRefusal>().Select(reason => CommitSentences.Refusal(new CommitRefused(reason))).Distinct().Count()
            .ShouldBe(Enum.GetValues<CommitRefusal>().Length);

    [Fact]
    public async Task A_message_the_user_typed_is_never_replaced_by_the_draft()
    {
        _harness.World.Commits.Set(State(met: true));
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
}
