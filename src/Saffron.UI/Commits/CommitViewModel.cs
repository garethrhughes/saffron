using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Commits;

/// <summary>A file a commit takes, as WsDone draws it: its mark, A in the ok colour, and its path.</summary>
public sealed record CommitFileRow(string Mark, string Path, bool IsAdded)
{
    /// <summary>What a screen reader says for the row: the change in words, then the path (reviewer, accessibility).</summary>
    public string AccessibleName => CommitSentences.FileRowName(Mark, Path);
}

/// <summary>One reviewer of the rule and where it stands, in plain words (AC-3).</summary>
public sealed record ReviewerLine(string Text, bool Passed);

/// <summary>
/// The Commit panel of one thread (feature 0020, AC-3 to AC-5, AC-12 and AC-13; frame WsDone): what a commit takes, where the
/// review rule stands for that very tree, the message drafted from the diff, Commit and "Commit without review", the hooks
/// question, a line for each refusal, the rule and the repository's suggestion, and saving the workflow's report. Every engine
/// call runs off the UI thread and what it gives back is applied in one post. The message is the user's text: never logged.
/// </summary>
public sealed partial class CommitViewModel : ObservableObject, IDisposable
{
    /// <summary>The most file rows drawn; the rest are counted under them, and View the whole diff lists every one (DQ-210).</summary>
    public const int MostFileRowsShown = 8;

    private readonly ICommitService? _commits;
    private readonly ICommitMessageDrafts? _drafts;
    private readonly IUiDispatcher _ui;
    private readonly DialogPresenter _dialogs;
    private readonly ThreadId _thread;
    private readonly CancellationTokenSource _life = new();
    private CommitState? _state;
    private bool _draftAsked;
    private bool _shown;
    private bool _disposed;
    private bool _savingReport;

    // A draft in flight belongs to this round; Withdraw or a new tree starts another, and the old draft is then dropped.
    private int _draftRound;
    private string? _draftTree;
    private bool _settingDraft;
    private bool _typed;

    public CommitViewModel(ICommitService? commits, ICommitMessageDrafts? drafts, IUiDispatcher ui, DialogPresenter dialogs, ThreadId thread)
    {
        _commits = commits;
        _drafts = drafts;
        _ui = ui;
        _dialogs = dialogs;
        _thread = thread;
    }

    /// <summary>The project's rule, read and changed in the panel's rule section; null: the section is not drawn.</summary>
    public IReviewRules? Rules { get; init; }

    /// <summary>Saves the workflow's report into the project; null: the report row is not drawn.</summary>
    public IThreadFiles? ThreadFiles { get; init; }

    /// <summary>View the whole diff: the thread shows the Changes view in the panel.</summary>
    public event Action? WholeDiffRequested;

    /// <summary>Raised on the UI thread when what the panel offers changed, so the thread can say Commit or Changes.</summary>
    public event Action? OfferChanged;

    /// <summary>A sentence for a screen reader: what a commit made, or why it was refused. On the UI thread.</summary>
    public event Action<string>? Announced;

    /// <summary>The first state has arrived.</summary>
    [ObservableProperty]
    public partial bool HasArrived { get; private set; }

    /// <summary>There is something to commit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsNothingToCommit), nameof(ShowsRuleLine), nameof(ShowsStatus))]
    public partial bool HasChanges { get; private set; }

    /// <summary>The file name of the report the workflow wrote, in the thread's reports folder; set by the thread. Null: none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(IsOffered))]
    public partial string? ReportName { get; set; }

    public bool HasReport => ReportName is not null && ThreadFiles is not null && _state?.Unavailable is not (CommitUnavailable.Scratchpad or CommitUnavailable.NotARepository or CommitUnavailable.NotFound);

    /// <summary>
    /// The panel has something to show in place of the diff: changes to commit, a commit just made, or a report to save. A Scratchpad
    /// or non-git thread has none of these (AC-9).
    /// </summary>
    public bool IsOffered => HasChanges || CommittedLine.Length > 0 || HasReport;

    public bool ShowsNothingToCommit => !HasChanges;

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileRow> FileRows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreFiles))]
    public partial string MoreFilesText { get; private set; } = string.Empty;

    public bool HasMoreFiles => MoreFilesText.Length > 0;

    [ObservableProperty]
    public partial IReadOnlyList<ReviewerLine> Reviewers { get; private set; } = [];

    /// <summary>Which steps ran on these changes (AC-7; proposal 0003, C); empty when none ran.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsStepsLine))]
    public partial string StepsLine { get; private set; } = string.Empty;

    public bool ShowsStepsLine => StepsLine.Length > 0;

    [ObservableProperty]
    public partial string RuleLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsRuleLine), nameof(ShowsStatus))]
    public partial bool RuleMet { get; private set; }

    /// <summary>The waiting sentence shows while there is something to commit and the rule is not met (DQ-211).</summary>
    public bool ShowsRuleLine => HasChanges && !RuleMet;

    /// <summary>The strip over the footer has something to say.</summary>
    public bool ShowsStatus => ShowsRuleLine || ShowsHooksLine || ShowsAttributesWarning || ShowsCommandsWarning || ShowsRefusal || ShowsCommitted;

    /// <summary>The message box. What the user types is never replaced by a draft.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview))]
    public partial string Message { get; set; } = string.Empty;

    partial void OnMessageChanged(string value)
    {
        if (!_settingDraft)
        {
            _typed = value.Trim().Length > 0;
            if (_typed && DraftLine != CommitSentences.Drafting)
            {
                DraftLine = CommitSentences.OwnMessage;
            }
        }
    }

    [ObservableProperty]
    public partial bool IsDrafting { get; private set; }

    /// <summary>The line under the box: drafted, drafting, or why there is no draft.</summary>
    [ObservableProperty]
    public partial string DraftLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHooksLine), nameof(ShowsStatus))]
    public partial string HooksLine { get; private set; } = string.Empty;

    public bool ShowsHooksLine => HooksLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAttributesWarning), nameof(ShowsStatus))]
    public partial string AttributesWarning { get; private set; } = string.Empty;

    public bool ShowsAttributesWarning => AttributesWarning.Length > 0;

    /// <summary>Feature 0034, AC-10 (DQ-240): the project's <c>.saffron/commands.yml</c> is among the changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCommandsWarning), nameof(ShowsStatus))]
    public partial string CommandsWarning { get; private set; } = string.Empty;

    public bool ShowsCommandsWarning => CommandsWarning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRefusal), nameof(ShowsStatus))]
    public partial string RefusalLine { get; private set; } = string.Empty;

    public bool ShowsRefusal => RefusalLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCommitted), nameof(IsOffered), nameof(ShowsStatus))]
    public partial string CommittedLine { get; private set; } = string.Empty;

    public bool ShowsCommitted => CommittedLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Commit: the rule met for this very tree and a message to commit with (AC-3).</summary>
    public bool CanCommit => HasChanges && RuleMet && HasMessage && !IsBusy;

    /// <summary>"Commit without review": only while the rule is not met (AC-5).</summary>
    public bool CanCommitWithoutReview => HasChanges && !RuleMet && HasMessage && !IsBusy;

    private bool HasMessage => Message.Trim().Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRule))]
    public partial string RuleSummary { get; private set; } = string.Empty;

    public bool HasRule => RuleSummary.Length > 0;

    [ObservableProperty]
    public partial bool IsEditingRule { get; private set; }

    [ObservableProperty]
    public partial string RuleDraft { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRuleProblem))]
    public partial string RuleProblem { get; private set; } = string.Empty;

    public bool ShowsRuleProblem => RuleProblem.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSuggestion))]
    public partial string SuggestionLine { get; private set; } = string.Empty;

    public bool ShowsSuggestion => SuggestionLine.Length > 0;

    [ObservableProperty]
    public partial bool CanAcceptSuggestion { get; private set; }

    private string? _suggestionId;

    /// <summary>The report's folder, relative to the project; the user can change it (AC-13).</summary>
    [ObservableProperty]
    public partial string ReportFolder { get; set; } = ReportSaving.DefaultFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReportLine))]
    public partial string ReportLine { get; private set; } = string.Empty;

    public bool ShowsReportLine => ReportLine.Length > 0;

    /// <summary>
    /// Reads the thread's commit state again, off the UI thread. Nothing leaves the machine here: the draft is asked for only while
    /// the panel is shown (<see cref="SetShown"/>; reviewer, Major 1).
    /// </summary>
    public async Task RefreshAsync()
    {
        if (_commits is null || _disposed)
        {
            return;
        }

        CommitState? state = null;
        ReviewRuleView? rule = null;
        try
        {
            CancellationToken stopped = _life.Token;
            state = await Task.Run(() => _commits.ReadStateAsync(_thread, stopped), stopped).ConfigureAwait(false);
            rule = Rules is not null && state.ProjectId is { } project
                ? await Task.Run(() => Rules.ReadAsync(project, stopped), stopped).ConfigureAwait(false)
                : null;
        }
#pragma warning disable CA1031 // Whatever the service throws, the panel outlives it: the type is logged by the head, and the panel says what it had.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
        }

        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (state is not null)
            {
                Apply(state);
            }

            ApplyRule(rule);
            HasArrived = true;
            StartDraftIfWanted();
        });
    }

    /// <summary>
    /// The thread shows the panel, or stops showing it (on the UI thread). The diff is sent for a draft only once the panel is shown
    /// with something to commit and an empty box, so opening a thread never sends it (reviewer, Major 1).
    /// </summary>
    public void SetShown(bool shown)
    {
        _shown = shown;
        StartDraftIfWanted();
    }

    /// <summary>The thread is working again: nothing is offered until it stops and the state is read again. On the UI thread.</summary>
    public void Withdraw()
    {
        CommittedLine = string.Empty;
        RefusalLine = string.Empty;
        DropDraft();
        Apply(CommitState.Without(_thread, CommitUnavailable.ThreadWorking));
    }

    /// <summary>
    /// A draft made for a tree that is gone goes with it: an untyped box is emptied and a new draft may be asked for (reviewer,
    /// Major 2). What the user typed stays.
    /// </summary>
    private void DropDraft()
    {
        _draftRound++;
        _draftAsked = false;
        _draftTree = null;
        IsDrafting = false;
        if (_typed)
        {
            return;
        }

        _settingDraft = true;
        Message = string.Empty;
        _settingDraft = false;
        DraftLine = string.Empty;
    }

    private void StartDraftIfWanted()
    {
        if (!_shown || _disposed || !HasChanges || _typed || _draftAsked || _drafts is null || _state?.Tree is not { } tree)
        {
            return;
        }

        _draftAsked = true;
        _draftTree = tree;
        IsDrafting = true;
        DraftLine = CommitSentences.Drafting;
        _ = DraftAsync(_drafts, ++_draftRound);
    }

    private async Task DraftAsync(ICommitMessageDrafts drafts, int round)
    {
        CommitDraft draft = new(Message: null);
        try
        {
            CancellationToken stopped = _life.Token;
            draft = await Task.Run(() => drafts.DraftAsync(_thread, stopped), stopped).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A draft that fails is a draft not made: the panel says so, and "Drafting…" never stays.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
        }
        finally
        {
            _ui.Post(() => ApplyDraft(round, draft));
        }
    }

    private static void Report(Exception failure)
    {
        if (failure is not OperationCanceledException and not ObjectDisposedException)
        {
            Subscription.Faulted?.Invoke(failure);
        }
    }

    private void Apply(CommitState state)
    {
        bool offered = IsOffered;
        if (_draftAsked && !string.Equals(state.Tree, _draftTree, StringComparison.Ordinal))
        {
            DropDraft();
        }

        _state = state;
        FileRows = [.. state.Files.Take(MostFileRowsShown).Select(file => new CommitFileRow(CommitSentences.Mark(file.Kind), file.Path, file.Kind == ChangeKind.Added))];
        int more = state.Files.Count - FileRows.Count + state.MoreFiles;
        MoreFilesText = more > 0 ? CommitSentences.MoreFiles(more) : string.Empty;
        Reviewers = [.. state.Review.Reviewers.Select(check => new ReviewerLine(CommitSentences.Reviewer(check), check.Status == ReviewerStatus.Passed))];
        RuleMet = state.Review.Met;
        StepsLine = CommitSentences.StepsRan(state.Steps);
        RuleLine = state.Review.RuleProblem ?? (state.Review.Met ? CommitSentences.RuleMet : CommitSentences.RuleNotMet);
        HooksLine = !state.HooksWillRun ? string.Empty : state.Hooks switch
        {
            HooksAnswer.Run => CommitSentences.HooksRunOutsideSandbox,
            HooksAnswer.Skip => CommitSentences.HooksSkipped,
            _ => string.Empty,
        };
        AttributesWarning = state.TouchesHooksOrAttributes ? CommitSentences.TouchesHooksOrAttributes : string.Empty;
        CommandsWarning = state.TouchesProjectCommands ? CommitSentences.TouchesProjectCommands : string.Empty;
        HasChanges = state.HasChanges;
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(IsOffered));
        if (offered != IsOffered)
        {
            OfferChanged?.Invoke();
        }
    }

    private void ApplyRule(ReviewRuleView? rule)
    {
        if (rule is null)
        {
            return;
        }

        RuleSummary = CommitSentences.RuleSummary(rule);
        RuleProblem = rule.Problem ?? string.Empty;
        _suggestionId = rule.Suggestion?.Id;
        SuggestionLine = rule.Suggestion is { } suggestion ? CommitSentences.Suggestion(suggestion) : string.Empty;
        CanAcceptSuggestion = rule.Suggestion is { Problem: null, Adds.Count: > 0 };
        if (IsEditingRule && rule.Problem is null)
        {
            IsEditingRule = false;
        }
    }

    private void ApplyDraft(int round, CommitDraft draft)
    {
        if (round != _draftRound || _disposed)
        {
            return;
        }

        IsDrafting = false;
        if (_typed)
        {
            DraftLine = CommitSentences.OwnMessage;
            return;
        }

        if (draft.Message is { Length: > 0 } message)
        {
            _settingDraft = true;
            Message = message;
            _settingDraft = false;
            DraftLine = CommitSentences.Drafted;
        }
        else
        {
            DraftLine = CommitSentences.NotDrafted;
        }
    }

    [RelayCommand]
    private void ViewWholeDiff() => WholeDiffRequested?.Invoke();

    /// <summary>Commit (AC-3): asks the hooks question first when it has not been answered.</summary>
    [RelayCommand]
    private Task CommitAsync() => CommitCoreAsync(withoutReview: false);

    /// <summary>"Commit without review" (AC-5): asks first, in the window's dialog, and says the thread records it.</summary>
    [RelayCommand]
    private Task CommitWithoutReviewAsync() => CommitCoreAsync(withoutReview: true);

    private async Task CommitCoreAsync(bool withoutReview)
    {
        if (_commits is null || _state is not { Tree: { } tree } state || IsBusy)
        {
            return;
        }

        string message = Message;
        IsBusy = true;
        try
        {
            if (state.HooksWillRun && state.Hooks == HooksAnswer.NotAsked)
            {
                int hooks = await _dialogs.ShowFromAnyThreadAsync(_ui, HooksDialog()).ConfigureAwait(false);
                if (hooks is not (1 or 2))
                {
                    return;
                }

                HooksAnswer answer = await Task.Run(() => _commits.SetHooksAnswerAsync(_thread, runHooks: hooks == 2, CancellationToken.None)).ConfigureAwait(false);
                state = state with { Hooks = answer };
                _ui.Post(() => _state = state);
            }

            if (withoutReview && await _dialogs.ShowFromAnyThreadAsync(_ui, WithoutReviewDialog(state)).ConfigureAwait(false) != 1)
            {
                return;
            }

            CommitRequest request = new(_thread, tree, message);
            CommitResult result = await Task.Run(() => withoutReview
                ? _commits.CommitWithoutReviewAsync(request, CancellationToken.None)
                : _commits.CommitAsync(request, CancellationToken.None)).ConfigureAwait(false);
            _ui.Post(() => ApplyResult(result));
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    private void ApplyResult(CommitResult result)
    {
        switch (result)
        {
            case Committed committed:
                RefusalLine = string.Empty;
                CommittedLine = CommitSentences.Committed(committed.Commit);
                Announced?.Invoke(CommittedLine);
                _settingDraft = true;
                Message = string.Empty;
                _settingDraft = false;
                _typed = false;
                _draftAsked = false;
                _draftTree = null;
                DraftLine = string.Empty;
                break;
            case CommitRefused refused:
                RefusalLine = CommitSentences.Refusal(refused);
                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    private static DialogRequest HooksDialog() => new(
        CommitSentences.HooksQuestion,
        [new DialogRun(CommitSentences.HooksQuestionBody)],
        [],
        [
            new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost),
            new DialogButton(CommitSentences.SkipHooks, DialogButtonKind.Raised),
            new DialogButton(CommitSentences.RunHooks, DialogButtonKind.Raised),
        ],
        FocusedButton: 0,
        CancelButton: 0,
        DialogWidth.Wide);

    private static DialogRequest WithoutReviewDialog(CommitState state) => new(
        CommitSentences.WithoutReviewTitle,
        [new DialogRun(CommitSentences.WithoutReviewBody)],
        state.HooksWillRun && state.Hooks == HooksAnswer.Run ? [[new DialogRun(CommitSentences.HooksRunOutsideSandbox)]] : [],
        [new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(CommitSentences.CommitWithoutReview, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0);

    /// <summary>The rule section's Change: the box holds the rule as text (DQ-218).</summary>
    [RelayCommand]
    private async Task EditRuleAsync()
    {
        if (Rules is null || _state?.ProjectId is not { } project)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => Rules.ReadAsync(project, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            RuleDraft = CommitSentences.RuleText(view.Reviewers);
            RuleProblem = string.Empty;
            IsEditingRule = true;
        });
    }

    [RelayCommand]
    private void CancelRule()
    {
        IsEditingRule = false;
        RuleProblem = string.Empty;
    }

    /// <summary>Sets the rule from the box; a refusal leaves the box open with the engine's reason.</summary>
    [RelayCommand]
    private async Task SaveRuleAsync()
    {
        if (Rules is null || _state?.ProjectId is not { } project)
        {
            return;
        }

        if (CommitSentences.ParseRule(RuleDraft) is not { Count: > 0 } reviewers)
        {
            RuleProblem = CommitSentences.RuleHint;
            return;
        }

        ReviewRuleView view = await Task.Run(() => Rules.SetAsync(project, reviewers, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRule(view));
        if (view.Problem is null)
        {
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task AcceptSuggestionAsync() => AnswerSuggestionAsync(accept: true);

    [RelayCommand]
    private Task RefuseSuggestionAsync() => AnswerSuggestionAsync(accept: false);

    private async Task AnswerSuggestionAsync(bool accept)
    {
        if (Rules is null || _state?.ProjectId is not { } project || _suggestionId is not { } id)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => accept
            ? Rules.AcceptSuggestionAsync(project, id, CancellationToken.None)
            : Rules.RefuseSuggestionAsync(project, id, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRule(view));
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the report into the folder named (AC-13); the file is new, and the panel then shows it as a change to commit. One save
    /// at a time: a second click while one is under way does nothing (reviewer, minor).
    /// </summary>
    [RelayCommand]
    private async Task SaveReportAsync()
    {
        if (ThreadFiles is null || ReportName is not { } report || _savingReport)
        {
            return;
        }

        _savingReport = true;
        string folder = ReportFolder.Trim();
        try
        {
            ReportSaveResult result = await Task.Run(() => ThreadFiles.SaveReportToProjectAsync(_thread, report, folder, CancellationToken.None)).ConfigureAwait(false);
            _ui.Post(() => ReportLine = CommitSentences.ReportSave(result));
        }
        finally
        {
            _ui.Post(() => _savingReport = false);
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>Stops a read or a draft in flight: the diff is not sent for a thread no longer shown.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _life.Cancel();
        _life.Dispose();
    }
}
