using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Core.Threads;

/// <summary>
/// The one reminder of a thread that waits for the user (feature 0049, AC-6 and AC-7; ADR 0088 point 2). The first notification isn't sent
/// while the window has the focus, so a thread that is open in front of nobody would say nothing. Two minutes after the request, or after
/// the last press in the window, the thread is looked at again under its lock, and the reminder is sent whether the window has the focus or
/// not. It has an id of its own, the latest: so an answer that overtakes it, which withdraws that id, means that it is never shown.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>How long a thread waits for the user, with no press in the window, before the reminder.</summary>
    private static readonly TimeSpan ReminderAfter = TimeSpan.FromMinutes(2);

    /// <summary>When the user last pressed anything in the window, as the clock's timestamp. Held here only: never stored, never logged.</summary>
    private long _lastPress = long.MinValue;

    /// <summary>One request's wait for the user. What it says is under the thread's lock; its timer only asks for a look.</summary>
    internal sealed class UserWait : IDisposable
    {
        private readonly ITimer _timer;

        public UserWait(TimeProvider time, Action<UserWait> look)
        {
            Since = time.GetTimestamp();
            _timer = time.CreateTimer(_ => look(this), state: null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        /// <summary>When the wait began, or the user last opened the thread.</summary>
        public long Since { get; set; }

        /// <summary>The reminder's notification; null until one was sent. One is all a request gets.</summary>
        public string? ReminderId { get; set; }

        public void LookIn(TimeSpan wait) => _timer.Change(wait, Timeout.InfiniteTimeSpan);

        /// <summary>Nothing looks any more, unless the wait is taken up again: a change the store refused puts it back.</summary>
        public void Rest() => _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public void Dispose() => _timer.Dispose();
    }

    public void Acted() => Volatile.Write(ref _lastPress, time.GetTimestamp());

    public void Saw(ThreadId thread)
    {
        // Asked at each press: the thread's lock is taken, off the caller's thread, only when a reminder of it may be up.
        if (catalog.Find(thread) is ThreadEntry entry && entry.Wait?.ReminderId is not null)
        {
            TakeDownSeenReminder(entry);
        }
    }

    private void TakeDownSeenReminder(ThreadEntry entry)
    {
        string? seen = null;
        using (entry.Enter())
        {
            if (entry.Wait?.ReminderId is string reminder && entry.Notification == reminder)
            {
                seen = reminder;
                entry.Notification = null;
            }
        }

        Withdraw(entry, seen);
    }

    /// <summary>The thread begins to wait for the user. Under its lock.</summary>
    private UserWait BeginWait(ThreadEntry entry)
    {
        UserWait wait = new(time, due => LookAtWait(entry, due));
        entry.Wait = wait;
        wait.LookIn(ReminderAfter);
        return wait;
    }

    /// <summary>The user opened the thread and gave no answer: its two minutes begin again. Under its lock.</summary>
    private void WaitAgain(UserWait wait)
    {
        wait.Since = time.GetTimestamp();
        wait.LookIn(ReminderAfter);
    }

    /// <summary>The thread no longer waits for what it waited for: each change of its state ends or replaces the wait in the same hold of the lock. Under its lock.</summary>
    private static UserWait? EndWait(ThreadEntry entry)
    {
        UserWait? ended = entry.Wait;
        ended?.Rest();
        entry.Wait = null;
        return ended;
    }

    /// <summary>The store refused what ended or replaced this wait: it goes on, with what is left of its two minutes. Under the thread's lock.</summary>
    private static void TakeUpWait(ThreadEntry entry, UserWait? wait)
    {
        if (entry.Wait != wait)
        {
            entry.Wait?.Rest();
            entry.Wait = wait;
        }

        // The look itself says how long is left.
        wait?.LookIn(TimeSpan.Zero);
    }

    /// <summary>The timer's callback, so it never throws: is the thread due its reminder, or when is it?</summary>
    private void LookAtWait(ThreadEntry entry, UserWait wait)
    {
#pragma warning disable CA1031 // As for the first notification: a reminder is an extra, and nothing of the thread's hangs on it.
        try
        {
            Signals.BeforeReminder?.Invoke();
            if (Reminder(entry, wait) is not (string id, var title) || notifier.Remind(new ThreadId(entry.Id), id, title))
            {
                return;
            }

            // It was not shown. With one of the thread's up the wait goes on once the user opens the thread, which takes that one down; opened
            // since the look at it, it goes on from here, as the opening found a reminder on its way and left the wait alone.
            using (entry.Enter())
            {
                wait.ReminderId = null;
                if (entry.Wait == wait && entry.Notification != id)
                {
                    WaitAgain(wait);
                }
            }
        }
        catch (Exception failure)
        {
            NotificationNotSent(logger, failure.GetType().Name);
        }
#pragma warning restore CA1031
    }

    /// <summary>
    /// The reminder to send now, or null. Everything it hangs on is read again here, under the thread's lock. A deleted thread can have a wait: an answer the
    /// store refused after the deletion puts it back.
    /// </summary>
    private (string Id, string? Title)? Reminder(ThreadEntry entry, UserWait wait)
    {
        using (entry.Enter())
        {
            if (entry.Wait != wait || wait.ReminderId is not null || entry.Deleted || !lifecycle.IsReady)
            {
                return null;
            }

            TimeSpan left = ReminderAfter - time.GetElapsedTime(Math.Max(wait.Since, Volatile.Read(ref _lastPress)));
            if (left > TimeSpan.Zero)
            {
                wait.LookIn(left);
                return null;
            }

            if (!NotificationsOn)
            {
                return null;
            }

            wait.ReminderId = entry.Notification = NotificationSlots.IdOf(Interlocked.Increment(ref _notifications));
            return (wait.ReminderId, TitleToShow(entry));
        }
    }
}
