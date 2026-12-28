using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Selecting;

/// <summary>What a copy held that the user has to know (feature 0048, AC-4b), over the end of the place it was made in for a few seconds. It takes no press.</summary>
public sealed class CopyNotice : Border
{
    public static readonly BindableProperty SelectionProperty = BindableProperty.Create(
        nameof(Selection), typeof(ThreadSelection), typeof(CopyNotice), propertyChanged: static (view, before, after) => ((CopyNotice)view).Follow((ThreadSelection?)before, (ThreadSelection?)after));

    private readonly Label _words = new();

    public CopyNotice()
    {
        DesignId.SetId(this, "notice:copied");
        (IsVisible, InputTransparent) = (false, true);
        (HorizontalOptions, VerticalOptions) = (LayoutOptions.Center, LayoutOptions.End);
        (Margin, Padding) = (Metrics.TextSelection.NoticeMargin, Metrics.TextSelection.NoticePadding);
        StrokeThickness = Metrics.TextSelection.NoticeBorder;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.TextSelection.NoticeRadius };
        SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        SetDynamicResource(StrokeProperty, "Color.BorderColor");
        _words.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
        _words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        Content = _words;
    }

    public ThreadSelection? Selection
    {
        get => (ThreadSelection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    private void Follow(ThreadSelection? before, ThreadSelection? after)
    {
        before?.PropertyChanged -= OnChanged;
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
        _words.Text = Selection?.Notice ?? string.Empty;
        IsVisible = Selection is { HasNotice: true };
    }
}
