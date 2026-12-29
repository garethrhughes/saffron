namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// One Saffron per session. The backend builds a whole new app, engine and window every time its
/// <c>Gio.Application</c> is activated, and GTK forwards a second launch to the first as exactly that
/// activation (the backend has no hook to stop it). So a launch first asks, as a launcher that never tries to
/// become the application itself, whether one is already running; if so it asks that one to present its
/// window through an action, which is not an activation, and the launch ends there.
/// </summary>
public static class Gtk4SingleInstance
{
    /// <summary>The action the running instance answers by presenting its window; the desktop decides whether that brings it to the front.</summary>
    public const string PresentAction = "present";

    /// <summary>
    /// True when an instance with <paramref name="applicationId"/> is already running on this session bus; it
    /// has then been asked to present its window. False when there is none, or no bus to ask on.
    /// </summary>
    public static bool TryPresentRunningInstance(string applicationId)
    {
        try
        {
            // A launcher only looks for the primary instance; registering fails when there is none. Let go of here, never left to the garbage
            // collector: GLib makes the first application of a process its default one, and never the next while the first is there. The
            // default was then this launcher, and none once it was collected, so the window's own application sent no notification and had
            // neither of its actions (feature 0049, AC-4).
            using Gio.Application launcher = Gio.Application.New(applicationId, Gio.ApplicationFlags.IsLauncher);
            if (!launcher.Register(null))
            {
                return false;
            }

            launcher.ActivateAction(PresentAction, null);
            launcher.GetDbusConnection()?.FlushSync(null);
            return true;
        }
        catch (GLib.GException)
        {
            return false;
        }
    }

    /// <summary>Makes this process's application answer <see cref="PresentAction"/> by presenting <paramref name="window"/>.</summary>
    public static void ServePresent(Gtk.Window window)
    {
        if (Gio.Application.GetDefault() is not { } application || application.LookupAction(PresentAction) is not null)
        {
            return;
        }

        Gio.SimpleAction present = Gio.SimpleAction.New(PresentAction, null);
        present.OnActivate += (_, _) => window.Present();
        application.AddAction(present);
    }
}
