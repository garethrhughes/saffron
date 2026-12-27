using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Commits;

/// <summary>
/// The Commit panel's strips over its footer: the warnings, who the commit waits for and a refusal, each line whole (DQ-225). Lower than they are, it scrolls, with a bar
/// that stays. One stop for the keyboard before the buttons in it: the arrows, Page Up and Page Down, Home and End scroll it. UI thread only.
/// </summary>
[ContentProperty(nameof(Lines))]
public sealed class StripBox : Border, IHoldsStops
{
    private readonly Scroller _scroller;
    private double _natural;

    public StripBox()
    {
        StrokeThickness = 0;
        StyleClass = [ControlClasses.RingInside];
        _scroller = new Scroller(this) { Orientation = ScrollOrientation.Vertical, StyleClass = [ControlClasses.NoStop] };

        // The rule over the first strip, there also while that is scrolled away: it parts the strips from the body.
        BoxView rule = new() { HeightRequest = Metrics.CommitPanel.Rule, VerticalOptions = LayoutOptions.Start, InputTransparent = true };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");

        // Never the scroller's own colour, which GTK paints over what it scrolls.
        Grid ground = new() { Children = { _scroller, rule } };
        ground.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceAlt");
        Content = ground;
        AutomationProperties.SetIsInAccessibleTree(this, true);
        SemanticProperties.SetDescription(this, CommitSentences.StripsName);
        KeyboardStop.SetIsRead(this, true);
        KeyboardStop.SetKeys(this, HandleKey);
    }

    /// <summary>The strips, one under the other.</summary>
    public View? Lines
    {
        get => _scroller.Content;
        set => _scroller.Content = value;
    }

    /// <summary>A refusal's Why or its button can take the keyboard.</summary>
    public bool HoldsStops => Lines is IVisualTreeElement lines && Holds(lines);

    /// <summary>What the strips show through.</summary>
    internal FormScroll Pane => _scroller;

    /// <summary>Scrolls no more than shows <paramref name="strip"/>, now or once it has its place.</summary>
    public void Bring(VisualElement strip) => _scroller.Bring(strip, gap: 0);

    /// <summary>How high all of the strips are at <paramref name="width"/>.</summary>
    internal double NaturalHeight(double width) => _natural = Lines is IView lines ? lines.Measure(width, double.PositiveInfinity).Height : 0;

    private static bool Holds(IVisualTreeElement part) =>
        part is not VisualElement { IsVisible: false }
        && (part is ContentButton { IsEnabled: true } || part.GetVisualChildren().Any(Holds));

    private bool HandleKey(KeyChord chord)
    {
        double page = _scroller.Height;
        double last = _natural - page;
        if (last <= 0 || chord.Modifiers != KeyModifiers.None)
        {
            return false;
        }

        double from = _scroller.ScrollY;
        double? to = chord.Key switch
        {
            KeyboardStop.Up => from - Metrics.CommitPanel.StripStep,
            KeyboardStop.Down => from + Metrics.CommitPanel.StripStep,
            KeyboardStop.PageUp => from - page + Metrics.CommitPanel.StripStep,
            KeyboardStop.PageDown => from + page - Metrics.CommitPanel.StripStep,
            KeyboardStop.Home => 0,
            KeyboardStop.End => last,
            _ => null,
        };
        if (to is not double top)
        {
            return false;
        }

        _ = _scroller.ScrollToAsync(0, Math.Clamp(top, 0, last), animated: false);
        return true;
    }

    /// <summary>The backend measures a scroll view without what it holds: this one is as high as its strips, up to what it is given.</summary>
    private sealed class Scroller(StripBox box) : FormScroll, IHoldsStops
    {
        public bool HoldsStops => box.HoldsStops;

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            if (double.IsInfinity(widthConstraint))
            {
                return base.MeasureOverride(widthConstraint, heightConstraint);
            }

            // The bar's room is the padding at the right of every strip, so that no line is laid out anew when it comes.
            double natural = box.NaturalHeight(widthConstraint);
            _ = base.MeasureOverride(widthConstraint, heightConstraint);

            // What is in the strips changed, or this would not be measured: the platform asks again whether the keyboard comes through it.
            Handler?.UpdateValue(nameof(IHoldsStops.HoldsStops));
            return new Size(widthConstraint, Math.Min(natural, heightConstraint));
        }
    }
}
