using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// The face of a button drawn as a link (DQ-101; docs/design/Details.dc.html, "The Why link"): its words in
/// <c>link</c>, underlined; hovered or pressed, <c>link-hover</c> and a 2 px underline. It is the content of a
/// <see cref="ContentButton"/> of the <see cref="ButtonVariant.Link"/> variant, whose native button draws the focus ring
/// and no wash. GTK draws a text underline from the font, 1 px at this size, so the underline is drawn here.
/// </summary>
public sealed class LinkFace : Grid
{
    // The two inks, each bound once to its role, so a state change picks one and a theme change follows both.
    private static readonly BindableProperty RestInkProperty = BindableProperty.Create(
        "RestInk", typeof(Color), typeof(LinkFace), propertyChanged: (face, _, _) => ((LinkFace)face).Apply());

    private static readonly BindableProperty HoverInkProperty = BindableProperty.Create(
        "HoverInk", typeof(Color), typeof(LinkFace), propertyChanged: (face, _, _) => ((LinkFace)face).Apply());

    private ContentButton? _button;

    public LinkFace(string textStyle = TextStyles.Caption)
        : this(textStyle, new Label())
    {
    }

    /// <param name="words">What its words are drawn in: a text that can be selected with what is around it (feature 0048).</param>
    internal LinkFace(string textStyle, Label words)
    {
        SetDynamicResource(RestInkProperty, "Color.Link");
        SetDynamicResource(HoverInkProperty, "Color.LinkHover");
        Words = words;
        Words.VerticalOptions = LayoutOptions.Center;
        Words.SetDynamicResource(StyleProperty, textStyle);
        Underline = new BoxView
        {
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, Metrics.Link.UnderlineLift),
            InputTransparent = true,
        };
        AutomationProperties.SetIsInAccessibleTree(Underline, false);
        Add(Words);
        Add(Underline);
        Apply();
    }

    /// <summary>The words.</summary>
    public Label Words { get; }

    /// <summary>The drawn underline.</summary>
    public BoxView Underline { get; }

    public string Text
    {
        get => Words.Text;
        set => Words.Text = value;
    }

    protected override void OnParentSet()
    {
        base.OnParentSet();
        if (_button is not null)
        {
            _button.PropertyChanged -= OnButtonChanged;
        }

        _button = Parent as ContentButton;
        if (_button is not null)
        {
            _button.PropertyChanged += OnButtonChanged;
        }

        Apply();
    }

    private void OnButtonChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ContentButton.PointerState))
        {
            Apply();
        }
    }

    // Pressed is drawn as hover (DQ-101).
    private void Apply()
    {
        if (Words is null || Underline is null)
        {
            return;
        }

        bool hovered = _button is { PointerState: not ButtonPointerState.Rest };
        Color? ink = (Color?)GetValue(hovered ? HoverInkProperty : RestInkProperty);
        Words.TextColor = ink;
        Underline.Color = ink;
        Underline.HeightRequest = hovered ? Metrics.Link.UnderlineHover : Metrics.Link.UnderlineRest;
    }
}
