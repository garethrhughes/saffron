using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Notifications;

/// <summary>
/// <c>GNotification</c> through the process's default <c>GApplication</c>, by source-generated P/Invoke into GLib's own
/// libraries (feature 0003, section 6.5, D-20). The notification is built and sent on GLib's main context, the thread
/// the GTK head runs it on, always through its queue, so that what was asked first is done first whichever thread asked.
/// </summary>
public sealed unsafe partial class LibGio : IGioNotificationApi
{
    public const string Gio = "libgio-2.0.so.0";
    public const string GLib = "libglib-2.0.so.0";
    public const string GObject = "libgobject-2.0.so.0";

    /// <summary>Every native function this class calls, with its library, so a test can check they are all there.</summary>
    public static readonly IReadOnlyList<(string Library, string Function)> Functions =
    [
        (Gio, "g_application_get_default"),
        (Gio, "g_application_get_application_id"),
        (Gio, "g_application_get_is_registered"),
        (Gio, "g_notification_new"),
        (Gio, "g_notification_set_body"),
        (Gio, "g_themed_icon_new"),
        (Gio, "g_notification_set_icon"),
        (Gio, "g_notification_set_default_action_and_target_value"),
        (Gio, "g_application_send_notification"),
        (Gio, "g_application_withdraw_notification"),
        (GLib, "g_variant_new_string"),
        (GLib, "g_idle_add_full"),
        (GLib, "g_main_context_invoke"),
        (Gio, "g_application_get_dbus_connection"),
        (Gio, "g_dbus_connection_flush_sync"),
        (GObject, "g_object_unref"),
    ];

    /// <summary>How long a quit waits for the main loop to ask the desktop; it is answered in milliseconds.</summary>
    private static readonly TimeSpan ClosePatience = TimeSpan.FromSeconds(1);

    /// <summary><c>G_PRIORITY_DEFAULT</c>: work of one priority runs in the order it was added.</summary>
    private const int DefaultPriority = 0;

    private volatile bool _closed;

    public string? WhyNot(out string applicationId)
    {
        applicationId = string.Empty;
        nint application = g_application_get_default();
        if (application == 0)
        {
            return NotificationObstacles.NoApplication;
        }

        if (Marshal.PtrToStringUTF8(g_application_get_application_id(application)) is not { Length: > 0 } id)
        {
            return NotificationObstacles.NoApplicationId;
        }

        // Only a registered application may be asked for its connection.
        if (g_application_get_is_registered(application) == 0)
        {
            return NotificationObstacles.NotRegistered;
        }

        if (g_application_get_dbus_connection(application) == 0)
        {
            return NotificationObstacles.NoBus;
        }

        applicationId = id;
        return null;
    }

    public void Send(GioNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        OnMainContext(() =>
        {
            nint application = g_application_get_default();
            if (application == 0 || _closed)
            {
                return;
            }

            nint built = g_notification_new(notification.Title);
            try
            {
                g_notification_set_body(built, notification.Body);

                // The notification takes its own reference to the icon.
                nint icon = g_themed_icon_new(notification.IconName);
                g_notification_set_icon(built, icon);
                g_object_unref(icon);

                // The variant is floating: the notification takes it.
                g_notification_set_default_action_and_target_value(built, notification.Action, g_variant_new_string(notification.Target));
                g_application_send_notification(application, notification.Id, built);
            }
            finally
            {
                g_object_unref(built);
            }
        });
    }

    public void Withdraw(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        OnMainContext(() =>
        {
            nint application = g_application_get_default();
            if (application != 0)
            {
                g_application_withdraw_notification(application, id);
            }
        });
    }

    /// <summary>
    /// Runs at once where the main loop has ended (GTK's shutdown) or is this thread's; from any other thread, a signal's quit,
    /// it is queued and waited for. The connection is flushed, as the process may end next.
    /// </summary>
    public void Close(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _closed = true;
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GCHandle handle = GCHandle.Alloc((Action)(() =>
        {
            try
            {
                nint application = g_application_get_default();
                if (application == 0)
                {
                    return;
                }

                foreach (string id in ids)
                {
                    g_application_withdraw_notification(application, id);
                }

                nint connection = g_application_get_dbus_connection(application);
                if (connection != 0)
                {
                    // As GApplication does itself when its loop ends. Whether it failed changes nothing: the app is closing.
                    _ = g_dbus_connection_flush_sync(connection, 0, 0);
                }
            }
            finally
            {
                done.TrySetResult();
            }
        }));
        g_main_context_invoke(0, &Run, GCHandle.ToIntPtr(handle));
        done.Task.Wait(ClosePatience);
    }

    /// <summary>Queues the work, in order, even from the main loop's own thread.</summary>
    internal static void OnMainContext(Action work)
    {
        GCHandle handle = GCHandle.Alloc(work);
        _ = g_idle_add_full(DefaultPriority, &Run, GCHandle.ToIntPtr(handle), 0);
    }

    /// <summary>A <c>GSourceFunc</c>: runs the work once and returns <c>G_SOURCE_REMOVE</c>.</summary>
    [UnmanagedCallersOnly]
    private static int Run(nint data)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        try
        {
            ((Action)handle.Target!).Invoke();
        }
#pragma warning disable CA1031 // Nothing may unwind into GLib's main loop; a notification that fails is not shown.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
        finally
        {
            handle.Free();
        }

        return 0;
    }

    [LibraryImport(Gio)]
    private static partial nint g_application_get_default();

    [LibraryImport(Gio)]
    private static partial nint g_application_get_application_id(nint application);

    [LibraryImport(Gio)]
    private static partial int g_application_get_is_registered(nint application);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint g_notification_new(string title);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_notification_set_body(nint notification, string body);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint g_themed_icon_new(string iconName);

    [LibraryImport(Gio)]
    private static partial void g_notification_set_icon(nint notification, nint icon);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_notification_set_default_action_and_target_value(nint notification, string action, nint target);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_application_send_notification(nint application, string id, nint notification);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_application_withdraw_notification(nint application, string id);

    [LibraryImport(GLib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint g_variant_new_string(string value);

    [LibraryImport(Gio)]
    private static partial nint g_application_get_dbus_connection(nint application);

    [LibraryImport(Gio)]
    private static partial int g_dbus_connection_flush_sync(nint connection, nint cancellable, nint error);

    [LibraryImport(GLib)]
    private static partial uint g_idle_add_full(int priority, delegate* unmanaged<nint, int> function, nint data, nint notify);

    [LibraryImport(GLib)]
    private static partial void g_main_context_invoke(nint context, delegate* unmanaged<nint, int> function, nint data);

    [LibraryImport(GObject)]
    private static partial void g_object_unref(nint instance);
}
