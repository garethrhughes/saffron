using Saffron.Contracts.Threads;

namespace Saffron.Core.Notifications;

/// <summary>Why a thread notifies the user (feature 0037, ADR 0077 point 13). A thread that stopped or waits in the queue sends none.</summary>
public enum NotificationKind { NeedsYou, Finished, Failed }

/// <summary>
/// The system notification for a thread that needs the user, finished or failed (feature 0003, section 6.5; feature 0037,
/// AC-14). It carries the thread's short title and one fixed sentence for its kind, never a reason, a step, a command or
/// task text, and is shown only while the window does not have focus. A thread has at most one. Platforms without one do
/// nothing.
/// </summary>
public interface IUserNotifier
{
    /// <summary>
    /// Shows the notification in place of the thread's earlier one; clicking it opens <paramref name="thread"/>.
    /// <paramref name="notificationId"/> names it for <see cref="Withdraw"/>.
    /// </summary>
    /// <param name="title">The title the small model gave the thread, or null for one that has none: its first-line title is task text and is never passed.</param>
    void Send(ThreadId thread, string notificationId, NotificationKind kind, string? title);

    /// <summary>
    /// Removes the thread's notification once it is answered, runs again, is opened or is deleted. Harmless when it is gone,
    /// or when a later one of the thread's has taken its place.
    /// </summary>
    void Withdraw(ThreadId thread, string notificationId);
}
