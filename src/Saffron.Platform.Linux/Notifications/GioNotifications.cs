using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Platform.Linux.Notifications;

/// <summary>One notification as GLib is asked to show it.</summary>
/// <param name="Action">The application action clicking it activates, with <paramref name="Target"/> as its string parameter.</param>
/// <param name="IconName">The themed icon it shows: the app's own, which the desktop entry installs under the application id (DQ-40).</param>
public sealed record GioNotification(string Id, string Title, string Body, string Action, string Target, string IconName);

/// <summary>Why the desktop can't be sent a notification (feature 0049, AC-5): the whole set, as the log says it.</summary>
public static class NotificationObstacles
{
    /// <summary>The process has no default GApplication.</summary>
    public const string NoApplication = "no_application";

    public const string NoApplicationId = "no_application_id";

    /// <summary>The default application is not registered: it is not the one that runs the window.</summary>
    public const string NotRegistered = "not_registered";

    /// <summary>The application has no connection to a session bus.</summary>
    public const string NoBus = "no_bus";
}

/// <summary>The few GApplication calls the notifier needs; <see cref="LibGio"/> on a real desktop.</summary>
public interface IGioNotificationApi
{
    /// <summary>Why no notification can reach the desktop now, one of <see cref="NotificationObstacles"/>; null when one can.</summary>
    /// <param name="applicationId">The id the application is registered with; empty when there is an obstacle.</param>
    string? WhyNot(out string applicationId);

    void Send(GioNotification notification);

    void Withdraw(string id);

    /// <summary>The app is closing: withdraws <paramref name="ids"/> at once, ahead of anything still queued, and shows nothing more.</summary>
    void Close(IReadOnlyList<string> ids);
}

/// <summary>
/// The system notification on Linux (feature 0003, section 6.5; feature 0037, AC-14): a <c>GNotification</c> sent through the
/// <c>GApplication</c> the GTK head already runs, by <c>libgio</c>, with no package. Its title is the thread's short title, or
/// "Saffron" when it has none; its body one fixed sentence for the kind; its icon the app's (DQ-40). It is sent only while the
/// window does not have focus (DQ-40): with the window in front, the pill and the card already say it. Only the one reminder of a thread that
/// still waits (feature 0049, AC-6) is sent whether it has or not. Clicking it activates
/// <c>app.open-thread</c> with the thread id; the head serves that action (<see cref="OpenThreadAction"/>). Where none can be
/// sent, the log says why once in a run (2201), as a code; the in-app diamond and card remain.
/// <para>
/// The desktop knows it by the thread's id, so a later one takes the place of an earlier, and one an earlier run of the app
/// left up can still be withdrawn.
/// </para>
/// </summary>
public sealed partial class GioNotifications : IUserNotifier
{
    /// <summary>The title of a notification for a thread with no short title.</summary>
    public const string UntitledTitle = AppIdentity.DisplayName;

    public const string OpenThreadAction = "app." + Notifications.OpenThreadAction.Name;

    private readonly Lock _gate = new();

    private readonly NotificationSlots _slots = new();
    private bool _closed;
    private int _hasSaidWhyNot;
    private readonly IGioNotificationApi _gio;
    private readonly ILogger<GioNotifications> _logger;
    private readonly Func<bool> _windowFocused;

    /// <param name="windowFocused">True while Saffron's window has focus; read from the engine's threads, so it must be safe to call from any.</param>
    public GioNotifications(ILogger<GioNotifications> logger, Func<bool> windowFocused)
        : this(new LibGio(), logger, windowFocused)
    {
    }

    public GioNotifications(IGioNotificationApi gio, ILogger<GioNotifications> logger, Func<bool>? windowFocused = null)
    {
        ArgumentNullException.ThrowIfNull(gio);
        ArgumentNullException.ThrowIfNull(logger);
        _gio = gio;
        _logger = logger;
        _windowFocused = windowFocused ?? (() => false);
    }

    public void Send(ThreadId thread, string notificationId, NotificationKind kind, string? title)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        string word = LogWord(kind);
        if (_windowFocused())
        {
            lock (_gate)
            {
                _slots.Skip(thread, notificationId);
            }

            LogChanged(_logger, "skipped_focused", word);
            return;
        }

        if (!CanNotify(out string applicationId))
        {
            return;
        }

        lock (_gate)
        {
            // Queued under the lock: the desktop is asked in the order the slots changed.
            if (_closed || !_slots.TryPut(thread, notificationId, kind))
            {
                return;
            }

            Show(thread, kind, title, applicationId);
        }

        LogChanged(_logger, "send_queued", word);
    }

    public bool Remind(ThreadId thread, string notificationId, string? title)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        string word = LogWord(NotificationKind.NeedsYou);
        if (!CanNotify(out string applicationId))
        {
            return true;
        }

        lock (_gate)
        {
            if (_slots.IsUp(thread))
            {
                return false;
            }

            if (_closed || !_slots.TryPut(thread, notificationId, NotificationKind.NeedsYou))
            {
                return true;
            }

            Show(thread, NotificationKind.NeedsYou, title, applicationId);
        }

        LogChanged(_logger, "reminder_queued", word);
        return true;
    }

    private void Show(ThreadId thread, NotificationKind kind, string? title, string applicationId) =>
        _gio.Send(new GioNotification(thread.Value, string.IsNullOrWhiteSpace(title) ? UntitledTitle : title, Sentence(kind), OpenThreadAction, thread.Value, IconName: applicationId));

    public void Withdraw(ThreadId thread, string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        NotificationKind? taken;
        lock (_gate)
        {
            taken = _slots.Take(thread, notificationId);

            // An earlier run's, with none of this run's in its place: only a try, as the desktop may have none, or may not let
            // a later run take it away.
            bool earlier = notificationId == NotificationSlots.EarlierRun && !_slots.IsUp(thread);
            if (_closed || (taken is null && !earlier) || !CanNotify(out _))
            {
                return;
            }

            _gio.Withdraw(thread.Value);
        }

        if (taken is NotificationKind kind)
        {
            string word = LogWord(kind);
            LogChanged(_logger, "withdraw_queued", word);
        }
    }

    public void Close()
    {
        IReadOnlyList<(ThreadId Thread, NotificationKind Kind)> up;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            up = _slots.TakeAll();
        }

        if (up.Count == 0 || _gio.WhyNot(out _) is not null)
        {
            return;
        }

        _gio.Close([.. up.Select(notification => notification.Thread.Value)]);
        LogClosed(_logger, up.Count);
    }

    /// <summary>The fixed sentences (ADR 0077 point 13), DQ-266.</summary>
    private static string Sentence(NotificationKind kind) => kind switch
    {
        NotificationKind.NeedsYou => "Needs you",
        NotificationKind.Finished => "Finished",
        NotificationKind.Failed => "Failed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string LogWord(NotificationKind kind) => kind switch
    {
        NotificationKind.NeedsYou => "needs_you",
        NotificationKind.Finished => "finished",
        NotificationKind.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private bool CanNotify(out string applicationId)
    {
        if (_gio.WhyNot(out applicationId) is not { } code)
        {
            return true;
        }

        if (Interlocked.Exchange(ref _hasSaidWhyNot, 1) == 0)
        {
            LogFailed(_logger, code);
        }

        return false;
    }

    // Feature 0037, AC-14: the kind, never the title. "Queued" is all this proves: the desktop is asked on the main loop.
    [LoggerMessage(EventId = 2200, Level = LogLevel.Information, Message = "Notification {Change}: {Kind}")]
    private static partial void LogChanged(ILogger logger, string change, string kind);

    [LoggerMessage(EventId = 2203, Level = LogLevel.Information, Message = "Notifications withdrawn as the app closes: {Count}")]
    private static partial void LogClosed(ILogger logger, int count);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Warning, Message = "Notifications can't be sent: {Code}. Said once in a run")]
    private static partial void LogFailed(ILogger logger, string code);
}
