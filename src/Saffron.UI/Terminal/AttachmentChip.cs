using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>Terminal lines on the composer (feature 0044, AC-14; WsTerminal): "npm test -- providers", "3 lines from the terminal" and a ×. Lines of the
/// user's own shell (feature 0045, AC-18) say "3 lines from your shell", and a press on them opens their exact text.</summary>
public sealed class AttachmentChip(MessageAttachment attachment, IRelayCommand remove, Action<MessageAttachment>? open = null)
{
    public bool IsFromShell { get; } = attachment.Source == AttachmentSource.Shell;

    /// <summary>For a shell's lines alone: nothing else says what is in them.</summary>
    public IRelayCommand? OpenCommand { get; } = attachment.Source == AttachmentSource.Shell && open is not null ? new RelayCommand(() => open(attachment)) : null;

    /// <summary>The command, or which shell the lines were selected in.</summary>
    public string Command { get; } = attachment.ShownAs ?? TerminalSentences.Label(attachment.Command);

    public string Lines { get; } = TerminalSentences.LinesFrom(attachment.Source, attachment.LineCount);

    public string AccessibleName => IsFromShell && Command.Length > 0 ? $"{Command}, {Lines}" : TerminalSentences.AttachmentName(attachment.Command, attachment.LineCount, attachment.Source);

    public string RemoveName => $"Remove {AccessibleName}";

    /// <summary>The command on its tooltip, whole when it is short.</summary>
    public string Tooltip { get; } = TerminalSentences.Tooltip(attachment.Command);

    public IRelayCommand RemoveCommand { get; } = remove;
}

/// <summary>An attachment of a message that was sent (AC-16, AC-17): a press opens its text, read then; a damaged one says so and doesn't open.</summary>
public sealed class SentAttachmentChip(SentAttachment attachment, int index, Action<int, SentAttachment> open)
{
    public bool IsReadable { get; } = attachment.IsReadable;

    public string Command { get; } = attachment.IsReadable ? TerminalSentences.Label(attachment.Command) : string.Empty;

    public string Lines { get; } = attachment.IsReadable ? TerminalSentences.LinesFrom(attachment.Source, attachment.LineCount) : TerminalSentences.UnreadableAttachment;

    public string AccessibleName { get; } = attachment.IsReadable ? TerminalSentences.AttachmentName(attachment.Command, attachment.LineCount, attachment.Source) : TerminalSentences.UnreadableAttachment;

    public string Tooltip { get; } = TerminalSentences.Tooltip(attachment.Command);

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(index, attachment), () => attachment.IsReadable);
}
