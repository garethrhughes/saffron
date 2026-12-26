using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Windowing;
using Saffron.Platform.Linux.Secrets;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// Whether KDE Plasma's session is ending. On Wayland its session manager has KWin close every window before it ends the session, just as the user's × does, and waits for them: only by
/// asking it can one be told from the other. It is only read, on a connection of its own to the session bus that is there; nothing is started for it, and nothing is found or waited for on another
/// desktop. GNOME closes no window at a logout, and logind tells of a shutdown alone: neither is asked.
/// </summary>
public sealed partial class PlasmaSession : IDesktopSession
{
    private const string Gio = "libgio-2.0.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";

    /// <summary>How long a window that is to close waits for the answer. It comes in a few milliseconds.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(400);

    // G_DBUS_CONNECTION_FLAGS_AUTHENTICATION_CLIENT and MESSAGE_BUS_CONNECTION.
    private const int AsBusClient = 1 | 8;

    // G_DBUS_CALL_FLAGS_NO_AUTO_START.
    private const int StartNothing = 1;

    private readonly SessionBusEnvironment _bus;
    private readonly ILogger<PlasmaSession> _logger;
    private readonly TimeProvider _time;
    private readonly Func<string, bool?> _ask;

    public PlasmaSession(SessionBusEnvironment bus, ILogger<PlasmaSession> logger)
        : this(bus, logger, TimeProvider.System, Ask)
    {
    }

    /// <param name="ask">Asks on the bus at this address; null when nobody answers. May block for longer than <see cref="Patience"/>.</param>
    internal PlasmaSession(SessionBusEnvironment bus, ILogger<PlasmaSession> logger, TimeProvider time, Func<string, bool?> ask)
    {
        ArgumentNullException.ThrowIfNull(bus);
        (_bus, _logger, _time, _ask) = (bus, logger, time, ask);
    }

    public async Task<bool> IsEndingAsync()
    {
        // Any other kind of address could have a bus started for it.
        string? address = _bus.SessionBusAddress is { Length: > 0 } given ? given
            : _bus.DefaultBusSocket is { } socket && File.Exists(socket) ? $"unix:path={socket}"
            : null;
        if (address?.StartsWith("unix:", StringComparison.Ordinal) != true)
        {
            return false;
        }

        try
        {
            bool isEnding = await Task.Run(() => _ask(address)).WaitAsync(Patience, _time).ConfigureAwait(false) == true;
            if (isEnding)
            {
                Ending(_logger);
            }

            return isEnding;
        }
#pragma warning disable CA1031 // Whatever went wrong, the window asks its question as at any other time.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Unknown(_logger, error.GetType().Name);
            return false;
        }
    }

    private static unsafe bool? Ask(string address)
    {
        nint error = 0;
        nint connection = g_dbus_connection_new_for_address_sync(address, AsBusClient, 0, 0, &error);
        if (connection == 0)
        {
            g_clear_error(&error);
            return null;
        }

        nint type = g_variant_type_new("(b)");
        try
        {
            nint answer = g_dbus_connection_call_sync(
                connection, "org.kde.ksmserver", "/KSMServer", "org.kde.KSMServerInterface", "isShuttingDown", 0, type, StartNothing, (int)Patience.TotalMilliseconds, 0, &error);
            if (answer == 0)
            {
                g_clear_error(&error);
                return null;
            }

            nint value = g_variant_get_child_value(answer, 0);
            bool isEnding = g_variant_get_boolean(value) != 0;
            g_variant_unref(value);
            g_variant_unref(answer);
            return isEnding;
        }
        finally
        {
            g_variant_type_free(type);
            _ = g_dbus_connection_close_sync(connection, 0, 0);
            g_object_unref(connection);
        }
    }

    [LoggerMessage(EventId = 2216, Level = LogLevel.Information, Message = "The desktop's session is ending: the window closes without a question")]
    private static partial void Ending(ILogger logger);

    [LoggerMessage(EventId = 2217, Level = LogLevel.Warning, Message = "Whether the desktop's session is ending isn't known: {Reason}")]
    private static partial void Unknown(ILogger logger, string reason);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial nint g_dbus_connection_new_for_address_sync(string address, int flags, nint observer, nint cancellable, nint* error);

    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial nint g_dbus_connection_call_sync(
        nint connection, string busName, string path, string name, string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint* error);

    [LibraryImport(Gio)]
    private static partial int g_dbus_connection_close_sync(nint connection, nint cancellable, nint error);

    [LibraryImport(GLib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint g_variant_type_new(string type);

    [LibraryImport(GLib)]
    private static partial void g_variant_type_free(nint type);

    [LibraryImport(GLib)]
    private static partial nint g_variant_get_child_value(nint value, nuint index);

    [LibraryImport(GLib)]
    private static partial int g_variant_get_boolean(nint value);

    [LibraryImport(GLib)]
    private static partial void g_variant_unref(nint value);

    [LibraryImport(GLib)]
    private static unsafe partial void g_clear_error(nint* error);

    [LibraryImport(GObject)]
    private static partial void g_object_unref(nint instance);
}
