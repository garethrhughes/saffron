using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Spike.UI;

namespace Spike.Linux;

/// <summary>Native handler: a MAUI placeholder view becomes GTK's own minimise / maximise / close buttons.</summary>
public sealed class WindowControlsHandler : GtkViewHandler<WindowControlsHost, Gtk.WindowControls>
{
    public WindowControlsHandler() : base(ViewMapper)
    {
    }

    protected override Gtk.WindowControls CreatePlatformView() => Gtk.WindowControls.New(Gtk.PackType.End);
}

/// <summary>
/// Follow-up spike: the app's own window decorations. SPIKE_DECO selects the route:
///   ssd          nothing (what the backend does today)
///   empty        a hidden widget as the title bar, set before the window is shown   (the recommended route)
///   late         the same, but set after the window is shown (the only moment the public lifecycle event offers)
///   headerbar    a stock Gtk.HeaderBar as the title bar (the "separate strip")
///   undecorated  gtk_window_set_decorated(false)
/// </summary>
public static class Decorations
{
    public static readonly string Mode = Env.Get("SPIKE_DECO", "ssd");
    static readonly HashSet<nint> Done = [];

    public static void Configure(MauiAppBuilder builder)
    {
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<WindowControlsHost, WindowControlsHandler>());

        // The backend creates the Gtk.Window, runs the window handler's mappers, then shows it, and only then raises
        // OnWindowCreated. A mapper addition is the one hook that runs before the window is realised.
        WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, _) =>
        {
            var window = handler.PlatformView;
            if (!Done.Add(window.Handle.DangerousGetHandle()))
                return;
            Harness.Log($"deco mode={Mode} applied before show (realized={window.GetRealized()})");
            switch (Mode)
            {
                case "empty":
                    window.SetTitlebar(HiddenBar());
                    break;
                case "headerbar":
                    window.SetTitlebar(Gtk.HeaderBar.New());
                    break;
                case "undecorated":
                    window.SetDecorated(false);
                    break;
            }
        });

        builder.ConfigureLifecycleEvents(events => events.AddGtk(gtk => gtk.OnWindowCreated(window =>
        {
            if (Mode == "late")
            {
                Harness.Log($"deco mode=late applied after show (realized={window.GetRealized()})");
                window.SetTitlebar(HiddenBar());
            }
        })));
    }

    static Gtk.Widget HiddenBar()
    {
        var bar = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        bar.SetVisible(false);
        return bar;
    }

    /// <summary>The design's colours on GTK's window buttons.</summary>
    public static void StyleControls()
    {
        string ink = Hex("title-ink"), hover = Hex("surface-raised"), danger = Hex("danger");
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString($$"""
            windowcontrols { border-spacing: 4px; }
            windowcontrols button { background: none; box-shadow: none; border: none; color: {{ink}}; min-width: 28px; min-height: 28px; padding: 0; margin: 0; border-radius: 8px; }
            windowcontrols button image { background: none; box-shadow: none; color: {{ink}}; }
            windowcontrols button:hover { background-color: {{hover}}; }
            windowcontrols button.close:hover { background-color: {{danger}}; }
            windowcontrols button.close:hover image { color: #ffffff; }
            """);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 20);
    }

    static string Hex(string role)
    {
        var c = Palette.Get(role);
        return $"#{(int)Math.Round(c.Red * 255):x2}{(int)Math.Round(c.Green * 255):x2}{(int)Math.Round(c.Blue * 255):x2}";
    }

    /// <summary>
    /// Makes a MAUI element's native widget behave like a title bar: drag to move, double-click to maximise,
    /// right-click for the window menu. This is what Gtk.WindowHandle does, done with controllers so the MAUI
    /// widget tree is left as it is. Presses that land on an interactive child are left alone.
    /// </summary>
    public static void AttachDragRegion(Gtk.Widget region, Gtk.Window window, Func<Gtk.Widget, bool> isInteractive, string name)
    {
        bool OnInteractive(double x, double y)
        {
            // Presses outside the region's own box were seen arriving here (the header got a press at the window's
            // right edge, 400 px below it), so the box is checked explicitly.
            if (x < 0 || y < 0 || x >= region.GetWidth() || y >= region.GetHeight())
                return true;
            for (var hit = region.Pick(x, y, Gtk.PickFlags.Default); hit != null && hit != region; hit = hit.GetParent())
                if (isInteractive(hit))
                    return true;
            return false;
        }

        var click = Gtk.GestureClick.New();
        click.SetButton(0);
        click.OnPressed += (gesture, args) =>
        {
            if (OnInteractive(args.X, args.Y))
                return;
            uint button = gesture.GetCurrentButton();
            if (button == 3 && window.GetSurface() is Gdk.Toplevel toplevel && gesture.GetCurrentEvent() is { } e)
            {
                bool shown = toplevel.ShowWindowMenu(e);
                Harness.Log($"drag-region {name}: right-click, show_window_menu returned {shown}");
                gesture.SetState(Gtk.EventSequenceState.Claimed);
            }
            else if (button == 1 && args.NPress == 2)
            {
                Harness.Log($"drag-region {name}: double-click, toggling maximise");
                region.ActivateAction("window.toggle-maximized", null);
                gesture.SetState(Gtk.EventSequenceState.Claimed);
            }
        };
        region.AddController(click);

        var drag = Gtk.GestureDrag.New();
        drag.SetButton(1);
        bool moving = false, blocked = false;
        drag.OnDragBegin += (_, args) =>
        {
            moving = false;
            blocked = OnInteractive(args.StartX, args.StartY);
        };
        drag.OnDragUpdate += (gesture, args) =>
        {
            if (moving || blocked || Math.Abs(args.OffsetX) + Math.Abs(args.OffsetY) < 8)
                return;
            if (window.GetSurface() is not Gdk.Toplevel toplevel || gesture.GetDevice() is not { } device)
                return;
            gesture.GetStartPoint(out double sx, out double sy);
            region.TranslateCoordinates(window, sx, sy, out double wx, out double wy);
            window.GetSurfaceTransform(out double nx, out double ny);
            moving = true;
            Harness.Log($"drag-region {name}: begin_move at surface {wx + nx:F0},{wy + ny:F0}");
            gesture.SetState(Gtk.EventSequenceState.Claimed);
            toplevel.BeginMove(device, 1, wx + nx, wy + ny, gesture.GetCurrentEventTime());
        };
        region.AddController(drag);
    }

    /// <summary>Wires the shell page for the decoration tests and logs what the driver needs to see.</summary>
    public static void Attach(Page page)
    {
        if ((page.Handler?.PlatformView as Gtk.Widget)?.GetRoot() is not Gtk.Window window)
            return;
        var byId = new Dictionary<string, VisualElement>();
        foreach (var element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
            if (element is VisualElement ve && Design.GetId(ve) is { } id)
                byId[id] = ve;

        var interactive = new HashSet<Gtk.Widget>();
        foreach (var (id, ve) in byId)
        {
            if (!id.StartsWith("button:", StringComparison.Ordinal) && id != "window-controls")
                continue;
            if (ve.Handler?.PlatformView is Gtk.Widget native)
                interactive.Add(native);
            if (ve is View view && id != "window-controls")
            {
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => Harness.Log($"tap {id}");
                view.GestureRecognizers.Add(tap);
            }
        }

        if (SpikeOptions.OwnDecorations)
        {
            foreach (var id in new[] { "header", "nav:Destinations", "p:Workspace" })
                if (byId.TryGetValue(id, out var ve) && ve.Handler?.PlatformView is Gtk.Widget native)
                    AttachDragRegion(native, window, interactive.Contains, id);
            if (Env.Get("SPIKE_DECO_STYLE", "0") == "1")
                StyleControls();
            if (Env.Get("SPIKE_DECO_LAYOUT", "") is { Length: > 0 } layout)
                Gtk.Settings.GetDefault()!.GtkDecorationLayout = layout;
        }

        window.OnCloseRequest += (_, _) =>
        {
            Harness.Log("close-request");
            return false;
        };

        var settings = Gtk.Settings.GetDefault()!;
        var display = Gdk.Display.GetDefault()!;
        Harness.Log($"deco facts: display={display.GetType().Name} composited={display.IsComposited()} rgba={display.IsRgba()} " +
                    $"decorated={window.GetDecorated()} titlebar={window.GetTitlebar()?.GetType().Name ?? "none"} " +
                    $"cssClasses=[{string.Join(",", window.GetCssClasses())}] gtk-decoration-layout='{settings.GtkDecorationLayout}' " +
                    $"gtk-titlebar-double-click='{settings.GtkTitlebarDoubleClick}' gtk-titlebar-right-click='{settings.GtkTitlebarRightClick}'");

        double px = -1, py = -1;
        var motion = Gtk.EventControllerMotion.New();
        motion.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        motion.OnMotion += (_, args) => { px = args.X; py = args.Y; };
        motion.OnLeave += (_, _) => { px = -1; py = -1; };
        window.AddController(motion);

        // Command channel for the drivers: one line written to <out>/cmd.
        string commandFile = Path.Combine(Harness.OutDir, "cmd");
        var controls = byId.TryGetValue("window-controls", out var host) ? host.Handler?.PlatformView as Gtk.WindowControls : null;
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            if (!File.Exists(commandFile))
                return true;
            string command = File.ReadAllText(commandFile).Trim();
            File.Delete(commandFile);
            var parts = command.Split(' ', 2);
            if (parts[0] == "control" && controls != null)
            {
                bool hit = false;
                for (var child = controls.GetFirstChild(); child != null; child = child.GetNextSibling())
                    if (child is Gtk.Button button && button.HasCssClass(parts[1]))
                    {
                        Harness.Log($"command: activating window control '{parts[1]}'");
                        button.Activate();
                        hit = true;
                    }
                if (!hit)
                    Harness.Log($"command: no window control '{parts[1]}'");
            }
            else if (parts[0] == "layout")
            {
                settings.GtkDecorationLayout = parts[1];
                Harness.Log($"command: gtk-decoration-layout='{parts[1]}'");
            }
            else if (parts[0] == "controls?" && controls != null)
            {
                var names = new List<string>();
                for (var child = controls.GetFirstChild(); child != null; child = child.GetNextSibling())
                    names.Add(string.Join(".", child.GetCssClasses()) + $"@{child.GetAllocatedWidth()}x{child.GetAllocatedHeight()}");
                Harness.Log($"command: controls [{string.Join(" ", names)}] allocated {controls.GetAllocatedWidth()}x{controls.GetAllocatedHeight()} empty={controls.GetEmpty()}");
            }
            return true;
        });

        string last = "";
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(40), () =>
        {
            var surface = window.GetSurface();
            var state = surface is Gdk.Toplevel toplevel ? toplevel.GetState().ToString() : "?";
            string cursor = window.GetCursor()?.GetName() ?? surface?.GetCursor()?.GetName() ?? "default";
            window.GetSurfaceTransform(out double nx, out double ny);
            string status = $"status pointer={px:F0},{py:F0} cursor={cursor} state=[{state}] window={window.GetWidth()}x{window.GetHeight()} " +
                            $"surface={surface?.GetWidth()}x{surface?.GetHeight()} surfaceOffset={nx:F0},{ny:F0} active={window.IsActive} maximized={window.IsMaximized()}";
            if (status != last)
                Harness.Log(status);
            last = status;
            return true;
        });
    }
}
