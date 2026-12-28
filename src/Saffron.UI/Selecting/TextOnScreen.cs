using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>A place in the text that a point of the list means.</summary>
/// <param name="On">The letter the point is on, for a word; the place itself beside the text.</param>
internal readonly record struct TextHit(SelectionEnd End, int On);

/// <summary>A label on the screen: what of it shows, and where it begins, both from the place's corner.</summary>
internal readonly record struct ShownText(PartLabel Text, Rect Shown, Point Origin);

/// <summary>Which letter is where: between a place's rows as they are drawn and the places in their content (feature 0048). It holds nothing.</summary>
internal sealed class TextOnScreen(TextSurface surface)
{
    public TextOnScreen(VirtualList list)
        : this(new TextSurface(list))
    {
    }

    /// <summary>The row at a height, and its view; the nearest when there is none.</summary>
    /// <param name="within">Only the rows of this part of the place.</param>
    public (TextRow Row, View View, TextArea Area)? RowAt(double y, TextArea? within = null)
    {
        if ((within ?? surface.AreaAt(new Point(0, y))) is not { } area)
        {
            return null;
        }

        // A list has rows past its edges too: what is there isn't under the pointer.
        Rect pane = area.Pane;
        y = Math.Clamp(y, pane.Top, Math.Max(pane.Top, pane.Bottom));
        (TextRow, View, TextArea)? nearest = null;
        double distance = double.PositiveInfinity;
        foreach ((TextRow row, View view) in area.Rows)
        {
            Rect bounds = area is ListArea ? surface.BoundsOf(view) : pane;
            double away = Outside(y, bounds.Top, bounds.Bottom);
            if (away < distance)
            {
                (nearest, distance) = ((row, view, area), away);
            }
        }

        return nearest;
    }

    /// <summary>What draws a row's text.</summary>
    public static IDrawsSelection? TextsOn(View view, TextArea area) => area is PageArea page ? page.Texts : view as IDrawsSelection;

    /// <summary>The place a point means. Over a row with no text, the end of the text before it or the start of the one after.</summary>
    public TextHit? At(Point point, ThreadSelection selection, TextArea? within = null)
    {
        if (RowAt(point.Y, within) is not { } found)
        {
            return null;
        }

        if (found.Row.HasText && TextsOn(found.View, found.Area) is { } drawn && In(found.Row, TextsOf(drawn), point) is { } hit)
        {
            return hit;
        }

        int index = selection.IndexOf(found.Row);
        int before = selection.NextWithText(index, -1);
        int after = before >= 0 ? -1 : selection.NextWithText(index, 1);
        return before >= 0 ? new TextHit(new SelectionEnd(selection.RowAt(before), TextPlace.End), 0)
            : after >= 0 ? new TextHit(new SelectionEnd(selection.RowAt(after), TextPlace.Start), 0)
            : null;
    }

    /// <summary>The place in a box that scrolls that a point means, however far outside of it.</summary>
    public TextHit? At(Point point, TextRow row, ISelectionBox box)
    {
        Rect pane = BoundsOf(box.Pane);
        Point within = new(Math.Clamp(point.X, pane.Left, pane.Right), Math.Clamp(point.Y, pane.Top, pane.Bottom));
        return In(row, Clipped(box, pane), within);
    }

    /// <summary>The labels of a row that show, each as far as it does.</summary>
    public IReadOnlyList<ShownText> TextsOf(IDrawsSelection view)
    {
        List<ShownText> shown = [];
        HashSet<SelectableLabel> boxed = [];
        foreach (ISelectionBox box in view.Boxes)
        {
            foreach (ShownText text in Clipped(box, BoundsOf(box.Pane)))
            {
                shown.Add(text);
            }

            boxed.UnionWith(box.Texts.Select(text => text.Label));
        }

        foreach (PartLabel text in view.Texts.Where(text => !boxed.Contains(text.Label)))
        {
            Rect bounds = BoundsOf(text.Label);
            shown.Add(new ShownText(text, bounds, bounds.Location));
        }

        shown.Sort(static (one, other) => one.Text.Part.CompareTo(other.Text.Part));
        return shown;
    }

    /// <summary>Where a view is, from the place's corner.</summary>
    public Rect BoundsOf(VisualElement view) => surface.BoundsOf(view);

    /// <summary>Where the place before a letter is drawn, from the place's corner: as high as its line.</summary>
    public static Rect? PlaceOf(ShownText text, int letter)
    {
        LetterPlaceRequest request = new(letter + text.Text.Before);
        text.Text.Label.Handler?.Invoke(LetterPlaceRequest.Command, request);
        return request.Place is { } place ? new Rect(text.Origin.X + place.X, text.Origin.Y + place.Y, place.Width, place.Height) : null;
    }

    /// <summary>The nearest of the labels, by height first, and the letter in it.</summary>
    public static TextHit? In(TextRow row, IReadOnlyList<ShownText> texts, Point point)
    {
        if (texts.Count == 0)
        {
            return null;
        }

        ShownText nearest = texts.MinBy(text => (Outside(point.Y, text.Shown.Top, text.Shown.Bottom), Outside(point.X, text.Shown.Left, text.Shown.Right)));
        return In(row, nearest, point);
    }

    /// <summary>The letter of one label that a point means.</summary>
    public static TextHit? In(TextRow row, ShownText text, Point point)
    {
        // Inside what shows of it, by a hair: the line under a cut one isn't there.
        double y = Math.Clamp(point.Y, text.Shown.Top, Math.Max(text.Shown.Top, text.Shown.Bottom - 0.5));
        LetterAtRequest request = new(point.X - text.Origin.X, y - text.Origin.Y);
        text.Text.Label.Handler?.Invoke(LetterAtRequest.Command, request);
        if (request.Letter is not { } letter)
        {
            return null;
        }

        letter = Math.Clamp(letter - text.Text.Before, 0, text.Text.Length);
        return new TextHit(new SelectionEnd(row, new TextPlace(text.Text.Part, letter)), request.On >= 0 ? Math.Clamp(request.On - text.Text.Before, 0, text.Text.Length) : letter);
    }

    private IReadOnlyList<ShownText> Clipped(ISelectionBox box, Rect pane) =>
    [
        .. box.Texts.Select(text => (Text: text, Bounds: BoundsOf(text.Label)))
            .Where(text => text.Bounds.IntersectsWith(pane))
            .Select(text => new ShownText(text.Text, text.Bounds.Intersect(pane), text.Bounds.Location)),
    ];

    public static double Outside(double at, double from, double to) => at < from ? from - at : at > to ? at - to : 0;
}
