using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Support;

/// <summary>A card's view as the thread's list shows it, for a test that has no list: laid out, and the whole of it in view, as a button that allows answers nothing before.</summary>
internal static class SeenCard
{
    static SeenCard() => PopoverHeightTests.Prepare();

    public static View Show(View view)
    {
        Size size = Lay(view);
        ((IWatchesTheView)view).InView((0, size.Height), scrolled: false, settling: false);

        // Long enough: what a moment is has tests of its own (CardSeenWholeTests).
        CardSight? sight = view.BindingContext switch
        {
            ApprovalCardRow row => row.Sight,
            QuestionCardRow row => row.Sight,
            _ => null,
        };
        Sighting[] boxes = [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ReadBox>().Where(box => box.IsVisible).Select(box => new Sighting(box.Pane.Width, box.ContentHeight, 0, box.ContentHeight))];
        sight?.Add(new Sighting(size.Width, size.Height, 0, size.Height), boxes);
        return view;
    }

    public static Size Lay(View view, double width = 600)
    {
        LaidOut.Attach(view);
        Size size = ((IView)view).Measure(width, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, width, size.Height));
        return size;
    }
}
