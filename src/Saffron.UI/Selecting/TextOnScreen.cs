using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>A place in the text that a point of the list means.</summary>
/// <param name="On">The letter the point is on, for a word; the place itself beside the text.</param>
internal readonly record struct TextHit(SelectionEnd End, int On);

/// <summary>A label on the screen: what of it shows, and where it begins, both from the list's corner.</summary>
internal readonly record struct ShownText(PartLabel Text, Rect Shown, Point Origin);

/// <summary>Which letter is where: between a list's rows as they are drawn and the places in their content (feature 0048). It holds nothing.</summary>
internal sealed class TextOnScreen(VirtualList list)
{
    /// <summary>The row at a height of the list, and its view; the nearest when there is none.</summary>
    public (TranscriptRow Row, View View)? RowAt(double y)
    {
        (TranscriptRow, View)? nearest = null;
        double distance = double.PositiveInfinity;
        foreach ((_, View view) in list.RealisedRows)
        {
            double top = view.Y - list.ScrollY;
            double away = Outside(y, top, top + view.Height);
            if (away < distance && view.BindingContext is TranscriptRow row)
            {
                (nearest, distance) = ((row, view), away);
            }
        }

        return nearest;
    }

    /// <summary>The place a point means. Over a row with no text, the end of the text before it or the start of the one after.</summary>
    public TextHit? At(Point point, ThreadSelection selection)
    {
        if (RowAt(point.Y) is not { } found)
        {
            return null;
        }

        if (found.Row.HasText && found.View is IDrawsSelection drawn && In(found.Row, TextsOf(drawn), point) is { } hit)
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
    public TextHit? At(Point point, TranscriptRow row, ISelectionBox box)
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

    /// <summary>Where a view is, from the list's corner.</summary>
    public Rect BoundsOf(VisualElement view)
    {
        (double x, double y) = (view.X + view.TranslationX, view.Y + view.TranslationY);
        for (Element? at = view.Parent; at is VisualElement parent; at = parent.Parent)
        {
            if (parent is ScrollView scrolled)
            {
                (x, y) = (x - scrolled.ScrollX, y - scrolled.ScrollY);
            }

            if (ReferenceEquals(parent, list))
            {
                break;
            }

            (x, y) = (x + parent.X + parent.TranslationX, y + parent.Y + parent.TranslationY);
        }

        return new Rect(x, y, view.Width, view.Height);
    }

    /// <summary>Where the place before a letter is drawn, from the list's corner: as high as its line.</summary>
    public static Rect? PlaceOf(ShownText text, int letter)
    {
        LetterPlaceRequest request = new(letter);
        text.Text.Label.Handler?.Invoke(LetterPlaceRequest.Command, request);
        return request.Place is { } place ? new Rect(text.Origin.X + place.X, text.Origin.Y + place.Y, place.Width, place.Height) : null;
    }

    /// <summary>The nearest of the labels, by height first, and the letter in it.</summary>
    public static TextHit? In(TranscriptRow row, IReadOnlyList<ShownText> texts, Point point)
    {
        if (texts.Count == 0)
        {
            return null;
        }

        ShownText nearest = texts.MinBy(text => (Outside(point.Y, text.Shown.Top, text.Shown.Bottom), Outside(point.X, text.Shown.Left, text.Shown.Right)));
        return In(row, nearest, point);
    }

    /// <summary>The letter of one label that a point means.</summary>
    public static TextHit? In(TranscriptRow row, ShownText text, Point point)
    {
        // Inside what shows of it, by a hair: the line under a cut one isn't there.
        double y = Math.Clamp(point.Y, text.Shown.Top, Math.Max(text.Shown.Top, text.Shown.Bottom - 0.5));
        LetterAtRequest request = new(point.X - text.Origin.X, y - text.Origin.Y);
        text.Text.Label.Handler?.Invoke(LetterAtRequest.Command, request);
        if (request.Letter is not { } letter)
        {
            return null;
        }

        letter = Math.Min(letter, text.Text.Length);
        return new TextHit(new SelectionEnd(row, new TextPlace(text.Text.Part, letter)), request.On >= 0 ? Math.Min(request.On, text.Text.Length) : letter);
    }

    private IReadOnlyList<ShownText> Clipped(ISelectionBox box, Rect pane) =>
    [
        .. box.Texts.Select(text => (Text: text, Bounds: BoundsOf(text.Label)))
            .Where(text => text.Bounds.IntersectsWith(pane))
            .Select(text => new ShownText(text.Text, text.Bounds.Intersect(pane), text.Bounds.Location)),
    ];

    private static double Outside(double at, double from, double to) => at < from ? from - at : at > to ? at - to : 0;
}
