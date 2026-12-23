using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Saffron.Contracts.Hosting;
using Saffron.Platform.Linux.Processes;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Startup;

namespace Saffron.App.Linux;

public sealed class Program : GtkMauiApplication
{
    private const int UsageExitCode = 2;

    // What a shell reports for a process a signal ended: 128 plus the signal's number.
    private const int SignalExitBase = 128;

    private const string FixtureIdSuffix = ".fixture";
    private const string StartupLockSuffix = ".startup.lock";
    private const string RuntimeDirectoryVariable = "XDG_RUNTIME_DIR";

    /// <summary>How long a launch waits for another launch that is still starting.</summary>
    private static readonly TimeSpan StartupPatience = TimeSpan.FromSeconds(15);

    private static LaunchOptions _options = new();
    private static MauiApp? _app;
    private static StartupLock? _startupLock;

    /// <summary>Whether the core-file limit was set when the process started. Said in the log once there is one (infosec F-8).</summary>
    internal static bool CoreFileLimitSet { get; private set; }

    public static int Main(string[] args)
    {
        // Before anything else, so every child inherits it: no core file of Saffron or of the git it runs (feature 0005,
        // Z2d-2), nor its environment in the system's journal (feature 0040, AC-13). Git can die with SIGBUS under a snapshot, and a
        // dump of it would hold file paths and content, and a connection's server has its values in its environment.
        CoreFileLimitSet = CoreFileLimit.SetToLeast();

        // ADR 0068, point 10: Saffron started by its own sandbox to scope a network run and exec bwrap. Before anything but
        // the core-file limit: the mode touches no GTK, no settings and no lock, and the process becomes bwrap.
        if (Saffron.Sandbox.ScopedExec.IsAsked(args))
        {
            return Saffron.Sandbox.ScopedExec.Run(args);
        }

        // Feature 0025, AC-6: Saffron started inside a run's sandbox as its registry forwarder, in place of the shell. As
        // above: before anything else, with a strict and pure argument check; it starts nothing but Saffron's shell.
        if (Saffron.Sandbox.RegistryForward.IsAsked(args))
        {
            return Saffron.Sandbox.RegistryForward.Run(args);
        }

        if (LaunchOptions.Parse(args, out string? error) is not { } options)
        {
            // The one place a console write is right: the process is refusing to start and there is no window.
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(LaunchOptions.Usage);
            return UsageExitCode;
        }

        if (options.FidelityFixture is { } fixture && !MauiProgram.IsKnownFixture(fixture))
        {
            Console.Error.WriteLine($"There is no fixture called {fixture} in this build.");
            return UsageExitCode;
        }

        _options = options;

        // GTK takes a window's class and (for a window that is not a GtkApplicationWindow) its Wayland app id
        // from the program name. Under `dotnet Saffron.dll` that would be "dotnet". Naming the program after
        // the application id is what lets a desktop find the desktop entry, and so the icon, for the window.
        // (GirCore resolves the native GLib only after its module is initialised; the backend does that later.)
        Program app = new();
        GLib.Module.Initialize();
        GLib.Functions.SetPrgname(app.ApplicationId);

        // One Saffron per session: a second launch brings the first one's window forward and ends. It must
        // never reach the first as an activation, which would build a second engine on the same database.
        Gio.Module.Initialize();
        string runtimeDirectory = Environment.GetEnvironmentVariable(RuntimeDirectoryVariable) is { Length: > 0 } directory ? directory : Path.GetTempPath();
        _startupLock = StartupLock.Acquire(Path.Combine(runtimeDirectory, app.ApplicationId + StartupLockSuffix), StartupPatience, TimeProvider.System);
        if (Gtk4SingleInstance.TryPresentRunningInstance(app.ApplicationId))
        {
            _startupLock?.Dispose();
            Console.Error.WriteLine("Saffron is already running; its window was brought forward.");
            return 0;
        }

        // GTK's own argument parser rejects options it does not know, so it is given none.
        // A signal that asks the app to end (the session logging out, a kill, Ctrl+C in a terminal) is a quit
        // like any other: working threads are paused and their processes killed before the process goes.
        // Without this the runtime would end the process with the provider's child still running and the
        // thread still marked working. SIGKILL cannot be caught: the next launch recovers that as a failure.
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, StopAndExit);
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, StopAndExit);
        using PosixSignalRegistration hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, StopAndExit);

        app.Run([]);

        // The window has closed: working threads are paused and the store is flushed before the process ends.
        _app?.Services.GetService<AppLifetime>()?.Stop();
        return 0;
    }

    /// <summary>
    /// The backend would otherwise write <c>~/.local/share/applications/&lt;application id&gt;.desktop</c> on every
    /// launch, pointing at whichever build ran last and at an icon by absolute path. Saffron never writes into
    /// the user's desktop configuration by itself: a package carries its own desktop entry, and a build run
    /// from <c>bin/</c> gets one from <c>scripts/dev/install-desktop-entry.sh</c> when the developer asks.
    /// </summary>
    protected override bool CreateDesktopEntry => false;

    private static void StopAndExit(PosixSignalContext context)
    {
        context.Cancel = true;
        _app?.Services.GetService<AppLifetime>()?.Stop();
        Environment.Exit(SignalExitBase + (int)SignalNumber(context.Signal));
    }

    private static int SignalNumber(PosixSignal signal) => signal switch
    {
        PosixSignal.SIGHUP => 1,
        PosixSignal.SIGINT => 2,
        _ => 15,
    };

    /// <summary>
    /// The channel's application id (ADR 0044): an installed Saffron and a dev build are two applications, each with its
    /// own single-instance check and start-up lock. A fixture runs under an application id of its own, so it can be
    /// looked at beside the real app and is never mistaken for it by the single-instance check.
    /// </summary>
    protected override string ApplicationId => _options.FidelityFixture is null ? AppIdentity.ApplicationId : AppIdentity.ApplicationId + FixtureIdSuffix;

    /// <summary>
    /// Called by the backend on every activation. The first builds the app; by then this process is the
    /// running instance, so the start-up lock is let go. Any later activation (one sent from outside, since a
    /// second launch of Saffron no longer sends one) gets the same app: there is never a second container,
    /// a second <see cref="AppLifetime"/> or a second engine in the process.
    /// </summary>
    protected override MauiApp CreateMauiApp()
    {
        _startupLock?.Dispose();
        _startupLock = null;
        return _app ??= MauiProgram.CreateMauiApp(_options);
    }
}
