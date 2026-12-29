using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Engine.Testing;

/// <summary>A notification as the engine asked for it.</summary>
public sealed record SentNotification(ThreadId Thread, string Id, NotificationKind Kind, string? Title);

/// <summary>
/// Keeps every notification asked for and withdrawn (feature 0003, section 8.3; feature 0037, AC-14). <see cref="Showing"/> is what
/// is still up: a thread has one place on the desktop, by the same rule as the real notifier (<see cref="NotificationSlots"/>).
/// Nothing here reaches a desktop.
/// </summary>
public sealed class RecordingNotifier : IUserNotifier
{
    private readonly Lock _gate = new();
    private readonly List<SentNotification> _sent = [];
    private readonly List<SentNotification> _showing = [];
    private readonly List<string> _withdrawn = [];
    private readonly List<(SentNotification Notification, bool Shown)> _reminders = [];
    private NotificationSlots _slots = new();
    private readonly List<(int Count, TaskCompletionSource Done)> _waiting = [];

    /// <summary>Called as a notification is about to be sent, before it is: a test's hook into that moment.</summary>
    public Action<ThreadId, string>? BeforeSend { get; set; }

    /// <summary>Called once a notification is withdrawn.</summary>
    public Action<string>? OnWithdraw { get; set; }

    /// <summary>The window has the focus, so a notification is skipped and only a reminder is shown.</summary>
    public bool Focused { get; set; }

    /// <summary>Every reminder asked for, with whether it was shown.</summary>
    public IReadOnlyList<(SentNotification Notification, bool Shown)> Reminders
    {
        get
        {
            lock (_gate)
            {
                return [.. _reminders];
            }
        }
    }

    /// <summary>Called as a reminder is asked for, before it is.</summary>
    public Action? BeforeRemind { get; set; }

    /// <summary>Called once it is known whether the reminder is shown, before the engine is told.</summary>
    public Action? AfterRemind { get; set; }

    public bool Remind(ThreadId thread, string notificationId, string? title)
    {
        BeforeRemind?.Invoke();
        bool reminded = RemindNow(thread, notificationId, title);
        AfterRemind?.Invoke();
        return reminded;
    }

    private bool RemindNow(ThreadId thread, string notificationId, string? title)
    {
        lock (_gate)
        {
            SentNotification notification = new(thread, notificationId, NotificationKind.NeedsYou, title);
            bool isUp = _slots.IsUp(thread);
            bool shown = !isUp && _slots.TryPut(thread, notificationId, NotificationKind.NeedsYou);
            _reminders.Add((notification, shown));
            if (shown)
            {
                _showing.Add(notification);
            }

            return shown;
        }
    }

    /// <summary>Every notification asked for, shown or not.</summary>
    public IReadOnlyList<SentNotification> Sent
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

    /// <summary>What is up, at most one a thread.</summary>
    public IReadOnlyList<SentNotification> Showing
    {
        get
        {
            lock (_gate)
            {
                return [.. _showing];
            }
        }
    }

    /// <summary>What is still up saying that a thread needs the user.</summary>
    public IReadOnlyList<SentNotification> Asking => [.. Showing.Where(notification => notification.Kind == NotificationKind.NeedsYou)];

    public void Send(ThreadId thread, string notificationId, NotificationKind kind, string? title)
    {
        BeforeSend?.Invoke(thread, notificationId);
        lock (_gate)
        {
            SentNotification notification = new(thread, notificationId, kind, title);
            _sent.Add(notification);
            if (Focused)
            {
                _slots.Skip(thread, notificationId);
            }
            else if (_slots.TryPut(thread, notificationId, kind))
            {
                _showing.RemoveAll(up => up.Thread == thread);
                _showing.Add(notification);
            }

            foreach ((int Count, TaskCompletionSource Done) waiter in _waiting.Where(pending => pending.Count <= _sent.Count))
            {
                waiter.Done.TrySetResult();
            }

            _waiting.RemoveAll(waiter => waiter.Count <= _sent.Count);
        }
    }

    /// <summary>
    /// Completes once <paramref name="count"/> notifications have been sent (ADR 0056: a definite signal). A question's
    /// notification goes out just after its card is shown, so a test that has seen the card waits on this before it
    /// reads <see cref="Showing"/>.
    /// </summary>
    public async Task SentAsync(int count, CancellationToken cancellationToken)
    {
        Task sent;
        lock (_gate)
        {
            if (_sent.Count >= count)
            {
                return;
            }

            TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Add((count, done));
            sent = done.Task;
        }

        TimeSpan limit = Patience.Limit;
        try
        {
            await sent.WaitAsync(limit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw Patience.RanOut($"{count} notification(s) sent", limit);
        }
    }

    public void Withdraw(ThreadId thread, string notificationId)
    {
        lock (_gate)
        {
            _withdrawn.Add(notificationId);
            if (_slots.Take(thread, notificationId) is not null)
            {
                _showing.RemoveAll(up => up.Thread == thread);
            }
        }

        OnWithdraw?.Invoke(notificationId);
    }

    /// <summary>Called as the app closes the notifier, before anything is taken down.</summary>
    public Action? OnClose { get; set; }

    /// <summary>The app closed: nothing is up, and the next run of it begins with no slots of its own.</summary>
    public void Close()
    {
        OnClose?.Invoke();
        lock (_gate)
        {
            _showing.Clear();
            _slots = new NotificationSlots();
        }
    }
}
