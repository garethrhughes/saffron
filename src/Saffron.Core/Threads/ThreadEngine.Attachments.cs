using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>Terminal lines sent with a message, a Retry or One more round (feature 0044, AC-14 and AC-16); <see cref="UserWords"/> says what the agent is given of them.</summary>
internal sealed partial class ThreadEngine
{
    public Task<SendBlock> SendAsync(ThreadId thread, string text, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(text);
        UserWords words = Taken(text, attachments);
        return words.IsEmpty ? throw new ArgumentException("A message needs words or an attachment.", nameof(text)) : SendAsync(thread, words, cancellationToken);
    }

    public Task<SendBlock> RetryAsync(ThreadId thread, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken) =>
        RetryAsync(thread, Taken(note, attachments), cancellationToken);

    public Task<SendBlock> AnswerRoundsAsync(
        ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken)
    {
        UserWords words = Taken(note, attachments);
        return words.AttachmentCount > 0 && answer != RoundsAnswer.OneMoreRound
            ? throw new ArgumentException("Only one more round takes attachments.", nameof(attachments))
            : AnswerRoundsAsync(thread, requestSeq, answer, words, cancellationToken);
    }

    public async Task<IReadOnlyList<string>?> ReadAttachmentAsync(ThreadId thread, long messageSeq, int index, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return null;
        }

        // A message is shown as it is sent, which is a moment before it is committed.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> found = await store.ReadEventsAsync(entry.Id, messageSeq + 1, 1, [EventKinds.Message], cancellationToken).ConfigureAwait(false);
        return found is [StoredEvent stored] && stored.Seq == messageSeq && ReadPayload(stored.PayloadJson, EventJson.Default.MessagePayload) is { Role: MessageRoles.User } message
            ? message.Said().LinesOf(index)
            : null;
    }

    private static bool IsAsDrawn(string text) => CommandRules.ForDisplay(text) == text;

    private Task<SendBlock> SendAsync(ThreadId thread, UserWords words, CancellationToken cancellationToken)
    {
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null ? Task.FromResult(SendBlock.None) : Task.Run(() => SendCoreAsync(entry, words, cancellationToken), cancellationToken);
    }

    private Task<SendBlock> RetryAsync(ThreadId thread, UserWords note, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null ? Task.FromResult(SendBlock.None) : Task.Run(() => RetryCoreAsync(entry, note, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// What a message takes; more than its limits is refused and never cut (AC-14), and so is text that isn't as Saffron draws it: a character that shows as nothing, or
    /// moves others, would be sent and not seen. The exception names no text.
    /// </summary>
    private static UserWords Taken(string? words, IReadOnlyList<MessageAttachment> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        AttachmentRefusal refusal = MessageAttachments.Check(attachments);
        return refusal != AttachmentRefusal.None ? throw new ArgumentException($"A message can't take these attachments: {refusal}.", nameof(attachments))
            : !attachments.All(attachment => IsAsDrawn(attachment.Command) && IsAsDrawn(attachment.Text)) ? throw new ArgumentException("An attachment holds characters that aren't shown as they are.", nameof(attachments))
            : attachments.Any(attachment => attachment.Source == AttachmentSource.Shell && attachment.Command.Length > 0) ? throw new ArgumentException("Lines from a shell name no command.", nameof(attachments))
            : new UserWords(words, attachments);
    }
}
