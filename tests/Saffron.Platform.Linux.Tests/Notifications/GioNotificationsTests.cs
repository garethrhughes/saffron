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
[Collection(nameof(GLibMainContext))]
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

        _log.Lines.ShouldBe(["Notification send_queued: needs_you", "Notification withdraw_queued: needs_you", "Notification skipped_focused: failed"]);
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
        Create().Withdraw(Thread, NotificationSlots.EarlierRun);

        _gio.Withdrawn.ShouldBe(["thread-7"]);

        // Nothing says that there was one, so the log does not say one went.
        _log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Withdrawing_an_earlier_runs_leaves_this_runs_up()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-1", NotificationKind.Finished, title: null);

        notifications.Withdraw(Thread, NotificationSlots.EarlierRun);

        _gio.Withdrawn.ShouldBeEmpty();
    }

    [Fact]
    public void One_that_comes_after_a_later_one_is_not_shown()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-2", NotificationKind.Finished, title: null);

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        _gio.Sent.ShouldHaveSingleItem().Body.ShouldBe("Finished");
        _log.Lines.ShouldBe(["Notification send_queued: finished"]);
    }

    [Fact]
    public void One_that_comes_after_a_later_one_was_skipped_for_focus_is_not_shown()
    {
        bool focused = true;
        GioNotifications notifications = Create(() => focused);
        notifications.Send(Thread, "request-2", NotificationKind.Finished, title: null);
        focused = false;

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        _gio.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void Withdrawing_one_that_is_not_up_asks_the_desktop_nothing_and_logs_nothing()
    {
        GioNotifications notifications = Create();
        notifications.Withdraw(Thread, "request-1");

        _gio.Withdrawn.ShouldBeEmpty();
        _log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Closing_takes_down_every_one_still_up_once_and_shows_and_withdraws_nothing_more()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);
        notifications.Send(new ThreadId("thread-8"), "request-2", NotificationKind.Finished, title: null);
        notifications.Send(new ThreadId("thread-9"), "request-3", NotificationKind.Finished, title: null);
        notifications.Withdraw(new ThreadId("thread-9"), "request-3");

        notifications.Close();
        notifications.Close();
        notifications.Send(Thread, "request-4", NotificationKind.Failed, title: null);
        notifications.Withdraw(Thread, NotificationSlots.EarlierRun);

        _gio.Closed.ShouldHaveSingleItem().ShouldBe(["thread-7", "thread-8"], ignoreOrder: true);
        _gio.Sent.Count.ShouldBe(3);
        _gio.Withdrawn.ShouldBe(["thread-9"]);
    }

    [Fact]
    public void Closing_with_none_up_asks_the_desktop_nothing()
    {
        Create().Close();

        _gio.Closed.ShouldBeEmpty();
    }

    [Fact]
    public void Work_for_the_main_loop_is_always_queued_and_runs_in_order()
    {
        // Infosec over stream C, I-2: from the loop's own thread it used to run at once, ahead of what another thread had queued.
        GLib.Module.Initialize();
        GLib.MainContext loop = GLib.MainContext.Default();
        loop.Acquire().ShouldBeTrue();

        try
        {
            List<int> ran = [];
            LibGio.OnMainContext(() => ran.Add(1));
            LibGio.OnMainContext(() => ran.Add(2));
            ran.ShouldBeEmpty();

            while (ran.Count < 2 && loop.Iteration(mayBlock: false))
            {
            }

            ran.ShouldBe([1, 2]);
        }
        finally
        {
            loop.Release();
        }
    }

    /// <summary>Feature 0049, AC-6: the reminder of one that was skipped is sent while the window has the focus, with the same words, once.</summary>
    [Fact]
    public void A_reminder_is_sent_though_the_window_has_the_focus()
    {
        GioNotifications notifications = Create(() => true);
        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, ThreadTitle);
        _gio.Sent.ShouldBeEmpty();

        notifications.Remind(Thread, "request-2", ThreadTitle).ShouldBeTrue();
        notifications.Remind(Thread, "request-3", ThreadTitle).ShouldBeFalse();

        _gio.Sent.ShouldHaveSingleItem().ShouldBe(new GioNotification("thread-7", ThreadTitle, "Needs you", "app.open-thread", "thread-7", "dev.saffron.app"));
        _log.Lines.ShouldBe(["Notification skipped_focused: needs_you", "Notification reminder_queued: needs_you"]);
        notifications.Withdraw(Thread, "request-2");
        _gio.Withdrawn.ShouldBe(["thread-7"]);
    }

    [Fact]
    public void No_reminder_is_added_to_one_that_is_up()
    {
        GioNotifications notifications = Create();
        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, title: null);

        notifications.Remind(Thread, "request-2", title: null).ShouldBeFalse();

        _gio.Sent.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("withdrawn")]
    [InlineData("closed")]
    public void A_reminder_that_comes_too_late_is_not_shown(string how)
    {
        GioNotifications notifications = Create();
        if (how == "closed")
        {
            notifications.Close();
        }
        else
        {
            notifications.Withdraw(Thread, "request-2");
        }

        notifications.Remind(Thread, "request-2", title: null).ShouldBe(how == "closed", "one that was taken down on its way can be asked for again later");

        _gio.Sent.ShouldBeEmpty();
        _log.Lines.ShouldBeEmpty();
    }

    /// <summary>AC-7: Do not disturb and the lock screen's own setting hold, as nothing here can ask for more than any notification has.</summary>
    [Fact]
    public void No_notification_can_raise_its_priority() =>
        LibGio.Functions.Select(function => function.Function).ShouldNotContain(function => function.Contains("priority", StringComparison.Ordinal) || function.Contains("urgent", StringComparison.Ordinal));

    /// <summary>Feature 0049, AC-5: nothing is sent, and the log says why once in a run, as a code and nothing more.</summary>
    [Theory]
    [InlineData(NotificationObstacles.NoApplication, "no_application")]
    [InlineData(NotificationObstacles.NoApplicationId, "no_application_id")]
    [InlineData(NotificationObstacles.NotRegistered, "not_registered")]
    [InlineData(NotificationObstacles.NoBus, "no_bus")]
    public void What_cannot_be_sent_is_not_and_the_log_says_why_once(string obstacle, string code)
    {
        _gio.Obstacle = obstacle;
        GioNotifications notifications = Create();

        notifications.Send(Thread, "request-1", NotificationKind.NeedsYou, ThreadTitle);
        notifications.Send(new ThreadId("thread-8"), "request-2", NotificationKind.Failed, ThreadTitle);
        notifications.Withdraw(Thread, "request-1");
        notifications.Close();

        (_gio.Sent.Count, _gio.Withdrawn.Count, _gio.Closed.Count).ShouldBe((0, 0, 0));
        _log.Lines.ShouldBe([$"Notifications can't be sent: {code}. Said once in a run"]);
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
            if (eventId.Id is 2200 or 2201)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }

    private sealed class RecordingGio : IGioNotificationApi
    {
        public string? Obstacle { get; set; }

        public List<GioNotification> Sent { get; } = [];

        public List<string> Withdrawn { get; } = [];

        public string? WhyNot(out string applicationId)
        {
            applicationId = Obstacle is null ? "dev.saffron.app" : string.Empty;
            return Obstacle;
        }

        public void Send(GioNotification notification) => Sent.Add(notification);

        public void Withdraw(string id) => Withdrawn.Add(id);

        public List<IReadOnlyList<string>> Closed { get; } = [];

        public void Close(IReadOnlyList<string> ids) => Closed.Add(ids);
    }
}
