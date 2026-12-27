using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// GTK scrolls what takes the keyboard into view, and of something higher than the view it shows the far end: Tab to a reply's table of a hundred rows went to
/// its last ones, past every link before them (feature 0041, AC-14). For the scroll view the head marks, the thread, this does it instead, by the same rule but for
/// what doesn't fit: that is shown from the side it was reached from, and stays where it is when it fills the view already.
/// Delete when GTK's viewport does so.
/// </summary>
public static class FocusScrollsPastWhatIsTall
{
    private static readonly OncePerInstance<Gtk.Widget> Told = new();
    private static readonly OncePerInstance<Gtk.Widget> Followed = new();

    /// <param name="marked">True for a scroll view the head opts in: the transcript.</param>
    public static void Register(Func<BindableObject, bool> marked) => ScrollViewHandler.Mapper.AppendToMapping("SaffronTallFocus", (handler, view) =>
    {
        if (view is BindableObject list && marked(list) && handler.PlatformView is Gtk.ScrolledWindow scroller && Told.TryClaim(scroller))
        {
            scroller.OnRealize += (_, _) => Follow(scroller);
        }
    });

    private static bool _staysPut;

    /// <summary>
    /// Gives the keyboard back to what had it before a dialog or a menu took it, and the thread stays where the user has it: they were reading there, and the keyboard was on
    /// something they had scrolled past (feature 0048, AC-6c). On the UI thread.
    /// </summary>
    public static bool StayingPut(Func<bool> givesBack)
    {
        ArgumentNullException.ThrowIfNull(givesBack);
        _staysPut = true;
        try
        {
            return givesBack();
        }
        finally
        {
            _staysPut = false;
        }
    }

    /// <summary>Where the view scrolls to. <paramref name="at"/> is where the top of what has the keyboard is in the view, <paramref name="size"/> its height.</summary>
    internal static double ValueFor(double value, double page, double at, double size)
    {
        double toItsStart = value + at;
        double toItsEnd = value + at + size - page;
        if (size > page)
        {
            return at > 0 ? toItsStart : at + size < page ? toItsEnd : value;
        }

        return at < 0 ? toItsStart : at + size > page ? toItsEnd : value;
    }

    private static void Follow(Gtk.ScrolledWindow scroller)
    {
        if (scroller.GetChild() is not Gtk.Viewport viewport || scroller.GetRoot() is not Gtk.Window window || !Followed.TryClaim(scroller))
        {
            return;
        }

        viewport.SetScrollToFocus(false);
        window.OnNotify += (_, args) =>
        {
            if (!_staysPut && args.Pspec.GetName() == Gtk.Window.FocusWidgetPropertyDefinition.UnmanagedName
                && window.GetFocus() is { } focused && focused.IsAncestor(viewport) && scroller.GetVadjustment() is { } adjustment
                && viewport.GetChild() is { } content && focused.ComputeBounds(content, out Graphene.Rect place))
            {
                // By its place in the content: in the view it is still where it was before a scroll that hasn't been drawn.
                double value = adjustment.GetValue();
                adjustment.SetValue(ValueFor(value, adjustment.GetPageSize(), place.GetY() - value, place.GetHeight()));
            }
        };
    }
}
