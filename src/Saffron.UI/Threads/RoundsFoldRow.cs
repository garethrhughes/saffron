using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Saffron.UI.Threads;

/// <summary>
/// A loop's earlier rounds, folded into one row (feature 0016, section 4; WsRounds): "Rounds 1 and 2" and, at the right,
/// "2 rounds". Pressed, the rounds' own rows show under it, as they were; pressed again, they fold. It sorts where the
/// first folded row did.
/// </summary>
public sealed partial class RoundsFoldRow : TranscriptRow
{
    private readonly Action<RoundsFoldRow> _toggled;

    /// <param name="toggled">What pressing it does: the thread shows or hides the folded rows.</param>
    public RoundsFoldRow(IReadOnlyList<TranscriptRow> folded, int lastRound, Action<RoundsFoldRow> toggled)
        : base(folded[0].Seq)
    {
        Folded = [.. folded];
        LastRound = lastRound;
        _toggled = toggled;
        ToggleCommand = new RelayCommand(() => _toggled(this));
    }

    /// <summary>The rows the fold holds, oldest first; shown under it while it is open.</summary>
    public List<TranscriptRow> Folded { get; }

    /// <summary>The last round it holds; it holds every round from 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(CountText), nameof(AccessibleName))]
    public partial int LastRound { get; set; }

    /// <summary>True while the folded rows show under it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsExpanded { get; set; }

    public string Text => WorkflowSentences.EarlierRounds(LastRound);

    public string CountText => WorkflowSentences.RoundCount(LastRound);

    public string AccessibleName => WorkflowSentences.EarlierRoundsName(LastRound, IsExpanded);

    public IRelayCommand ToggleCommand { get; }
}
