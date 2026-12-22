using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;
using Saffron.Platform.Linux.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Notifications;

/// <summary>
/// Feature 0003, section 6.5, with feature 0037, AC-14: the notification is titled with the thread's short title, or "Saffron"
/// when it has none, over one fixed sentence for its kind, with the app's icon; it opens the thread when clicked, takes the
/// place of the thread's earlier one, is withdrawn by its id, and is not sent when the app has no registered id or while the
/// window has focus. Its log line carries the kind and never the title. Nothing here reaches a desktop.
/// </summary>
public sealed class GioNotificationsTests
{
    private const string ThreadTitle = "Titlecanary login redirect";

    private static readonly ThreadId Thread = new("thread-7");

    private readonly RecordingGio _gio = new();
    private readonly LogLines _log = new();

    private GioNotifications Create(Func<bool>? windowFocused = null) => new(_gio, _log, windowFocused);

    [Theory]
    [InlineData(NotificationKind.NeedsYou, "Needs you")]
    [InlineData(NotificationKind.Finished, "Finished")]
    [InlineData(NotificationKind.Failed, "Failed")]
    public void A_named_threads_notification_is_its_title_and_the_kinds_sentence(NotificationKind kind, string sentence)
    {
        Create().Send(Thread, "request-1", kind, ThreadTitle);

        GioNotification sent = _gio.Sent.ShouldHaveSingleItem();
        (sent.Title, sent.Body).ShouldBe((ThreadTitle, sentence));
        sent.Action.ShouldBe("app.open-thread");
        sent.Target.ShouldBe("thread-7");
    }

    [Theory]
    [InlineData(NotificationKind.NeedsYou, "Needs you")]
    [InlineData(NotificationKind.Finished, "Finished")]
    [InlineData(NotificationKind.Failed, "Failed")]
    public void With_no_title_it_is_the_apps_name_and_the_sentence(NotificationKind kind, string sentence)
    {
        Create().Send(Thread, "request-1", kind, title: null);

        GioNotification sent = _gio.Sent.ShouldHaveSingleItem();
        (sent.Title, sent.Body).ShouldBe((Saffron.Contracts.Hosting.AppIdentity.DisplayName, sentence));
    }

    [Fact]
    public void The_log_says_the_kind_and_what_was_done_and_never_the_title()
    {
        bool focused = false;
        GioNotifications notifications = Create(() => focused);

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, ThreadTitle);
        notifications.Withdraw(Thread, "request-1");
        focused = true;
        notifications.Send(Thread, "request-2", NotificationKind.Failed, ThreadTitle);

        _log.Lines.ShouldBe(["Notification sent: needs_you", "Notification withdrawn: needs_you", "Notification skipped_focused: failed"]);
    }

    [Fact]
    public void The_notification_shows_the_apps_icon()
    {
        Create().Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        _gio.Sent.ShouldHaveSingleItem().IconName.ShouldBe("dev.saffron.app");
    }

    [Fact]
    public void Nothing_is_sent_while_the_window_has_focus()
    {
        Create(windowFocused: () => true).Send(Thread, "request-1", NotificationKind.Finished, title: null);

        _gio.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void A_thread_has_one_place_on_the_desktop_and_another_thread_has_its_own()
    {
        GioNotifications notifications = Create();

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);
        notifications.Send(Thread, "request-2", NotificationKind.Finished, title: null);
        notifications.Send(new ThreadId("thread-8"), "request-3", NotificationKind.Finished, title: null);

        _gio.Sent.Select(sent => sent.Id).ShouldBe(["thread-7", "thread-7", "thread-8"]);
    }

    [Fact]
    public void Withdraw_removes_the_threads()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        notifications.Withdraw(Thread, "request-1");

        _gio.Withdrawn.ShouldBe(["thread-7"]);
    }

    [Fact]
    public void A_late_withdraw_of_one_a_later_one_replaced_leaves_the_later_one_up()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);
        notifications.Send(Thread, "request-2", NotificationKind.Finished, title: null);

        notifications.Withdraw(Thread, "request-1");
        _gio.Withdrawn.ShouldBeEmpty();

        notifications.Withdraw(Thread, "request-2");
        _gio.Withdrawn.ShouldBe(["thread-7"]);
    }

    [Fact]
    public void One_an_earlier_run_of_the_app_left_up_can_be_withdrawn()
    {
        // This run sent the thread nothing, so whatever the desktop has under the thread's id is taken away.
        Create().Withdraw(Thread, "earlier-run");

        _gio.Withdrawn.ShouldBe(["thread-7"]);
    }

    [Fact]
    public void Nothing_is_sent_when_the_app_has_no_registered_id()
    {
        _gio.ApplicationId = null;

        Create().Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        _gio.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_is_sent_when_no_application_runs()
    {
        _gio.HasApplication = false;
        GioNotifications notifications = Create();

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);
        notifications.Withdraw(Thread, "request-1");

        _gio.Sent.ShouldBeEmpty();
        _gio.Withdrawn.ShouldBeEmpty();
    }

    [Fact]
    public void Every_libgio_function_it_calls_is_exported()
    {
        foreach ((string libraryName, string function) in LibGio.Functions)
        {
            if (!NativeLibrary.TryLoad(libraryName, out nint library))
            {
                Assert.Skip(libraryName + " is not installed on this machine.");
            }

            try
            {
                NativeLibrary.TryGetExport(library, function, out _).ShouldBeTrue(function);
            }
            finally
            {
                NativeLibrary.Free(library);
            }
        }
    }

    private sealed class LogLines : ILogger<GioNotifications>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id == 2200)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }

    private sealed class RecordingGio : IGioNotificationApi
    {
        public bool HasApplication { get; set; } = true;

        public string? ApplicationId { get; set; } = "dev.saffron.app";

        public List<GioNotification> Sent { get; } = [];

        public List<string> Withdrawn { get; } = [];

        public bool TryGetApplicationId(out string? applicationId)
        {
            applicationId = ApplicationId;
            return HasApplication;
        }

        public void Send(GioNotification notification) => Sent.Add(notification);

        public void Withdraw(string id) => Withdrawn.Add(id);
    }
}
