using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>Terminal lines on the composer (feature 0044, AC-14; WsTerminal): "npm test -- providers", "3 lines from the terminal" and a ×.</summary>
public sealed class AttachmentChip(MessageAttachment attachment, IRelayCommand remove)
{
    public string Command { get; } = TerminalSentences.Label(attachment.Command);

    public string Lines { get; } = TerminalSentences.LinesFromTerminal(attachment.LineCount);

    public string AccessibleName { get; } = TerminalSentences.AttachmentName(attachment.Command, attachment.LineCount);

    public string RemoveName { get; } = TerminalSentences.RemoveAttachment(attachment.Command, attachment.LineCount);

    /// <summary>The command on its tooltip, whole when it is short.</summary>
    public string Tooltip { get; } = TerminalSentences.Tooltip(attachment.Command);

    public IRelayCommand RemoveCommand { get; } = remove;
}

/// <summary>An attachment of a message that was sent (AC-16, AC-17): a press opens its text, read then; a damaged one says so and doesn't open.</summary>
public sealed class SentAttachmentChip(SentAttachment attachment, int index, Action<int, SentAttachment> open)
{
    public bool IsReadable { get; } = attachment.IsReadable;

    public string Command { get; } = attachment.IsReadable ? TerminalSentences.Label(attachment.Command) : string.Empty;

    public string Lines { get; } = attachment.IsReadable ? TerminalSentences.LinesFromTerminal(attachment.LineCount) : TerminalSentences.UnreadableAttachment;

    public string AccessibleName { get; } = attachment.IsReadable ? TerminalSentences.AttachmentName(attachment.Command, attachment.LineCount) : TerminalSentences.UnreadableAttachment;

    public string Tooltip { get; } = TerminalSentences.Tooltip(attachment.Command);

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(index, attachment), () => attachment.IsReadable);
}
