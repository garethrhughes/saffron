using Microsoft.Maui.Controls;
using Spike.UI;

namespace Spike.Linux;

/// <summary>Native hooks for the things MAUI has no API for: label selection and key events.</summary>
public static class ProbeHooks
{
    public static void Attach(ProbesPage page)
    {
        // Text selection: MAUI's Label has no property for it; GTK's label does.
        if (page.SelectableLabel.Handler?.PlatformView is Gtk.Label native)
        {
            native.SetSelectable(true);
            string last = "";
            page.Dispatcher.StartTimer(TimeSpan.FromMilliseconds(200), () =>
            {
                var state = native.GetSelectionBounds(out int start, out int end) ? $"{start}-{end}" : "none";
                if (state != last)
                    Harness.Log($"selection select:native {state}");
                last = state;
                return true;
            });
        }

        page.HookedEditor.TextChanged += (_, e) => Harness.Log($"text keys:editor-hooked {Escape(e.NewTextValue)}");
        page.StockEditor.TextChanged += (_, e) => Harness.Log($"text keys:editor-stock {Escape(e.NewTextValue)}");
        page.StockEditor.Completed += (_, _) => Harness.Log("completed keys:editor-stock");
        page.StockEntry.TextChanged += (_, e) => Harness.Log($"text keys:entry-stock {Escape(e.NewTextValue)}");
        page.StockEntry.Completed += (_, _) => Harness.Log("completed keys:entry-stock");

        // Keys: a capture-phase GTK key controller on the window sees every key before the focused widget.
        var hooked = page.HookedEditor.Handler?.PlatformView as Gtk.Widget;
        if ((page.Handler?.PlatformView as Gtk.Widget)?.GetRoot() is Gtk.Window window)
        {
            var controller = Gtk.EventControllerKey.New();
            controller.SetPropagationPhase(Gtk.PropagationPhase.Capture);
            controller.OnKeyPressed += (_, args) =>
            {
                var focus = window.GetFocus();
                bool shift = args.State.HasFlag(Gdk.ModifierType.ShiftMask);
                bool control = args.State.HasFlag(Gdk.ModifierType.ControlMask);
                bool inHooked = focus != null && hooked != null && (focus == hooked || focus.IsAncestor(hooked));
                Harness.Log($"key keyval=0x{args.Keyval:x} name={Gdk.Functions.KeyvalName(args.Keyval)} shift={shift} ctrl={control} focus={focus?.GetType().Name} inHooked={inHooked}");
                if (inHooked && !shift && !control && (args.Keyval == 0xff0d || args.Keyval == 0xff8d))
                {
                    Harness.Log($"SEND keys:editor-hooked {Escape(page.HookedEditor.Text)}");
                    return true; // swallow plain Enter: no newline is inserted
                }
                return false;
            };
            window.AddController(controller);
        }
    }

    static string Escape(string? text) => (text ?? "").Replace("\n", "\\n");
}
