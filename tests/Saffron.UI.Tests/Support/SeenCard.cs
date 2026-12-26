using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;

namespace Saffron.UI.Tests.Support;

/// <summary>A card's view as the thread's list shows it, for a test that has no list: laid out, and the whole of it in view, as a button that allows answers nothing before.</summary>
internal static class SeenCard
{
    static SeenCard() => PopoverHeightTests.Prepare();

    public static View Show(View view)
    {
        LaidOut.Attach(view);
        Size size = ((IView)view).Measure(600, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, 600, size.Height));
        ((IWatchesTheView)view).InView((0, size.Height), scrolled: false, settling: false);
        return view;
    }
}
