using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Platform.Linux.Secrets;
using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Windowing;

/// <summary>Feature 0045, AC-5: a logout of KDE Plasma, asked of a session manager made up here on a bus of the test's own.</summary>
public sealed partial class PlasmaSessionTests
{
    private static PlasmaSession On(string? address, string? runtime = null) => new(new SessionBusEnvironment(address, runtime), NullLogger<PlasmaSession>.Instance);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_is_what_the_session_manager_says(bool isShuttingDown)
    {
        using PrivateBus bus = PrivateBus.Start();
        using FakeSessionManager manager = new(bus.Address, isShuttingDown);

        (await On(bus.Address).IsEndingAsync()).ShouldBe(isShuttingDown);
    }

    /// <summary>On the bus that systemd gives a session without saying so.</summary>
    [Fact]
    public async Task The_usual_bus_is_found_without_the_variable()
    {
        using PrivateBus bus = PrivateBus.Start();
        using FakeSessionManager manager = new(bus.Address, isShuttingDown: true);

        (await On(address: null, bus.Folder).IsEndingAsync()).ShouldBeTrue();
        (await On(address: null, bus.Folder + "/none").IsEndingAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Another_desktop_a_bus_that_is_gone_and_one_that_would_be_started_say_nothing()
    {
        using PrivateBus bus = PrivateBus.Start();

        (await On(bus.Address).IsEndingAsync()).ShouldBeFalse();
        (await On($"unix:path={bus.Folder}/none").IsEndingAsync()).ShouldBeFalse();

        bool wasAsked = false;
        PlasmaSession session = new(new SessionBusEnvironment("autolaunch:", RuntimeDirectory: null), NullLogger<PlasmaSession>.Instance, TimeProvider.System, _ => wasAsked = true);
        (await session.IsEndingAsync()).ShouldBeFalse();
        wasAsked.ShouldBeFalse();
    }

    /// <summary>The bus could start a session manager; looking doesn't.</summary>
    [Fact]
    public async Task Nothing_is_started_to_be_asked()
    {
        using PrivateBus bus = PrivateBus.Start();
        File.WriteAllText(Path.Combine(bus.Services, "org.kde.ksmserver.service"), $"[D-BUS Service]\nName=org.kde.ksmserver\nExec=/usr/bin/touch {bus.Folder}/started\n");

        (await On(bus.Address).IsEndingAsync()).ShouldBeFalse();

        File.Exists(bus.Folder + "/started").ShouldBeFalse();
    }

    [Fact]
    public async Task An_answer_that_does_not_come_or_fails_is_none()
    {
        using ManualResetEventSlim never = new();
        PlasmaSession silent = new(new SessionBusEnvironment("unix:path=/none", null), NullLogger<PlasmaSession>.Instance, TimeProvider.System, _ =>
        {
            never.Wait(TestContext.Current.CancellationToken);
            return true;
        });
        PlasmaSession failing = new(new SessionBusEnvironment("unix:path=/none", null), NullLogger<PlasmaSession>.Instance, TimeProvider.System, _ => throw new IOException("planted"));

        (await silent.IsEndingAsync()).ShouldBeFalse();
        (await failing.IsEndingAsync()).ShouldBeFalse();
        never.Set();
    }

    /// <summary>A message bus on a socket in a folder of its own, which can start only what a test puts in <see cref="Services"/>.</summary>
    private sealed class PrivateBus : IDisposable
    {
        private readonly Process _process;

        private PrivateBus(string folder, Process process) => (Folder, _process) = (folder, process);

        public string Folder { get; }

        public string Address => $"unix:path={Folder}/bus";

        public string Services => Directory.CreateDirectory(Path.Combine(Folder, "services")).FullName;

        public static PrivateBus Start()
        {
            string folder = Directory.CreateTempSubdirectory("saffron-bus-").FullName;
            Directory.CreateDirectory(Path.Combine(folder, "services"));
            File.WriteAllText(Path.Combine(folder, "bus.conf"), $"""
                <!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN" "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
                <busconfig>
                  <listen>unix:path={folder}/bus</listen>
                  <servicedir>{folder}/services</servicedir>
                  <apparmor mode="disabled"/>
                  <policy context="default"><allow send_destination="*" eavesdrop="true"/><allow eavesdrop="true"/><allow own="*"/></policy>
                </busconfig>
                """);
            ProcessStartInfo start = new("dbus-daemon") { RedirectStandardOutput = true };
            foreach (string argument in new[] { $"--config-file={folder}/bus.conf", "--nofork", "--print-address=1" })
            {
                start.ArgumentList.Add(argument);
            }

            Process process = Process.Start(start)!;

            // It says its address once it listens.
            process.StandardOutput.ReadLine().ShouldNotBeNull().ShouldStartWith("unix:path=");
            return new PrivateBus(folder, process);
        }

        public void Dispose()
        {
            _process.Kill();
            _process.WaitForExit();
            _process.Dispose();
            Directory.Delete(Folder, recursive: true);
        }
    }

    /// <summary>Has the name of Plasma's session manager and answers the one question.</summary>
    private sealed unsafe partial class FakeSessionManager : IDisposable
    {
        private const string Gio = "libgio-2.0.so.0";
        private const string GLib = "libglib-2.0.so.0";
        private readonly nint _connection;
        private GCHandle _handle;
        private readonly bool _isShuttingDown;

        public FakeSessionManager(string address, bool isShuttingDown)
        {
            _isShuttingDown = isShuttingDown;
            _connection = g_dbus_connection_new_for_address_sync(address, 1 | 8, 0, 0, 0);
            _connection.ShouldNotBe(0);
            _handle = GCHandle.Alloc(this);
            _ = g_dbus_connection_add_filter(_connection, &Filter, GCHandle.ToIntPtr(_handle), 0);
            nint name = g_variant_parse(0, "('org.kde.ksmserver', uint32 0)", 0, 0, 0);
            nint owned = g_dbus_connection_call_sync(_connection, "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RequestName", name, 0, 0, 5000, 0, 0);
            owned.ShouldNotBe(0);
            g_variant_unref(owned);
        }

        [UnmanagedCallersOnly]
        private static nint Filter(nint connection, nint message, int isIncoming, nint data)
        {
            FakeSessionManager self = (FakeSessionManager)GCHandle.FromIntPtr(data).Target!;
            if (isIncoming == 0 || Marshal.PtrToStringUTF8(g_dbus_message_get_member(message)) != "isShuttingDown"
                || Marshal.PtrToStringUTF8(g_dbus_message_get_path(message)) != "/KSMServer"
                || Marshal.PtrToStringUTF8(g_dbus_message_get_interface(message)) != "org.kde.KSMServerInterface")
            {
                return message;
            }

            nint reply = g_dbus_message_new_method_reply(message);
            g_dbus_message_set_body(reply, g_variant_parse(0, self._isShuttingDown ? "(true,)" : "(false,)", 0, 0, 0));
            _ = g_dbus_connection_send_message(connection, reply, 0, 0, 0);
            g_object_unref(reply);
            g_object_unref(message);
            return 0;
        }

        public void Dispose()
        {
            _ = g_dbus_connection_close_sync(_connection, 0, 0);
            g_object_unref(_connection);

            // Its handle stays: a message on its way may still ask for it.
        }

        [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint g_dbus_connection_new_for_address_sync(string address, int flags, nint observer, nint cancellable, nint error);

        [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint g_dbus_connection_call_sync(
            nint connection, string busName, string path, string name, string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint error);

        [LibraryImport(Gio)]
        private static partial uint g_dbus_connection_add_filter(nint connection, delegate* unmanaged<nint, nint, int, nint, nint> filter, nint data, nint free);

        [LibraryImport(Gio)]
        private static partial int g_dbus_connection_close_sync(nint connection, nint cancellable, nint error);

        [LibraryImport(Gio)]
        private static partial int g_dbus_connection_send_message(nint connection, nint message, int flags, nint serial, nint error);

        [LibraryImport(Gio)]
        private static partial nint g_dbus_message_get_member(nint message);

        [LibraryImport(Gio)]
        private static partial nint g_dbus_message_get_path(nint message);

        [LibraryImport(Gio)]
        private static partial nint g_dbus_message_get_interface(nint message);

        [LibraryImport(Gio)]
        private static partial nint g_dbus_message_new_method_reply(nint message);

        [LibraryImport(Gio)]
        private static partial void g_dbus_message_set_body(nint message, nint body);

        [LibraryImport(GLib, StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint g_variant_parse(nint type, string text, nint limit, nint end, nint error);

        [LibraryImport(GLib)]
        private static partial void g_variant_unref(nint value);

        [LibraryImport("libgobject-2.0.so.0")]
        private static partial void g_object_unref(nint instance);
    }
}
