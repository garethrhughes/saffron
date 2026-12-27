namespace Saffron.Contracts.Threads;

/// <summary>Where a message's attached lines were selected (feature 0045, AC-18).</summary>
public enum AttachmentSource
{
    /// <summary>The output of a command an agent or a step ran.</summary>
    Command,

    /// <summary>The user's own shell: no command is named.</summary>
    Shell,
}

/// <summary>Lines of a command's output, or of the user's own shell, the user selected, to go with their next message (feature 0044, AC-14 and AC-16).</summary>
/// <param name="Command">The command that printed them, as <see cref="CommandRun.Text"/> gives it; empty for <see cref="AttachmentSource.Shell"/>.</param>
/// <param name="Text">The lines exactly as they were drawn, joined by <c>\n</c>, with none after the last.</param>
public sealed record MessageAttachment(string Command, string Text)
{
    public AttachmentSource Source { get; init; }

    /// <summary>What the message box calls the place its lines are from: "Selected in Shell 1". It is for the user before they send, so it isn't sent or kept.</summary>
    public string? ShownAs { get; init; }

    public int LineCount => Text.AsSpan().Count('\n') + 1;

    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(MessageAttachment);
}

/// <summary>Why a message can't take its attachments; the UI writes the words.</summary>
public enum AttachmentRefusal
{
    None,

    /// <summary>More than <see cref="MessageAttachments.Most"/>.</summary>
    TooMany,

    /// <summary>More than <see cref="MessageAttachments.MostCharacters"/> together.</summary>
    TooLong,
}

/// <summary>A message's limits for attachments (feature 0044, AC-14), asked by the UI before it adds one and held again by the engine.</summary>
public static class MessageAttachments
{
    public const int Most = 5;

    /// <summary>64 Ki, of all the attachments' texts and commands together.</summary>
    public const int MostCharacters = 64 * 1024;

    /// <summary>Whether one message can take all of <paramref name="attachments"/>; nothing is ever cut to fit.</summary>
    public static AttachmentRefusal Check(IReadOnlyList<MessageAttachment> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        return attachments.Count > Most ? AttachmentRefusal.TooMany
            : attachments.Sum(attachment => (long)attachment.Command.Length + attachment.Text.Length) > MostCharacters ? AttachmentRefusal.TooLong
            : AttachmentRefusal.None;
    }
}

/// <summary>An attachment of a message that was sent, for its chip; its text is read only when it is opened (<see cref="IThreadService.ReadAttachmentAsync"/>).</summary>
/// <param name="Command">As <see cref="MessageAttachment.Command"/>; empty too when it can't be read.</param>
/// <param name="IsReadable">False when what was kept of it is damaged (AC-17): the chip says it can't be read and doesn't open.</param>
public sealed record SentAttachment(string Command, int LineCount, bool IsReadable = true)
{
    /// <summary>As <see cref="MessageAttachment.Source"/>; not known, and <see cref="AttachmentSource.Command"/>, when it can't be read.</summary>
    public AttachmentSource Source { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => nameof(SentAttachment);
}
