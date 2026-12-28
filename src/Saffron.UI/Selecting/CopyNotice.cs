using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Selecting;

/// <summary>
/// What a copy held that the user has to know (feature 0048, AC-4b; DQ-463), over the end of the place it was made in for a few seconds, or as long as the pointer is on it. It has
/// nothing to press and never takes the keyboard.
/// </summary>
public sealed class CopyNotice : Border
{
    public static readonly BindableProperty SelectionProperty = BindableProperty.Create(
        nameof(Selection), typeof(ThreadSelection), typeof(CopyNotice), propertyChanged: static (view, before, after) => ((CopyNotice)view).Follow((ThreadSelection?)before, (ThreadSelection?)after));

    private readonly Path _mark = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Label _words = new() { VerticalOptions = LayoutOptions.Center };

    public CopyNotice()
    {
        DesignId.SetId(this, "notice:copied");
        IsVisible = false;
        (HorizontalOptions, VerticalOptions) = (LayoutOptions.Center, LayoutOptions.End);
        (Margin, Padding) = (Metrics.TextSelection.NoticeMargin, Metrics.TextSelection.NoticePadding);
        StrokeThickness = Metrics.TextSelection.NoticeBorder;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.TextSelection.NoticeRadius };
        SetDynamicResource(BackgroundColorProperty, "Color.PanelBg");
        SetDynamicResource(StrokeProperty, "Color.BorderColor");
        Shadow shadow = new() { Offset = new Point(0, Metrics.Tooltip.ShadowOffsetY), Radius = (float)Metrics.Tooltip.ShadowBlur, Opacity = 1 };
        shadow.SetDynamicResource(Shadow.BrushProperty, "Color.PopShadow");
        Shadow = shadow;
        Icon.SetSize(_mark, Metrics.TextSelection.NoticeMark);
        Icon.SetStrokeWidth(_mark, Metrics.TextSelection.NoticeMarkStroke);
        AutomationProperties.SetIsInAccessibleTree(_mark, false);
        _words.SetDynamicResource(StyleProperty, TextStyles.RefusalWrap);
        _words.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Grid row = new() { ColumnSpacing = Metrics.TextSelection.NoticeGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
        row.Add(_mark);
        row.Add(_words, 1);
        Content = row;
        PointerGestureRecognizer pointer = new();
        pointer.PointerEntered += (_, _) => Selection?.PointAtNotice(true);
        pointer.PointerExited += (_, _) => Selection?.PointAtNotice(false);
        GestureRecognizers.Add(pointer);
    }

    public ThreadSelection? Selection
    {
        get => (ThreadSelection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    private void Follow(ThreadSelection? before, ThreadSelection? after)
    {
        before?.PropertyChanged -= OnChanged;

        // It isn't under the pointer any more, whatever the platform says of it.
        before?.PointAtNotice(false);
        after?.PropertyChanged += OnChanged;
        Show();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ThreadSelection.Notice))
        {
            Show();
        }
    }

    private void Show()
    {
        if (Selection is not { HasNotice: true } selection)
        {
            IsVisible = false;
            Selection?.PointAtNotice(false);
            return;
        }

        _words.Text = selection.Notice;
        Icon.SetData(_mark, selection.NoticeWarns ? IconPaths.Warn : IconPaths.Info);
        _mark.SetDynamicResource(Shape.StrokeProperty, selection.NoticeWarns ? "Color.Warn" : "Color.TextSecondary");
        IsVisible = true;
    }
}
