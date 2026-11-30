using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// The approval card (WsApproval lines 94 to 103; feature 0003, section 6.2): the last row of the transcript while a
/// call waits for the user. Not an item, like the failure card (D-18): it has no sequence number of its own and always
/// sorts last. It takes one answer: once a button is pressed, or Send denies from the composer, every button is
/// disabled until the engine moves the card to the next request or removes it.
/// </summary>
public sealed partial class ApprovalCardRow : TranscriptRow
{
    private readonly Func<ApprovalCardRow, ApprovalAnswer, Task> _answer;

    /// <param name="answer">What a button does: the thread reads the composer for a Deny's note and calls the engine.</param>
    public ApprovalCardRow(ApprovalCard card, Func<ApprovalCardRow, ApprovalAnswer, Task> answer)
        : base(long.MaxValue)
    {
        Card = card;
        _answer = answer;
        AllowOnceCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowOnce), () => IsPending);
        AlwaysAllowCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AlwaysAllow), () => IsPending && OffersAlwaysAllow);
        DenyCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.Deny), () => IsPending);
        IsPending = true;
    }

    public ApprovalCard Card { get; }

    public string Title { get; } = RunSentences.ApprovalTitle;

    /// <summary>The card is a group named by its title (section 6.3).</summary>
    public string AccessibleName => Title;

    /// <summary>The command exactly as it will run; Core has already escaped control and bidirectional characters.</summary>
    public string Command => Card.Input;

    public string CommandName => RunSentences.CommandName(Card.Input);

    public string Body => RunSentences.ApprovalBody(Card.Reason, Card.RuleSentence);

    /// <summary>Always allow is drawn for a prefix or an exact rule, never for a command no rule can safely cover (section 4.3).</summary>
    public bool OffersAlwaysAllow => Card.Offer != ApprovalOfferKind.None;

    /// <summary>Always allow's words for a prefix rule, drawn in Geist Mono; null for an exact rule or none.</summary>
    public string? AlwaysAllowWords => Card.Offer == ApprovalOfferKind.Prefix && !string.IsNullOrWhiteSpace(Card.OfferLabel) ? Card.OfferLabel : null;

    public string AlwaysAllowLead => AlwaysAllowWords is null ? RunSentences.AlwaysAllowExact : RunSentences.AlwaysAllowLead;

    public string AlwaysAllowTrail => AlwaysAllowWords is null ? string.Empty : RunSentences.AlwaysAllowTrail;

    /// <summary>The Always allow button's name, as drawn.</summary>
    public string AlwaysAllowLabel => AlwaysAllowLead + AlwaysAllowWords + AlwaysAllowTrail;

    /// <summary>The buttons the card draws, in order.</summary>
    public IReadOnlyList<string> ButtonLabels => OffersAlwaysAllow
        ? [RunSentences.AllowOnce, AlwaysAllowLabel, RunSentences.Deny]
        : [RunSentences.AllowOnce, RunSentences.Deny];

    public string MoreWaitingText => RunSentences.MoreWaiting(Card.MoreWaiting);

    public bool HasMoreWaiting => Card.MoreWaiting > 0;

    public string PausedText { get; } = RunSentences.AgentPaused;

    /// <summary>True until one answer has been sent for this request.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AllowOnceCommand), nameof(AlwaysAllowCommand), nameof(DenyCommand))]
    public partial bool IsPending { get; private set; }

    public IAsyncRelayCommand AllowOnceCommand { get; }

    public IAsyncRelayCommand AlwaysAllowCommand { get; }

    public IAsyncRelayCommand DenyCommand { get; }

    /// <summary>Takes the card's one answer. Returns false, and changes nothing, when an answer was already sent.</summary>
    public bool TryTakeAnswer()
    {
        if (!IsPending)
        {
            return false;
        }

        IsPending = false;
        return true;
    }

    private Task PressAsync(ApprovalAnswer answer) => TryTakeAnswer() ? _answer(this, answer) : Task.CompletedTask;
}
