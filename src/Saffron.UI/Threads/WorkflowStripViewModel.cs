using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>One pill of the strip (Main; StagesDetails): a step in file order, its latest execution's mark, the accent while current.</summary>
public sealed class StripPillViewModel(StripPill pill, bool hasRuleBefore, Action<string?> open)
{
    public string Label { get; } = pill.Label;

    public StatusMarkKind Mark { get; } = StageSentences.MarkKind(pill.Mark);

    /// <summary>The step the workflow is at: the accent border, 600 and title ink (Main).</summary>
    public bool IsCurrent { get; } = pill.IsCurrent;

    /// <summary>The 18 by 1 rule that joins it to the pill before (Main).</summary>
    public bool HasRuleBefore { get; } = hasRuleBefore;

    public string AccessibleName { get; } = StageSentences.PillName(pill);

    /// <summary>Why a step was skipped (ADR 0064; DQ-209), or its round and its agent's word (DQ-542). Empty for any other.</summary>
    public string Tooltip { get; } = pill.Note ?? StageSentences.PillWord(pill) ?? string.Empty;

    /// <summary>Opens Stages at the step's latest execution (AC-5); at the current one for a step that has not run.</summary>
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(pill.LatestKey));
}

/// <summary>
/// The workflow strip under a workflow thread's header (feature 0018, section 2; Main, StagesDetails; DQ-188, DQ-189):
/// "Workflow", the pills, the loop's sentence, "round n of m", a divider, the Conversation | Stages switch and, once a
/// report is written, Open report. A thread that runs no workflow has none. Fed whole by each value the engine sends.
/// </summary>
/// <param name="openStages">Opens Stages at a row; null for the step the workflow is at.</param>
/// <param name="showConversation">Back to the thread's conversation.</param>
/// <param name="openReport">Opens the report's path in the file view (AC-7); null where nothing opens one.</param>
public sealed partial class WorkflowStripViewModel(Action<string?> openStages, Action showConversation, Action<string, FileViewReason>? openReport = null) : ObservableObject
{
    private string? _reportPath;

    /// <summary>"Workflow" as drawn: in capitals, as the frame's <c>text-transform: uppercase</c>.</summary>
    public string WorkflowLabel { get; } = StageSentences.Workflow.ToUpperInvariant();

    /// <summary>The strip's accessible name (StagesDetails: aria-label "Workflow").</summary>
    public string AccessibleName { get; } = StageSentences.Workflow;

    public string ConversationText { get; } = StageSentences.Conversation;

    public string StagesText { get; } = StageSentences.Stages;

    public string SwitchName { get; } = StageSentences.ThreadView;

    public string OpenReportText { get; } = StageSentences.OpenReport;

    /// <summary>The engine's first value has arrived; until then nothing is drawn.</summary>
    [ObservableProperty]
    public partial bool HasArrived { get; private set; }

    /// <summary>The thread runs a workflow: the strip is drawn.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<StripPillViewModel> Pills { get; private set; } = [];

    /// <summary>The current pill's place, which the strip keeps in view as the pills scroll (DQ-189); -1 for none.</summary>
    [ObservableProperty]
    public partial int CurrentPillIndex { get; private set; } = -1;

    /// <summary>"Developer and Reviewer loop until approved" while the workflow is in a loop.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoop), nameof(RoundTooltip), nameof(SentenceShown))]
    public partial string LoopSentence { get; private set; } = string.Empty;

    public bool HasLoop => LoopSentence.Length > 0;

    /// <summary>"round 2 of 3", or "round 2" (Main): at the right while the workflow is in a loop.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRound))]
    public partial string RoundText { get; private set; } = string.Empty;

    public bool HasRound => RoundText.Length > 0;

    /// <summary>The sentence fits beside the pills; the view sets it from the widths it measures (DQ-189).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoundTooltip), nameof(SentenceShown))]
    public partial bool ShowsLoopSentence { get; set; } = true;

    /// <summary>The sentence is drawn in the row.</summary>
    public bool SentenceShown => HasLoop && ShowsLoopSentence;

    /// <summary>DQ-189: the loop's sentence, in the round's tooltip once it has left the row; null while it shows.</summary>
    public string? RoundTooltip => HasLoop && !ShowsLoopSentence ? LoopSentence : null;

    /// <summary>A report is written (DQ-188): Open report is drawn.</summary>
    [ObservableProperty]
    public partial bool HasReport { get; private set; }

    /// <summary>Open report (DQ-188): the newest report, read-only in the file view, as a returned path opens (AC-7).</summary>
    [RelayCommand(CanExecute = nameof(CanOpenReport))]
    private void OpenReport()
    {
        if (_reportPath is { } path)
        {
            openReport?.Invoke(path, FileViewReason.ToRead);
        }
    }

    private bool CanOpenReport() => _reportPath is not null && openReport is not null;

    /// <summary>Stages shows in place of the conversation: the switch's Stages is pressed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConversation), nameof(ConversationName), nameof(StagesName))]
    public partial bool IsStagesOpen { get; set; }

    public bool IsConversation => !IsStagesOpen;

    /// <summary>The switch's names, saying which is pressed, as the panel's view switch does.</summary>
    public string ConversationName => ChangesSentences.ScopeName(ConversationText, IsConversation);

    public string StagesName => ChangesSentences.ScopeName(StagesText, IsStagesOpen);

    /// <summary>The switch's Stages: opens Stages at the step the workflow is at.</summary>
    [RelayCommand]
    private void ShowStages() => openStages(null);

    [RelayCommand]
    private void ShowConversation() => showConversation();

    /// <summary>Takes the engine's latest value whole.</summary>
    public void Apply(StagesView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        IsShown = view.IsWorkflow;
        Pills = [.. view.Pills.Select((pill, index) => new StripPillViewModel(pill, index > 0, openStages))];
        CurrentPillIndex = view.Pills.ToList().FindIndex(pill => pill.IsCurrent);
        LoopSentence = view.Loop?.Sentence ?? string.Empty;
        RoundText = view.Loop is { } loop ? StageSentences.Round(loop) : string.Empty;
        HasReport = view.ReportPath is not null;
        if (_reportPath != view.ReportPath)
        {
            _reportPath = view.ReportPath;
            OpenReportCommand.NotifyCanExecuteChanged();
        }

        // Last, so whoever waits on it finds the rest in place.
        HasArrived = true;
    }
}
