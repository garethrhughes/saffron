using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;

namespace Saffron.Platform.Linux.Notifications;

/// <summary>One notification as GLib is asked to show it.</summary>
/// <param name="Action">The application action clicking it activates, with <paramref name="Target"/> as its string parameter.</param>
public sealed record GioNotification(string Id, string Title, string Body, string Action, string Target);

/// <summary>The few GApplication calls the notifier needs; <see cref="LibGio"/> on a real desktop.</summary>
public interface IGioNotificationApi
{
    /// <summary>False when no GApplication runs in the process; otherwise its registered id, or null when it has none.</summary>
    bool TryGetApplicationId(out string? applicationId);

    void Send(GioNotification notification);

    void Withdraw(string id);
}

/// <summary>
/// The system notification on Linux (feature 0003, section 6.5): a <c>GNotification</c> sent through the
/// <c>GApplication</c> the GTK head already runs, by <c>libgio</c>, with no package. It carries no content (O-7): the
/// title "Saffron" and "A thread is waiting for you." Clicking it activates <c>app.open-thread</c> with the thread id;
/// the head registers that action. A dev build with no registered application id sends nothing (log 2202); the
/// in-app diamond and card remain.
/// </summary>
public sealed partial class GioNotifications : IUserNotifier
{
    public const string Title = "Saffron";
    public const string Body = "A thread is waiting for you.";
    public const string OpenThreadAction = "app.open-thread";

    private readonly IGioNotificationApi _gio;
    private readonly ILogger<GioNotifications> _logger;

    public GioNotifications(ILogger<GioNotifications> logger)
        : this(new LibGio(), logger)
    {
    }

    public GioNotifications(IGioNotificationApi gio, ILogger<GioNotifications> logger)
    {
        ArgumentNullException.ThrowIfNull(gio);
        ArgumentNullException.ThrowIfNull(logger);
        _gio = gio;
        _logger = logger;
    }

    public void NeedsYou(ThreadId thread, string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        if (CanNotify())
        {
            _gio.Send(new GioNotification(notificationId, Title, Body, OpenThreadAction, thread.Value));
            LogChanged(_logger, "sent");
        }
    }

    public void Withdraw(string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        if (CanNotify())
        {
            _gio.Withdraw(notificationId);
            LogChanged(_logger, "withdrawn");
        }
    }

    private bool CanNotify()
    {
        if (!_gio.TryGetApplicationId(out string? applicationId))
        {
            LogFailed(_logger, "no_application");
            return false;
        }

        if (string.IsNullOrEmpty(applicationId))
        {
            LogNoApplicationId(_logger);
            return false;
        }

        return true;
    }

    [LoggerMessage(EventId = 2200, Level = LogLevel.Information, Message = "Notification {Change}")]
    private static partial void LogChanged(ILogger logger, string change);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Warning, Message = "Notification failed: {Code}")]
    private static partial void LogFailed(ILogger logger, string code);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Warning, Message = "The application has no registered id; notifications are off")]
    private static partial void LogNoApplicationId(ILogger logger);
}
