using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Platform.Linux.Notifications;

/// <summary>One notification as GLib is asked to show it.</summary>
/// <param name="Action">The application action clicking it activates, with <paramref name="Target"/> as its string parameter.</param>
/// <param name="IconName">The themed icon it shows: the app's own, which the desktop entry installs under the application id (DQ-40).</param>
public sealed record GioNotification(string Id, string Title, string Body, string Action, string Target, string IconName);

/// <summary>The few GApplication calls the notifier needs; <see cref="LibGio"/> on a real desktop.</summary>
public interface IGioNotificationApi
{
    /// <summary>False when no GApplication runs in the process; otherwise its registered id, or null when it has none.</summary>
    bool TryGetApplicationId(out string? applicationId);

    void Send(GioNotification notification);

    void Withdraw(string id);
}

/// <summary>
/// The system notification on Linux (feature 0003, section 6.5; feature 0037, AC-14): a <c>GNotification</c> sent through the
/// <c>GApplication</c> the GTK head already runs, by <c>libgio</c>, with no package. Its title is the thread's short title, or
/// "Saffron" when it has none; its body one fixed sentence for the kind; its icon the app's (DQ-40). It is sent only while the
/// window does not have focus (DQ-40): with the window in front, the pill and the card already say it. Clicking it activates
/// <c>app.open-thread</c> with the thread id; the head serves that action (<see cref="OpenThreadAction"/>). A dev build with no
/// registered application id sends nothing (log 2202); the in-app diamond and card remain.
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

    /// <summary>What the log calls the kind of a notification this run did not send.</summary>
    private const string UnknownKind = "unknown";

    private readonly Lock _gate = new();

    /// <summary>The notification each thread has up, as this run sent it.</summary>
    private readonly Dictionary<string, (string Id, NotificationKind Kind)> _up = new(StringComparer.Ordinal);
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
            LogChanged(_logger, "skipped_focused", word);
            return;
        }

        if (CanNotify(out string applicationId))
        {
            lock (_gate)
            {
                _gio.Send(new GioNotification(thread.Value, string.IsNullOrWhiteSpace(title) ? UntitledTitle : title, Sentence(kind), OpenThreadAction, thread.Value, IconName: applicationId));
                _up[thread.Value] = (notificationId, kind);
            }

            LogChanged(_logger, "sent", word);
        }
    }

    public void Withdraw(ThreadId thread, string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        if (CanNotify(out _))
        {
            string kind;
            lock (_gate)
            {
                if (_up.TryGetValue(thread.Value, out (string Id, NotificationKind Kind) up) && up.Id != notificationId)
                {
                    // A later one has taken its place: there is nothing of it left to withdraw.
                    return;
                }

                kind = _up.Remove(thread.Value) ? LogWord(up.Kind) : UnknownKind;
                _gio.Withdraw(thread.Value);
            }

            LogChanged(_logger, "withdrawn", kind);
        }
    }

    /// <summary>The fixed sentences (ADR 0077 point 13); provisional until the designer answers DQ-266.</summary>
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
        _ => UnknownKind,
    };

    private bool CanNotify(out string applicationId)
    {
        applicationId = string.Empty;
        if (!_gio.TryGetApplicationId(out string? registered))
        {
            LogFailed(_logger, "no_application");
            return false;
        }

        if (string.IsNullOrEmpty(registered))
        {
            LogNoApplicationId(_logger);
            return false;
        }

        applicationId = registered;
        return true;
    }

    // Feature 0037, AC-14: the kind, never the title.
    [LoggerMessage(EventId = 2200, Level = LogLevel.Information, Message = "Notification {Change}: {Kind}")]
    private static partial void LogChanged(ILogger logger, string change, string kind);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Warning, Message = "Notification failed: {Code}")]
    private static partial void LogFailed(ILogger logger, string code);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Warning, Message = "The application has no registered id; notifications are off")]
    private static partial void LogNoApplicationId(ILogger logger);
}
