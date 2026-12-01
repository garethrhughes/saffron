using Saffron.Contracts.Threads;

namespace Saffron.Core.Notifications;

/// <summary>
/// The system notification for a thread that waits for the user (feature 0003, section 6.5). It carries no content:
/// "Saffron" and "An agent is waiting for you." only (O-7, DQ-40), and only while the window does not have focus.
/// Platforms without one do nothing.
/// </summary>
public interface IUserNotifier
{
    /// <summary>Sends the notification; clicking it opens <paramref name="thread"/>. <paramref name="notificationId"/> names it for <see cref="Withdraw"/>.</summary>
    void NeedsYou(ThreadId thread, string notificationId);

    /// <summary>Removes the notification once the request is answered, stopped or expired. Harmless when it is gone.</summary>
    void Withdraw(string notificationId);
}
