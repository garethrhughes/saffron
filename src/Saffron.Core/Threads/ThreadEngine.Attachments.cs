using Saffron.Contracts.Threads;

namespace Saffron.Core.Threads;

/// <summary>
/// Terminal lines sent with a message (feature 0044, AC-14 and AC-16). Not built yet: only the contract is here, and a message with an attachment
/// is refused loudly, never sent without it.
/// </summary>
internal sealed partial class ThreadEngine
{
    public Task<SendBlock> SendAsync(ThreadId thread, string text, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken) =>
        HasNone(attachments) ? SendAsync(thread, text, cancellationToken) : throw NotBuilt();

    public Task<SendBlock> RetryAsync(ThreadId thread, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken) =>
        HasNone(attachments) ? RetryAsync(thread, note, cancellationToken) : throw NotBuilt();

    public Task<SendBlock> AnswerRoundsAsync(
        ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken) =>
        HasNone(attachments) ? AnswerRoundsAsync(thread, requestSeq, answer, note, cancellationToken) : throw NotBuilt();

    public Task<IReadOnlyList<string>?> ReadAttachmentAsync(ThreadId thread, long messageSeq, int index, CancellationToken cancellationToken)
    {
        // No message has one until they can be sent.
        lifecycle.EnsureReady();
        return Task.FromResult<IReadOnlyList<string>?>(null);
    }

    private static bool HasNone(IReadOnlyList<MessageAttachment> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        return attachments.Count == 0;
    }

    private static NotSupportedException NotBuilt() => new("The engine can't send attachments yet.");
}
