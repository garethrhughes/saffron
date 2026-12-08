using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Engine.Testing;

/// <summary>
/// Keeps every notification sent and withdrawn (feature 0003, section 8.3). <see cref="Showing"/> is what is still up: as
/// on the desktop, withdrawing a notification before it is sent takes nothing away (infosec N-2 of streams A and B).
/// </summary>
public sealed class RecordingNotifier : IUserNotifier
{
    private readonly Lock _gate = new();
    private readonly List<(ThreadId Thread, string Id)> _sent = [];
    private readonly List<(ThreadId Thread, string Id)> _showing = [];
    private readonly List<string> _withdrawn = [];

    /// <summary>Called as a notification is about to be sent, before it is: a test's hook into that moment.</summary>
    public Action<ThreadId, string>? BeforeSend { get; set; }

    /// <summary>Called as a notification is withdrawn.</summary>
    public Action<string>? OnWithdraw { get; set; }

    public IReadOnlyList<(ThreadId Thread, string Id)> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public IReadOnlyList<string> Withdrawn
    {
        get
        {
            lock (_gate)
            {
                return [.. _withdrawn];
            }
        }
    }

    /// <summary>Notifications sent and not withdrawn.</summary>
    public IReadOnlyList<(ThreadId Thread, string Id)> Showing
    {
        get
        {
            lock (_gate)
            {
                return [.. _showing];
            }
        }
    }

    public void NeedsYou(ThreadId thread, string notificationId)
    {
        BeforeSend?.Invoke(thread, notificationId);
        lock (_gate)
        {
            _sent.Add((thread, notificationId));
            _showing.Add((thread, notificationId));
        }
    }

    public void Withdraw(string notificationId)
    {
        lock (_gate)
        {
            _withdrawn.Add(notificationId);
            _showing.RemoveAll(sent => sent.Id == notificationId);
        }

        OnWithdraw?.Invoke(notificationId);
    }
}
