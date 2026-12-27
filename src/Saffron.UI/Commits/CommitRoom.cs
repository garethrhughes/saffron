using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.UI.Design;

namespace Saffron.UI.Commits;

/// <summary>
/// What is between the Commit panel's header and its footer: the body that scrolls, and under it the strips (feature 0047, round B; code review, Major 3). The strips are
/// whole while the body keeps <see cref="Metrics.CommitPanel.BodyMinHeight"/>, which shows the message box, and scroll in themselves above that. Neither says that
/// anything was read: nothing in the panel waits for a line to have been in view.
/// </summary>
public sealed class CommitRoom : Layout
{
    /// <summary>The one that lays it out, for a test.</summary>
    internal ILayoutManager LayoutManager => field ??= CreateLayoutManager();

    /// <summary>How high strips of <paramref name="natural"/> are drawn in <paramref name="room"/>; in a room too low for the body's least, at most half of it.</summary>
    internal static double StripsHeightFor(double room, double natural) =>
        Math.Min(natural, Math.Max(room - Metrics.CommitPanel.BodyMinHeight, room / 2));

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private sealed class Manager(CommitRoom room) : ILayoutManager
    {
        private Size _measured;
        private double _strips;

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            StripBox strips = (StripBox)room[1];

            // Whole: what is scrolled on a fraction of a pixel leaves lines behind (the Linux platform's gap 31).
            double natural = strips.IsVisible ? Math.Ceiling(strips.NaturalHeight(widthConstraint)) : 0;
            _strips = double.IsInfinity(heightConstraint) ? natural : StripsHeightFor(heightConstraint, natural);
            if (strips.IsVisible)
            {
                _ = ((IView)strips).Measure(widthConstraint, _strips);
            }

            Size body = room[0].Measure(widthConstraint, Math.Max(0, heightConstraint - _strips));
            _measured = new Size(widthConstraint, double.IsInfinity(heightConstraint) ? body.Height + _strips : heightConstraint);
            return _measured;
        }

        public Size ArrangeChildren(Rect bounds)
        {
            // Given another height than it was measured in, the strips' share is another too.
            if (bounds.Size != _measured)
            {
                _ = Measure(bounds.Width, bounds.Height);
            }

            double top = Math.Floor(bounds.Height - _strips);
            room[0].Arrange(new Rect(bounds.X, bounds.Y, bounds.Width, top));
            if (room[1].Visibility == Visibility.Visible)
            {
                room[1].Arrange(new Rect(bounds.X, bounds.Y + top, bounds.Width, bounds.Height - top));
            }

            return bounds.Size;
        }
    }
}
