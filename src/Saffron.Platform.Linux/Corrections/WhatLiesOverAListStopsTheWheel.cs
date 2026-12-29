using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Feature 0050, AC-13: a file's header stays at the top of the diff as a view of its own, over the list. GTK gives a wheel to the widget under the pointer and to those it is
/// in, and the list isn't one of them, so the diff stood still under a pointer that came to rest there. The view names the list, and this moves it as GTK's scrolled window
/// would (<see cref="EditorWheel"/>). A touchpad's fling doesn't go on after the fingers leave. Not a gap of the backend: MAUI has nothing for a wheel.
/// </summary>
public static class WhatLiesOverAListStopsTheWheel
{
    // Of its own: the mapper runs it when the handler is given its view.
    private const string MappingKey = "SaffronWheelOver";

    private static readonly OncePerInstance<Gtk.Widget> Attached = new();

    public static void Register(Func<BindableObject, View?> listOf) => ContentViewHandler.Mapper.AppendToMapping(MappingKey, (handler, view) =>
    {
        if (view is BindableObject over && listOf(over) is not null && handler.PlatformView is Gtk.Widget native && Attached.TryClaim(native))
        {
            Attach(native, () => listOf(over)?.Handler?.PlatformView as Gtk.ScrolledWindow);
        }
    });

    internal static void Attach(Gtk.Widget over, Func<Gtk.ScrolledWindow?> scroller)
    {
        Gtk.EventControllerScroll wheel = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.BothAxes);
        (double down, double across) = (0, 0);
        wheel.OnScroll += (from, args) =>
        {
            if (scroller() is not { } list)
            {
                return false;
            }

            // As GTK's: with Shift a wheel goes sideways.
            bool turned = args.Dx == 0 && (from.GetCurrentEventState() & Gdk.ModifierType.ShiftMask) != 0;
            Move(list.GetVadjustment(), turned ? 0 : args.Dy, from, ref down);
            Move(list.GetHadjustment(), turned ? args.Dy : args.Dx, from, ref across);
            return true;
        };
        over.AddController(wheel);
    }

    private static void Move(Gtk.Adjustment? adjustment, double delta, Gtk.EventControllerScroll wheel, ref double carried)
    {
        if (adjustment is null || delta == 0)
        {
            return;
        }

        EditorScrollUnit unit = wheel.GetUnit() == Gdk.ScrollUnit.Surface ? EditorScrollUnit.Surface : EditorScrollUnit.Wheel;
        EditorScrollStep step = EditorWheel.Next(adjustment.GetValue(), delta, unit, new EditorScrollRange(adjustment.GetLower(), adjustment.GetUpper(), adjustment.GetPageSize()), carried);
        carried = step.Carried;
        adjustment.SetValue(step.Value);
    }
}
