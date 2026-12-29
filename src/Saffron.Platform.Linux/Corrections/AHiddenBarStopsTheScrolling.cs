using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The owner's run of 2026-12-29: of 35 changed files the first 8 could be reached. MAUI's <c>ScrollBarVisibility.Never</c> says that no bar is drawn; the
/// backend gives GTK <c>GTK_POLICY_NEVER</c>, which says that the content decides the size: the scrolled window asks for all of its content's height, takes no
/// wheel, and has nothing to scroll. <c>GTK_POLICY_EXTERNAL</c> is what MAUI means. A way the view doesn't scroll keeps <c>NEVER</c>, so that its content is as
/// wide as it is. Delete when the backend maps <c>Never</c> so.
/// </summary>
public static class AHiddenBarStopsTheScrolling
{
    public static void Register()
    {
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.Orientation), Correct);
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.HorizontalScrollBarVisibility), Correct);
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.VerticalScrollBarVisibility), Correct);
    }

    private static void Correct(ScrollViewHandler handler, IScrollView view)
    {
        if (handler.PlatformView is not Gtk.ScrolledWindow scroller)
        {
            return;
        }

        scroller.GetPolicy(out Gtk.PolicyType across, out Gtk.PolicyType down);
        Gtk.PolicyType nowAcross = PolicyFor(across, view.HorizontalScrollBarVisibility, view.Orientation is ScrollOrientation.Horizontal or ScrollOrientation.Both);
        Gtk.PolicyType nowDown = PolicyFor(down, view.VerticalScrollBarVisibility, view.Orientation is ScrollOrientation.Vertical or ScrollOrientation.Both);
        if (nowAcross != across || nowDown != down)
        {
            scroller.SetPolicy(nowAcross, nowDown);
        }
    }

    /// <summary>What GTK is told for one way of a scroller. <paramref name="policy"/> is the backend's; it stands but for a way that scrolls with no bar.</summary>
    internal static Gtk.PolicyType PolicyFor(Gtk.PolicyType policy, ScrollBarVisibility bar, bool scrolls) =>
        scrolls && bar == ScrollBarVisibility.Never ? Gtk.PolicyType.External : policy;
}
