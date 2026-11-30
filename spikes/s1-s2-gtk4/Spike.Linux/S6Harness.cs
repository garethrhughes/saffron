using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

/// <summary>S6 logging and native hooks: focus, clicks, the composer's key controller, key-to-paint cost, a command file.</summary>
public static class S6Harness
{
    public static void Attach(S6Page page)
    {
        if ((page.Handler?.PlatformView as Gtk.Widget)?.GetRoot() is not Gtk.Window window)
            return;
        page.Event += Harness.Log;

        var idByWidget = new Dictionary<nint, string>();
        foreach (var element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
            if (element is VisualElement ve && Design.GetId(ve) is { } id && ve.Handler?.PlatformView is Gtk.Widget native)
                idByWidget[native.Handle.DangerousGetHandle()] = id;

        string FocusId()
        {
            for (var widget = window.GetFocus(); widget != null; widget = widget.GetParent())
                if (idByWidget.TryGetValue(widget.Handle.DangerousGetHandle(), out var id))
                    return id;
            return window.GetFocus()?.GetType().Name ?? "none";
        }

        // Facts about each restyled native widget.
        foreach (var (id, view) in page.Controls)
        {
            if (view.Handler?.PlatformView is not Gtk.Widget native)
                continue;
            native.Measure(Gtk.Orientation.Horizontal, -1, out int minW, out int natW, out _, out _);
            native.Measure(Gtk.Orientation.Vertical, -1, out int minH, out int natH, out _, out _);
            Harness.Log($"native {id}: type={native.GetType().Name} classes=[{string.Join(",", native.GetCssClasses())}] focusable={native.GetFocusable()} canFocus={native.GetCanFocus()} " +
                        $"sensitive={native.GetSensitive()} role={((Gtk.Accessible)native).GetAccessibleRole()} min={minW}x{minH} natural={natW}x{natH} allocated={native.GetWidth()}x{native.GetHeight()}");
        }

        var textView = (Gtk.TextView)page.Composer.Handler!.PlatformView!;
        var scrolled = (Gtk.ScrolledWindow)page.ComposerScroll.Handler!.PlatformView!;
        scrolled.AddCssClass("sf-composer");
        var adj = scrolled.GetVadjustment()!;
        var composerBox = page.Controls.Count > 0 ? ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<Border>().First(b => Design.GetId(b) == "composer") : null;

        // Auto-size from the text view's own scroll extent. The MAUI-only route (measure the Editor in TextChanged)
        // misses multi-line pastes and leaves the view scrolled after it grows; see RESULT.md.
        if (S6Page.NativeAutoSize)
        {
            bool busy = false;
            void Resize()
            {
                if (busy)
                    return;
                busy = true;
                long t = Stopwatch.GetTimestamp();
                double width = page.ComposerScroll.Width > 0 ? page.ComposerScroll.Width : 638;
                // Through the handler, which clears the size request first; a bare gtk_widget_measure never shrinks.
                double natural = ((IView)page.Composer).Measure(width, double.PositiveInfinity).Height;
                page.SetComposerHeight(natural);
                if (natural <= S6Page.EditorMaxHeight + 0.5)
                {
                    // Everything fits: show it from the top. GTK scrolls to the caret before the box has grown.
                    if (adj.GetValue() != 0)
                        adj.SetValue(0);
                    page.Dispatcher.Dispatch(() => { if (adj.GetValue() != 0 && adj.GetUpper() <= adj.GetPageSize() + 0.5) adj.SetValue(0); });
                }
                page.AutoSizeCostMs.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                busy = false;
            }
            // GtkTextView lays out multi-line changes (a paste, clearing the text) lazily, so the height it reports inside
            // TextChanged can be the old one. Measure at once, then again on each of the next three frames.
            int pending = 0;
            page.Composer.TextChanged += (_, _) =>
            {
                Resize();
                if (pending == 0)
                    textView.AddTickCallback((_, _) =>
                    {
                        Resize();
                        return --pending > 0;
                    });
                pending = 3;
            };
            adj.OnChanged += (_, _) => Resize();
        }

        // Enter sends, Shift+Enter is a newline, Ctrl+Enter sends too. Capture phase, on the text view itself.
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        long keyAt = 0;
        keys.OnKeyPressed += (_, args) =>
        {
            keyAt = Stopwatch.GetTimestamp();
            bool shift = args.State.HasFlag(Gdk.ModifierType.ShiftMask), control = args.State.HasFlag(Gdk.ModifierType.ControlMask);
            if ((args.Keyval == 0xff0d || args.Keyval == 0xff8d) && !shift)
            {
                Harness.Log($"SEND{(control ? " (Ctrl+Enter)" : "")} text={Escape(page.Composer.Text)}");
                return true;
            }
            return false;
        };
        textView.AddController(keys);

        // Key press to the end of the next painted frame, and the frame's own duration.
        var keyToPaint = new List<double>();
        var frameMs = new List<double>();
        long frameStart = 0;
        bool textDirty = false;
        page.Composer.TextChanged += (_, _) => textDirty = true;
        var clock = textView.GetFrameClock()!;
        clock.OnBeforePaint += (_, _) => frameStart = Stopwatch.GetTimestamp();
        clock.OnAfterPaint += (_, _) =>
        {
            if (!textDirty)
                return;
            textDirty = false;
            frameMs.Add(Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds);
            if (keyAt != 0)
                keyToPaint.Add(Stopwatch.GetElapsedTime(keyAt).TotalMilliseconds);
        };

        string last = "";
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(40), () =>
        {
            string status = $"status focus={FocusId()} composerText={Escape(page.Composer.Text)} composerBox={composerBox?.Height:F2} scrollH={scrolled.GetHeight()} " +
                            $"textViewH={textView.GetHeight()} vadj={adj.GetValue():F0}/{adj.GetUpper():F0}/{adj.GetPageSize():F0} placeholder={page.ComposerPlaceholder.IsVisible} " +
                            $"entryText={page.Field.Text} entrySel={page.Field.CursorPosition}+{page.Field.SelectionLength}";
            if (status != last)
                Harness.Log(status);
            last = status;
            return true;
        });

        string commandFile = Path.Combine(Harness.OutDir, "cmd");
        page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            if (!File.Exists(commandFile))
                return true;
            string command = File.ReadAllText(commandFile).Trim();
            File.Delete(commandFile);
            switch (command)
            {
                case "clipboard-multiline":
                    Gdk.Display.GetDefault()!.GetClipboard().SetText("first pasted line\nsecond pasted line\nthird pasted line");
                    Harness.Log("command: clipboard set to three lines");
                    break;
                case "clear-composer":
                    page.Composer.Text = "";
                    page.AutoSizeCostMs.Clear();
                    keyToPaint.Clear();
                    frameMs.Clear();
                    Harness.Log("command: composer cleared, cost counters reset");
                    break;
                case "costs":
                    Harness.Log($"command: costs autosizeHandlerMs={Stat(page.AutoSizeCostMs)} frameMs={Stat(frameMs)} keyToPaintMs={Stat(keyToPaint)}");
                    break;
                case "css":
                    File.WriteAllText(Path.Combine(Harness.OutDir, "s6.css"), S6Chrome.Css);
                    break;
            }
            return true;
        });
    }

    static string Stat(List<double> values)
    {
        if (values.Count == 0)
            return "n=0";
        var sorted = values.Order().ToArray();
        double P(double p) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
        return FormattableString.Invariant($"n={sorted.Length},p50={P(0.5):F2},p95={P(0.95):F2},max={sorted[^1]:F2}");
    }

    static string Escape(string? text) => (text ?? "").Replace("\n", "\\n");
}
