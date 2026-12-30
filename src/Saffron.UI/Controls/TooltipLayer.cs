using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// Draws the window's tooltip (DQ-92, frame Details) over everything else: the name, then the keys 10 px after it in
/// Geist Mono 11 <c>text-secondary</c>. It lies over the whole window and takes no input, so nothing under it moves or
/// stops working. Put it last in the window's root grid, spanning it; it follows <see cref="Tooltip.Presenter"/>.
/// </summary>
public sealed class TooltipLayer : Grid
{
    private readonly Label _name;

    // Of its own: GTK takes a font given to a label in use only after it was measured.
    private readonly Label _site;
    private readonly Label _keys;
    private TooltipPresenter? _presenter;

    public TooltipLayer()
    {
        InputTransparent = true;
        CascadeInputTransparent = true;
        // A long name (a path has no spaces) breaks at any character once it reaches the tooltip's width (L-3).
        _name = new Label { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.CharacterWrap };
        _name.SetDynamicResource(StyleProperty, TextStyles.Tooltip);
        _name.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _site = new Label { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.CharacterWrap, IsVisible = false, StyleClass = [ControlClasses.NoHyphens] };
        _site.SetDynamicResource(StyleProperty, TextStyles.TooltipSite);
        _site.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _keys = new Label { VerticalOptions = LayoutOptions.Center };
        _keys.SetDynamicResource(StyleProperty, TextStyles.Mono11);
        _keys.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        Shadow shadow = new() { Offset = new Point(0, Metrics.Tooltip.ShadowOffsetY), Radius = (float)Metrics.Tooltip.ShadowBlur, Opacity = 1 };
        shadow.SetDynamicResource(Shadow.BrushProperty, "Color.PopShadow");
        Surface = new Border
        {
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            StrokeThickness = Metrics.Tooltip.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Tooltip.Radius },
            Padding = Metrics.Tooltip.Padding,
            Shadow = shadow,
            Content = new HorizontalStackLayout { Spacing = Metrics.Tooltip.KeysGap, Children = { _name, _site, _keys } },
        };
        // A screen reader has the name and the keys from the control itself (its name and its key shortcuts), so the
        // drawn copy is kept out of the accessible tree.
        AutomationProperties.SetIsInAccessibleTree(Surface, false);
        AutomationProperties.SetExcludedWithChildren(Surface, true);
        Surface.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        Surface.SetDynamicResource(BackgroundColorProperty, "Color.PanelBg");
        Surface.SizeChanged += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        DesignId.SetId(Surface, "div:tooltip");
        Children.Add(Surface);
    }

    /// <summary>The drawn tooltip, for the fidelity check.</summary>
    public Border Surface { get; }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        Tooltip.PresenterChanged -= Follow;
        if (Handler is not null)
        {
            Tooltip.PresenterChanged += Follow;
        }

        Follow();
    }

    private void Follow()
    {
        if (_presenter is not null)
        {
            _presenter.Changed -= Show;
        }

        _presenter = Handler is null ? null : Tooltip.Presenter;
        if (_presenter is not null)
        {
            _presenter.Changed += Show;
        }

        Show();
    }

    private void Show()
    {
        if (_presenter?.Showing is not { } showing)
        {
            Surface.IsVisible = false;
            // Nothing of a reply stays in what isn't shown.
            _site.Text = string.Empty;
            return;
        }

        (Label name, Label other) = showing.IsLiteral ? (_site, _name) : (_name, _site);
        (name.IsVisible, other.IsVisible) = (true, false);
        Thickness padding = showing.IsLiteral ? Metrics.Tooltip.SitePadding : Metrics.Tooltip.Padding;
        Surface.Padding = padding;
        ((RoundRectangle)Surface.StrokeShape!).CornerRadius = showing.IsLiteral ? Metrics.Tooltip.SiteRadius : Metrics.Tooltip.Radius;
        name.Text = showing.Text;
        _keys.Text = showing.Keys;
        _keys.IsVisible = showing.HasKeys;
        name.WidthRequest = -1;
        Surface.IsVisible = true;
        if (Handler is not null)
        {
            double natural = ((IView)name).Measure(double.PositiveInfinity, double.PositiveInfinity).Width;
            double keys = showing.HasKeys ? ((IView)_keys).Measure(double.PositiveInfinity, double.PositiveInfinity).Width : 0;
            name.WidthRequest = NameWidth(natural, keys, padding.HorizontalThickness);
        }

        Place();
    }

    /// <summary>
    /// The name's width: its own while the tooltip fits <see cref="Metrics.Tooltip.MaxWidth"/> (-1), else what is left of
    /// that width beside the keys, where it wraps (infosec review of the third round, L-3).
    /// </summary>
    /// <param name="padding">What the tooltip keeps free at its two sides.</param>
    public static double NameWidth(double natural, double keys, double padding = 2 * Metrics.Tooltip.PaddingHorizontal)
    {
        double room = Metrics.Tooltip.MaxWidth - padding - (2 * Metrics.Tooltip.Border)
            - (keys > 0 ? keys + Metrics.Tooltip.KeysGap : 0);
        return natural > room ? room : -1;
    }

    /// <summary>
    /// Where <paramref name="anchor"/> is drawn in <paramref name="host"/>; null when it is not drawn there: it has no
    /// handler, is hidden or taken away, or is not under the host (infosec review of the third round, L-2).
    /// </summary>
    public static Rect? AnchorBox(VisualElement anchor, Element host) =>
        anchor.Handler is null || !TooltipPresenter.IsShown(anchor) ? null : PlaceIn(anchor, host);

    // The control's box, or what of it the tooltip stands under.
    private static Rect? PlaceIn(VisualElement anchor, Element host) =>
        PopoverPosition.BoxIn(anchor, host) is not { } box ? null
        : Tooltip.GetUnder(anchor) is { } under ? new Rect(box.X + under.X, box.Y + under.Y, under.Width, under.Height) : box;

    /// <summary>Whether something of <paramref name="anchor"/> is within every scroll view it is in.</summary>
    public static bool IsInView(VisualElement anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        for (Element? current = anchor.Parent; current is not null; current = current.Parent)
        {
            if (current is ScrollView scroll && PlaceIn(anchor, scroll) is { } box
                && (box.Right <= 0 || box.Bottom <= 0 || box.X >= scroll.Width || box.Y >= scroll.Height))
            {
                return false;
            }
        }

        return true;
    }

    private void Place()
    {
        if (_presenter?.Showing is not { } showing || Parent is not Element host)
        {
            return;
        }

        if (AnchorBox(showing.Anchor, host) is not { } anchor)
        {
            // Never left where the last control was: the surface goes, and the presenter with it (L-2).
            Surface.IsVisible = false;
            _presenter.AnchorLost(showing.Anchor);
            return;
        }

        // The keyboard's goes with its control: while that is scrolled out of what shows it, there is nothing to stand beside.
        Surface.IsVisible = IsInView(showing.Anchor);
        Point at = TooltipPlacement.Compute(anchor, new Size(Surface.Width, Surface.Height), new Size(Width, Height));
        Surface.TranslationX = at.X;
        Surface.TranslationY = at.Y;
    }
}
