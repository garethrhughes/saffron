using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Threads;
using Saffron.Platform.Linux.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Notifications;

/// <summary>
/// Feature 0003, section 6.5 and O-7, with DQ-40 (delta 2026-12-01): the notification says only "Saffron" and "An agent
/// is waiting for you." with the app's icon, opens the thread when clicked, is withdrawn by its id, and is not sent when
/// the app has no registered id or while the window has focus.
/// </summary>
public sealed class GioNotificationsTests
{
    private static readonly ThreadId Thread = new("thread-7");

    private readonly RecordingGio _gio = new();

    [Fact]
    public void The_notification_carries_no_content_and_opens_the_thread()
    {
        new GioNotifications(_gio, NullLogger<GioNotifications>.Instance).NeedsYou(Thread, "request-1");

        GioNotification sent = _gio.Sent.ShouldHaveSingleItem();
        sent.Id.ShouldBe("request-1");
        sent.Title.ShouldBe(Saffron.Contracts.Hosting.AppIdentity.DisplayName);
        sent.Body.ShouldBe("An agent is waiting for you.");
        sent.Action.ShouldBe("app.open-thread");
        sent.Target.ShouldBe("thread-7");
    }

    [Fact]
    public void The_notification_shows_the_apps_icon()
    {
        new GioNotifications(_gio, NullLogger<GioNotifications>.Instance).NeedsYou(Thread, "request-1");

        _gio.Sent.ShouldHaveSingleItem().IconName.ShouldBe("dev.saffron.app");
    }

    [Fact]
    public void Nothing_is_sent_while_the_window_has_focus()
    {
        new GioNotifications(_gio, NullLogger<GioNotifications>.Instance, windowFocused: () => true).NeedsYou(Thread, "request-1");

        _gio.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void Withdraw_removes_it_by_its_id()
    {
        new GioNotifications(_gio, NullLogger<GioNotifications>.Instance).Withdraw("request-1");

        _gio.Withdrawn.ShouldBe(["request-1"]);
    }

    [Fact]
    public void Nothing_is_sent_when_the_app_has_no_registered_id()
    {
        _gio.ApplicationId = null;

        new GioNotifications(_gio, NullLogger<GioNotifications>.Instance).NeedsYou(Thread, "request-1");

        _gio.Sent.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_is_sent_when_no_application_runs()
    {
        _gio.HasApplication = false;
        GioNotifications notifications = new(_gio, NullLogger<GioNotifications>.Instance);

        notifications.NeedsYou(Thread, "request-1");
        notifications.Withdraw("request-1");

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
