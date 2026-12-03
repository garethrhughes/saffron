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
/// The system notification on Linux (feature 0003, section 6.5): a <c>GNotification</c> sent through the
/// <c>GApplication</c> the GTK head already runs, by <c>libgio</c>, with no package. It carries no content (O-7): the
/// title "Saffron", "An agent is waiting for you." and the app's icon (DQ-40). It is sent only while the window does not
/// have focus (DQ-40): with the window in front, the pill and the card already say it. Clicking it activates
/// <c>app.open-thread</c> with the thread id; the head registers that action. A dev build with no registered
/// application id sends nothing (log 2202); the in-app diamond and card remain.
/// </summary>
public sealed partial class GioNotifications : IUserNotifier
{
    public const string Title = AppIdentity.DisplayName;
    public const string Body = "An agent is waiting for you.";
    public const string OpenThreadAction = "app.open-thread";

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

    public void NeedsYou(ThreadId thread, string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        if (_windowFocused())
        {
            LogChanged(_logger, "skipped_focused");
            return;
        }

        if (CanNotify(out string applicationId))
        {
            _gio.Send(new GioNotification(notificationId, Title, Body, OpenThreadAction, thread.Value, IconName: applicationId));
            LogChanged(_logger, "sent");
        }
    }

    public void Withdraw(string notificationId)
    {
        ArgumentException.ThrowIfNullOrEmpty(notificationId);
        if (CanNotify(out _))
        {
            _gio.Withdraw(notificationId);
            LogChanged(_logger, "withdrawn");
        }
    }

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

    [LoggerMessage(EventId = 2200, Level = LogLevel.Information, Message = "Notification {Change}")]
    private static partial void LogChanged(ILogger logger, string change);

    [LoggerMessage(EventId = 2201, Level = LogLevel.Warning, Message = "Notification failed: {Code}")]
    private static partial void LogFailed(ILogger logger, string code);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Warning, Message = "The application has no registered id; notifications are off")]
    private static partial void LogNoApplicationId(ILogger logger);
}
