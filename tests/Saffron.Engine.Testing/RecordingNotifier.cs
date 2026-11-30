using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Engine.Testing;

/// <summary>Keeps every notification sent and withdrawn (feature 0003, section 8.3). <see cref="Showing"/> is what is still up.</summary>
public sealed class RecordingNotifier : IUserNotifier
{
    private readonly Lock _gate = new();
    private readonly List<(ThreadId Thread, string Id)> _sent = [];
    private readonly List<string> _withdrawn = [];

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
                return [.. _sent.Where(sent => !_withdrawn.Contains(sent.Id))];
            }
        }
    }

    public void NeedsYou(ThreadId thread, string notificationId)
    {
        lock (_gate)
        {
            _sent.Add((thread, notificationId));
        }
    }

    public void Withdraw(string notificationId)
    {
        lock (_gate)
        {
            _withdrawn.Add(notificationId);
        }
    }
}
