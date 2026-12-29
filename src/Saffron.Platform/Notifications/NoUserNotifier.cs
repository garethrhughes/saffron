using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Platform.Notifications;

/// <summary>Windows and macOS until slice 9 (feature 0003, section 6.5): no system notification; the in-app diamond and card remain.</summary>
public sealed class NoUserNotifier : IUserNotifier
{
    public void Send(ThreadId thread, string notificationId, NotificationKind kind, string? title)
    {
    }

    public bool Remind(ThreadId thread, string notificationId, string? title) => true;

    public void Close()
    {
    }

    public void Withdraw(ThreadId thread, string notificationId)
    {
    }
}
