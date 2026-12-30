using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>A link of a label's text: which one, the words that are it, and where they are in the text.</summary>
internal sealed record ReplyLink(TextLink Link, string Text, TextPart Part)
{
    /// <summary>Its name alone: a log or an exception must never hold a reply's text.</summary>
    public override string ToString() => nameof(ReplyLink);
}

/// <summary>
/// The links of one label, over it and as large (feature 0041, AC-14). The label draws them and takes the pointer, so that its text is selected as ever; this has a
/// stop for the keyboard on each, which a screen reader is told is a link, and nothing that is drawn but the focus ring. A layout of its own, after its label: GTK
/// goes through the stops of one layout from line to line, and a label with links on its first line would come between them.
/// </summary>
internal sealed class LinkStops : Layout
{
    /// <summary>What a stop that is no link's is called: it is hidden, and keeps nothing of a reply.</summary>
    public const string NoLink = "Link";

    private readonly SelectableLabel _label;
    private readonly List<ContentButton> _stops = [];
    private IReadOnlyList<ReplyLink> _links = [];
    private Action<TextLink, string>? _open;

    // The link the pointer is over; -1 for none.
    private int _over = -1;

    public LinkStops(SelectableLabel label)
    {
        _label = label;
        InputTransparent = true;
        IsVisible = false;
    }

    /// <summary>The stops of the links there are now, in their order.</summary>
    public IEnumerable<ContentButton> Shown => _stops.Take(_links.Count);

    /// <summary>Shows the links of what the label shows now, or none.</summary>
    public void Show(IReadOnlyList<ReplyLink> links, Action<TextLink, string>? open)
    {
        _links = links;
        _open = open;
        while (_stops.Count < links.Count)
        {
            int at = _stops.Count;
            ContentButton stop = new() { IsLink = true, Variant = ButtonVariant.Link, InputTransparent = true };
            // The view can be given another row before the click comes: the link is the one that was there when the key was pressed (D-34).
            (IReadOnlyList<ReplyLink> Links, Action<TextLink, string>? Open)? pressed = null;
            stop.KeyboardPressBegan += (_, _) => pressed = (_links, _open);
            stop.Clicked += (_, _) =>
            {
                (IReadOnlyList<ReplyLink> from, Action<TextLink, string>? openIt) = pressed ?? (_links, _open);
                pressed = null;
                Press(from, at, openIt);
            };
            Tooltip.SetIsLiteral(stop, true);
            _stops.Add(stop);
            Add(stop);
        }

        _over = -1;
        for (int index = 0; index < _stops.Count; index++)
        {
            bool isLink = index < links.Count;

            // The site of the link that was there goes before the stop is another's (feature 0047, G-S11).
            Tooltip.Presenter?.Forget(_stops[index]);
            Tooltip.SetText(_stops[index], isLink ? links[index].Link.Site : string.Empty);
            SemanticProperties.SetHint(_stops[index], isLink ? links[index].Link.Site : null);
            SemanticProperties.SetDescription(_stops[index], isLink ? ReplyTableFrame.Cut(links[index].Text) : NoLink);
            _stops[index].IsVisible = isLink;
            KeyboardFocus.SetShows(_stops[index], isLink ? links[index].Link : null);
        }

        IsVisible = links.Count > 0;
        _label.PressableParts = links.Count > 0 ? new Parts(this, links, open) : null;
        KeyboardFocus.SetShows(_label, links.Count > 0 ? links[0].Link : null);
        ((IView)this).InvalidateMeasure();
    }

    /// <summary>Whether the keyboard is on one of them.</summary>
    public bool HasFocus => ContentButton.KeyboardFocused is { } focused && ReferenceEquals(focused.Parent, this);

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    /// <summary>Shows where the link under the pointer leads, beside that link (feature 0047, G-S10).</summary>
    private void Over(int part)
    {
        if (Tooltip.Presenter is not { } tips || (part == _over && (part < 0 || !tips.HasMoved(_stops[part]))))
        {
            return;
        }

        if (_over >= 0)
        {
            tips.PointerOver(_stops[_over], false);
        }

        _over = part;
        if (part >= 0)
        {
            tips.PointerOver(_stops[part], true, tellsLeaving: false);
        }
    }

    private static void Press(IReadOnlyList<ReplyLink> links, int part, Action<TextLink, string>? open)
    {
        if (part >= 0 && part < links.Count)
        {
            // The dialog says it, and lies under it.
            Tooltip.Presenter?.Dismiss();
            open?.Invoke(links[part].Link, links[part].Text);
        }
    }

    /// <summary>The links as the pointer finds them. New for each text, so that a press that began on another one is known for what it is.</summary>
    private sealed class Parts(LinkStops stops, IReadOnlyList<ReplyLink> links, Action<TextLink, string>? open) : IPressableParts
    {
        public int PartAt(int index)
        {
            for (int part = 0; part < links.Count; part++)
            {
                (int start, int length) = links[part].Part;
                if (index >= start && index < start + length)
                {
                    return part;
                }
            }

            return -1;
        }

        public void Press(int part) => LinkStops.Press(links, part, open);

        public void Over(int part)
        {
            // What is said of a text that isn't there any more is of none of these links.
            if (ReferenceEquals(stops._label.PressableParts, this))
            {
                stops.Over(part);
            }
        }
    }

    private sealed class Manager(LinkStops view) : ILayoutManager
    {
        public Size Measure(double widthConstraint, double heightConstraint) =>
            new(double.IsInfinity(widthConstraint) ? 0 : widthConstraint, double.IsInfinity(heightConstraint) ? 0 : heightConstraint);

        public Size ArrangeChildren(Rect bounds)
        {
            TextPartBoxesRequest request = new(bounds.Width, [.. view._links.Select(link => link.Part)]);
            view._label.Handler?.Invoke(TextPartBoxesRequest.Command, request);
            for (int index = 0; index < view._links.Count; index++)
            {
                // Where the platform can't say, the ring is round the whole text: the stop is still its link's.
                Rect place = request.Boxes is { } boxes && index < boxes.Count
                    ? new Rect(bounds.X + boxes[index].X, bounds.Y + boxes[index].Y, boxes[index].Width, boxes[index].Height)
                    : bounds;
                Tooltip.SetUnder(view._stops[index], request.Lasts is { } lasts && index < lasts.Count
                    ? new Rect(bounds.X + lasts[index].X - place.X, 0, lasts[index].Width, bounds.Y + lasts[index].Y + lasts[index].Height - place.Y) : null);
                IView stop = view._stops[index];
                _ = stop.Measure(place.Width, place.Height);
                stop.Arrange(place);
            }

            return bounds.Size;
        }
    }
}
