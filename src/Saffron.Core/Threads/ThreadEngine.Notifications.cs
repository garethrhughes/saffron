using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// The system notifications (feature 0037, AC-14; ADR 0077 points 13, 15 and 16). A thread has at most one, held in
/// <see cref="ThreadEntry.Notification"/>. It is reserved under the thread's lock where the state changes, and sent outside the
/// lock once the store holds that state; whoever answers, runs, opens, stops or deletes the thread takes it and withdraws it.
/// </summary>
internal sealed partial class ThreadEngine : IUserPresence
{
    private long _notifications;

    /// <summary>The switch in Settings (ADR 0077 point 16), read before each notification.</summary>
    private bool NotificationsOn => SavedRunSettings.NotificationsOn;

    /// <summary>What a thread's new state owes the user, reserved under its lock.</summary>
    /// <param name="Id">The notification to send, or null when the state sends none.</param>
    /// <param name="Replaces">The thread's notification until now, which the new state makes out of date; null when it had none.</param>
    /// <param name="Wait">The wait for the user that began with it; null when the state asks nothing of them.</param>
    /// <param name="ReplacesWait">The wait it took the place of.</param>
    private readonly record struct OwedNotification(string? Id, NotificationKind Kind, string? Replaces, UserWait? Wait = null, UserWait? ReplacesWait = null);

    /// <summary>
    /// Reserves the notification for the state the thread was just given, and gives up the one it had. Under the thread's lock,
    /// once a change. Only a thread that needs the user, finished or failed notifies, or one that Saffron itself stopped (DQ-438;
    /// ADR 0077 point 13 as amended): one the user stopped says so by <see cref="ThreadEntry.StoppedByUser"/>, set before this is
    /// asked, and one paused by its reason. Never one being deleted, nor one the app's quit is ending.
    /// </summary>
    private OwedNotification OweNotification(ThreadEntry entry)
    {
        UserWait? before = entry.Wait;
        string? replaces = TakeNotification(entry);
        NotificationKind? kind = KindOf(entry);
        if (kind is null || entry.Deleted || !lifecycle.IsReady)
        {
            return new OwedNotification(Id: null, default, replaces, ReplacesWait: before);
        }

        entry.Notification = NotificationSlots.IdOf(Interlocked.Increment(ref _notifications));
        return new OwedNotification(entry.Notification, kind.Value, replaces, kind == NotificationKind.NeedsYou ? BeginWait(entry) : null, before);
    }

    /// <summary>What the thread's state tells the user; null when it tells nothing. Under its lock.</summary>
    private static NotificationKind? KindOf(ThreadEntry entry) => entry.State switch
    {
        ThreadState.NeedsYou => NotificationKind.NeedsYou,
        ThreadState.Stopped when entry is { Reason: ThreadStateReason.None, StoppedByUser: false } => NotificationKind.NeedsYou,
        ThreadState.Done => NotificationKind.Finished,
        ThreadState.Failed => NotificationKind.Failed,
        _ => null,
    };

    /// <summary>
    /// Sends what <see cref="OweNotification"/> reserved, once the store holds the state, and withdraws what it replaces. Sent
    /// outside the lock: an answer, a deletion or a later notification can overtake it, and the notifier, which knows their order
    /// by their ids, then does not show it (infosec N-2 of slice 4b's streams A and B; issue #46). Never fails its caller.
    /// </summary>
    private async Task NotifyAsync(ThreadEntry entry, OwedNotification owed)
    {
        ThreadId thread = new(entry.Id);
#pragma warning disable CA1031 // A notification is an extra: whatever goes wrong with one, the thread's own work goes on.
        try
        {
            if (owed.Id is string id)
            {
                if (Signals.BeforeNotification is Func<Task> before)
                {
                    await before().ConfigureAwait(false);
                }

                if (NotificationsOn && IsStillOwed(entry, id, out string? title))
                {
                    notifier.Send(thread, id, owed.Kind, title);
                }
            }
        }
        catch (Exception failure)
        {
            NotificationNotSent(logger, failure.GetType().Name);
        }
#pragma warning restore CA1031

        Withdraw(entry, owed.Replaces);
        Signals.NotificationSettled?.Invoke();
    }

    /// <summary>The state was never stored: its notification is not sent, and what it replaced goes, as what it was about is over.</summary>
    private void DropNotification(ThreadEntry entry, OwedNotification owed)
    {
        using (entry.Enter())
        {
            if (owed.Id is not null && entry.Notification == owed.Id)
            {
                entry.Notification = null;
            }

            if (owed.Wait is not null && entry.Wait == owed.Wait)
            {
                _ = EndWait(entry);
            }
        }

        Withdraw(entry, owed.Replaces);
        Signals.NotificationSettled?.Invoke();
    }

    /// <summary>
    /// A command's request was never stored, and is off the thread. While another request still waits, what this one replaced stays the
    /// thread's own; what is returned is left for <see cref="DropNotification"/>. Under the thread's lock.
    /// </summary>
    private static OwedNotification PutBackNotification(ThreadEntry entry, OwedNotification owed)
    {
        if (entry.Pending.Count > 0 && owed.Wait is not null && entry.Wait == owed.Wait)
        {
            TakeUpWait(entry, owed.ReplacesWait);
        }

        if (entry.Pending.Count == 0 && owed.Wait is not null && entry.Wait == owed.Wait)
        {
            // Here, not only as it is dropped: the state has changed in this hold, and the reminder looks at the wait alone.
            _ = EndWait(entry);
        }

        if (owed.Replaces is null || entry.Notification != owed.Id || entry.Pending.Count == 0)
        {
            return owed;
        }

        entry.Notification = owed.Replaces;
        return default;
    }

    /// <summary>The thread's short title; null while it has only its first line, which is task text (PIA 0006). Under its lock.</summary>
    private static string? TitleToShow(ThreadEntry entry) => entry.TitleSource == ThreadTitleSource.Named && !string.IsNullOrWhiteSpace(entry.Title) ? entry.Title : null;

    private bool IsStillOwed(ThreadEntry entry, string id, out string? title)
    {
        using (entry.Enter())
        {
            title = TitleToShow(entry);
            return entry.Notification == id && lifecycle.IsReady;
        }
    }

    /// <summary>The thread's notification, no longer its own, and with it the wait for a reminder: the caller withdraws it outside the lock. Under the thread's lock.</summary>
    private static string? TakeNotification(ThreadEntry entry)
    {
        string? taken = entry.Notification;
        entry.Notification = null;
        _ = EndWait(entry);
        return taken;
    }

    /// <summary>The same, once none of the thread's commands waits for the user any more. Under the thread's lock.</summary>
    private static string? TakeNotificationIfNoneWait(ThreadEntry entry) => entry.Pending.Count == 0 ? TakeNotification(entry) : null;

    private void Withdraw(ThreadEntry entry, string? notificationId)
    {
        if (notificationId is not null)
        {
            notifier.Withdraw(new ThreadId(entry.Id), notificationId);
        }
    }

    /// <summary>The user opened the thread: its notification has done its work. What it waits for has no answer yet, so its two minutes begin again.</summary>
    public void OnOpened(ThreadId thread)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return;
        }

        string? opened;
        using (entry.Enter())
        {
            opened = entry.Notification;
            entry.Notification = null;
            if (entry.Wait is { ReminderId: null } wait)
            {
                WaitAgain(wait);
            }
        }

        Withdraw(entry, opened);
    }

    /// <summary>
    /// Takes down every thread's notification: the user turned them off (ADR 0077 point 16). The switch is off already, so one on its
    /// way is not sent, or, past its look at the switch, comes after its withdrawal and is not shown.
    /// </summary>
    private void WithdrawNotifications()
    {
        foreach (ThreadEntry entry in catalog.All())
        {
            string? taken;
            using (entry.Enter())
            {
                taken = TakeNotification(entry);
            }

            Withdraw(entry, taken);
        }
    }

    /// <summary>The app is closing; called once no notification is owed any more. A notifier that fails never keeps it open.</summary>
    public void CloseNotifications()
    {
#pragma warning disable CA1031 // As for one that cannot be sent: the threads are still to be paused and the store flushed.
        try
        {
            notifier.Close();
        }
        catch (Exception failure)
        {
            NotificationNotSent(logger, failure.GetType().Name);
        }
#pragma warning restore CA1031
    }

    // The exception's type only: its message could name a path.
    [LoggerMessage(EventId = 1298, Level = LogLevel.Warning, Message = "A notification was not sent: {Failure}")]
    private static partial void NotificationNotSent(ILogger logger, string failure);
}
