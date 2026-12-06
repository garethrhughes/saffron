using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>Where a tool row sits in the box it shares with its neighbours (feature 0002, section 6.2).</summary>
public enum GroupPosition
{
    /// <summary>A call with no call beside it: the whole box.</summary>
    Only,

    /// <summary>The box's top edge.</summary>
    First,

    /// <summary>Neither edge.</summary>
    Middle,

    /// <summary>The box's bottom edge.</summary>
    Last,
}

/// <summary>The mark before a tool row's status word (States): the working dot while it runs, the needs-you diamond while it waits.</summary>
public enum ToolStatusMark { None, Working, NeedsYou }

/// <summary>
/// One tool call: a fixed-height row of the box its consecutive calls share (feature 0002, section 6.2). Its
/// height is known without measuring: 20 a line, plus the box's border and padding at the top of the first
/// row and the bottom of the last, and the 3 between rows on every other. The thread view model sets
/// <see cref="Position"/> from the row's neighbours.
/// </summary>
public sealed partial class ToolCallRow : TranscriptRow
{
    /// <summary>A command row's tail is at most this many lines (D-17).</summary>
    public const int MaxCommandTailLines = 2;

    public ToolCallRow(ToolCallItem item, GroupPosition position)
        : base(item.Seq)
    {
        Tool = item.Tool;
        Kind = item.Kind;
        Target = item.Target;
        Status = item.Status;
        Tail = item.Tail;
        Decision = item.Decision;
        Position = position;
    }

    public string Tool { get; }

    public ToolKind Kind { get; }

    public string Target { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusColourRole), nameof(StatusMark), nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(Height), nameof(AccessibleName))]
    public partial ToolCallStatus Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(Height))]
    public partial string? Tail { get; private set; }

    /// <summary>Who decided the call (DQ-41): it leads the status word.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(AccessibleName))]
    public partial ToolCallDecision Decision { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Top), nameof(Bottom), nameof(Height))]
    public partial GroupPosition Position { get; set; }

    /// <summary>
    /// The word at the right (DQ-34), led by who decided (DQ-41): "done", "allowed once · done", "denied by you",
    /// "refused", "waiting for you".
    /// </summary>
    public string StatusText => RunSentences.ToolStatus(Status, Decision);

    /// <summary>The status word's colour role (DQ-34): done ok, failed danger, interrupted secondary, the rest warn.</summary>
    public string StatusColourRole => Status switch
    {
        ToolCallStatus.Succeeded => "Color.Ok",
        ToolCallStatus.Failed => "Color.Danger",
        ToolCallStatus.Interrupted => "Color.TextSecondary",
        _ => "Color.Warn",
    };

    /// <summary>The mark drawn before the status word (States; delta 2026-12-07, Transcript).</summary>
    public ToolStatusMark StatusMark => Status switch
    {
        ToolCallStatus.Running => ToolStatusMark.Working,
        ToolCallStatus.WaitingForYou => ToolStatusMark.NeedsYou,
        _ => ToolStatusMark.None,
    };

    /// <summary>The frames draw reads and writes in ok and commands in warn; the kind decides, never the name (D-15).</summary>
    public string NameColourRole => Kind switch
    {
        ToolKind.File => "Color.Ok",
        ToolKind.Command => "Color.Warn",
        _ => "Color.TextSecondary",
    };

    /// <summary>
    /// A command shows its tail for every outcome once it has one (feature 0003, D-17); nothing new is drawn while it
    /// runs or waits. A file call says why only when it failed or was denied (feature 0002, D-13).
    /// </summary>
    public bool HasTail => !string.IsNullOrWhiteSpace(Tail) && (Kind == ToolKind.Command
        ? Status is not (ToolCallStatus.Running or ToolCallStatus.WaitingForYou)
        : Status is ToolCallStatus.Failed or ToolCallStatus.Denied or ToolCallStatus.Refused);

    /// <summary>
    /// The lines under the target: a command's last two non-empty lines, each on a line of its own (DQ-39); a file
    /// call's lines joined into the one line it has for them.
    /// </summary>
    public IReadOnlyList<string> TailLines
    {
        get
        {
            if (!HasTail)
            {
                return [];
            }

            string[] lines = Tail!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return Kind == ToolKind.Command ? lines[^Math.Min(MaxCommandTailLines, lines.Length)..] : [string.Join(' ', lines)];
        }
    }

    /// <summary>The tail as drawn, one line per line.</summary>
    public string TailText => string.Join('\n', TailLines);

    public int Lines => 1 + TailLines.Count;

    /// <summary>The space above the first line: the box's top edge, on its first row.</summary>
    public double Top => Position is GroupPosition.Only or GroupPosition.First ? Metrics.ToolBox.Inset : 0;

    /// <summary>The space under the last line: the box's bottom edge and the transcript's gap, or the gap to the next row.</summary>
    public double Bottom => Position is GroupPosition.Only or GroupPosition.Last ? Metrics.ToolBox.Inset + Metrics.Transcript.RowGap : Metrics.ToolBox.Gap;

    /// <summary>The tail's block under the line (States, DQ-31/39): the 3 between lines, 1 above, its lines, 4 under; none without a tail.</summary>
    public double TailHeight => TailLines.Count == 0 ? 0
        : Metrics.ToolBox.Gap + Metrics.ToolBox.TailMarginTop + (TailLines.Count * Metrics.ToolBox.TailLineHeight) + Metrics.ToolBox.TailMarginBottom;

    /// <summary>What the transcript gives this row, in full. Never measured from the text.</summary>
    public double Height => Top + Metrics.ToolBox.LineHeight + TailHeight + Bottom;

    /// <summary>"{tool} {target}, {status}", for example "Edit notes.md, denied" (section 6.2).</summary>
    public string AccessibleName => RunSentences.ToolRowName(Tool, Target, Status, Decision);

    /// <summary>Takes the call's new status and tail. Returns true when the row's height changed, so it must be measured again.</summary>
    public bool Update(ToolCallItem item)
    {
        double before = Height;
        Status = item.Status;
        Tail = item.Tail;
        Decision = item.Decision;
        return Height != before;
    }
}

/// <summary>
/// The message a Retry sent, drawn as a divider and not a bubble (States and ThreadSingle, DQ-33): the retry icon,
/// "Retried" in 12px secondary ink, a rule, the time at the right; with a note, the note under it in 13px, indented 20.
/// </summary>
/// <param name="time">When it was sent, as "HH:mm" in the user's time zone; empty when not known.</param>
public sealed class RetriedRow(long seq, string note, string time) : TranscriptRow(seq)
{
    public string Label { get; } = RunSentences.RetriedLabel;

    /// <summary>The user's note alone; empty when Retry was pressed with none.</summary>
    public string Note { get; } = note;

    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    public string Time { get; } = time;

    /// <summary>"Retried at 14:32: the note", or as much of it as there is.</summary>
    public string AccessibleName => (Time.Length > 0 ? $"{Label} at {Time}" : Label) + (HasNote ? $": {Note}" : string.Empty);
}

/// <summary>
/// The failure card (WsFailed; feature 0002, section 5.2): the last row of the transcript while the thread is
/// Failed. Not an item: it has no sequence number of its own and always sorts last.
/// </summary>
public sealed partial class FailureCardRow : TranscriptRow
{
    /// <param name="openAgent">Opens an agent on Agents and skills; the card offers it for a reply that missed twice (DQ-86).</param>
    public FailureCardRow(FailureCard card, string body, Func<Task> retry, Func<Task> stop, IRelayCommand openProviders, Action<DefinitionRef>? openAgent = null)
        : base(long.MaxValue)
    {
        Card = card;
        Body = body;
        RetryCommand = new AsyncRelayCommand(retry, () => IsRetryEnabled);
        StopCommand = new AsyncRelayCommand(stop);
        OpenProvidersCommand = openProviders;
        OffersAgent = card is { Kind: RunErrorKind.OutputInvalid, Agent: not null } && openAgent is not null;
        OpenAgentCommand = new RelayCommand(() => openAgent?.Invoke(card.Agent!), () => OffersAgent);
        IsRetryEnabled = card.CanRetry;
    }

    public FailureCard Card { get; }

    public string Title { get; } = RunSentences.FailureTitle;

    /// <summary>The card is a group named by its title (section 6.2).</summary>
    public string AccessibleName => Title;

    /// <summary>The kind's sentence and how many calls finished; written again if the provider's names arrive later.</summary>
    [ObservableProperty]
    public partial string Body { get; set; }

    /// <summary>Whether Retry can be pressed. A usage limit no longer holds it (DQ-18).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsRetryEnabled { get; set; }

    /// <summary>Retry is drawn for a kind that can be retried.</summary>
    public bool OffersRetry => Card.CanRetry;

    /// <summary>A kind that cannot be retried offers Open Providers in Retry's place, unless the Providers page cannot fix it.</summary>
    public bool OffersProviders => !Card.CanRetry && RunSentences.CardLeadsToProviders(Card.Kind);

    /// <summary>Open the agent, between Retry and Stop the thread: a reply that missed its declared fields twice (AgentsSheet, DQ-86).</summary>
    public bool OffersAgent { get; }

    /// <summary>The buttons the card draws, in order. Switch provider is never one of them: there is one adapter.</summary>
    public IReadOnlyList<string> ButtonLabels => OffersRetry ? [RunSentences.Retry, .. OffersAgent ? [RunSentences.OpenTheAgent] : Array.Empty<string>(), RunSentences.StopTheThread]
        : OffersProviders ? [RunSentences.OpenProviders, RunSentences.StopTheThread]
        : [RunSentences.StopTheThread];

    public IRelayCommand OpenAgentCommand { get; }

    public IAsyncRelayCommand RetryCommand { get; }

    public IAsyncRelayCommand StopCommand { get; }

    public IRelayCommand OpenProvidersCommand { get; }
}
