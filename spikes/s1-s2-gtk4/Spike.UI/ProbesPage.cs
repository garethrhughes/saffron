using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Spike.UI;

/// <summary>
/// One isolated element per S1 question, black on white so a screenshot can be measured.
/// Stock MAUI properties only, except where an id says "fixed" (the Icon workaround).
/// </summary>
public sealed class ProbesPage : ContentPage
{
    static readonly Color Ink = Colors.Black;
    public const string Pangram = "Hamburgefonstiv 0123";
    public const string LongText = "Model calls behind a Provider interface that is far too long to fit";
    public const string Tracked = "WORKSPACE PROJECTS AGENTS IN THIS THREAD";
    public const string History = "M12 21a9 9 0 1 0-9-9|M3 5v7h7|M12 8v4l3 2";

    public Editor HookedEditor { get; } = new() { WidthRequest = 300, HeightRequest = 80, FontFamily = "Geist400", FontSize = 14 };
    public Editor StockEditor { get; } = new() { WidthRequest = 300, HeightRequest = 80, FontFamily = "Geist400", FontSize = 14 };
    public Entry StockEntry { get; } = new() { WidthRequest = 200, FontFamily = "Geist400", FontSize = 14 };
    public Label SelectableLabel { get; } = Id(new Label { Text = "Selectable text in a message, drag across me", FontFamily = "Geist400", FontSize = 16, TextColor = Ink }, "select:native");

    public ProbesPage()
    {
        BackgroundColor = Colors.White;
        var rows = new VerticalStackLayout { Spacing = 10, Padding = 16 };

        // A. Fonts: seven aliases, plus the 700 alias with FontAttributes.Bold.
        var fonts = new VerticalStackLayout { Spacing = 2 };
        foreach (var alias in new[] { "Geist400", "Geist500", "Geist600", "Geist700", "GeistMono400", "GeistMono500", "GeistMono600" })
            fonts.Add(Id(new Label { Text = Pangram, FontFamily = alias, FontSize = 32, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, $"font:{alias}"));
        fonts.Add(Id(new Label { Text = Pangram, FontFamily = "Geist700", FontAttributes = FontAttributes.Bold, FontSize = 32, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "font:Geist700+Bold"));

        // E. Line height: 1 line and 4 lines, naive (CSS number) and fixed (CSS number / 1.3).
        var lineHeights = new HorizontalStackLayout { Spacing = 12 };
        foreach (var (size, css) in new[] { (13d, 1.45), (14d, 1.6), (17d, 1.3) })
        {
            foreach (var (mode, factor) in new[] { ("naive", css), ("fixed", css / TextStyles.NaturalLineHeightEm) })
            {
                lineHeights.Add(Id(new Label { Text = "Line", FontFamily = "Geist400", FontSize = size, LineHeight = factor, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, $"lh:{mode}:{size}:{css}:1"));
                lineHeights.Add(Id(new Label { Text = "Line\nLine\nLine\nLine", FontFamily = "Geist400", FontSize = size, LineHeight = factor, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, $"lh:{mode}:{size}:{css}:4"));
            }
            lineHeights.Add(Id(new Label { Text = "Line", FontFamily = "Geist400", FontSize = size, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, $"lh:none:{size}:{css}:1"));
        }

        var top = new HorizontalStackLayout { Spacing = 24 };
        top.Add(fonts);
        top.Add(lineHeights);
        rows.Add(top);

        // B. Corner radii.
        var radii = new HorizontalStackLayout { Spacing = 12 };
        foreach (var r in new[] { 7, 8, 10, 12, 14, 999 })
            radii.Add(Id(new Border { WidthRequest = 80, HeightRequest = 40, StrokeThickness = 0, BackgroundColor = Ink, StrokeShape = new RoundRectangle { CornerRadius = r }, Content = new Grid { WidthRequest = 80, HeightRequest = 40 } }, $"radius:{r}"));
        radii.Add(Id(new Border { StrokeThickness = 1, Stroke = Ink, BackgroundColor = Colors.White, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Content = new Grid { WidthRequest = 78, HeightRequest = 38 } }, "radius:8-stroked"));
        rows.Add(radii);

        // C. Strokes, and dashes.
        var strokes = new HorizontalStackLayout { Spacing = 12 };
        Border Box(double thickness, double radius, string id, DoubleCollection? dash = null)
        {
            var border = new Border { StrokeThickness = thickness, Stroke = Ink, BackgroundColor = Colors.White, StrokeShape = new RoundRectangle { CornerRadius = radius }, Content = new Grid { WidthRequest = 56, HeightRequest = 36 } };
            if (dash != null) border.StrokeDashArray = dash;
            return Id(border, id);
        }
        strokes.Add(Box(1, 0, "stroke:border-1"));
        strokes.Add(Box(1.5, 0, "stroke:border-1.5"));
        strokes.Add(Box(2, 0, "stroke:border-2"));
        strokes.Add(Box(1.5, 8, "stroke:border-1.5-r8"));
        strokes.Add(Box(1, 0, "stroke:border-dash", [4, 3]));
        strokes.Add(Id(new Rectangle { WidthRequest = 60, HeightRequest = 40, Stroke = Ink, StrokeThickness = 1 }, "stroke:rect-1"));
        strokes.Add(Id(new Rectangle { WidthRequest = 60, HeightRequest = 40, Stroke = Ink, StrokeThickness = 1.5 }, "stroke:rect-1.5"));
        strokes.Add(Id(new Rectangle { WidthRequest = 60, HeightRequest = 40, Stroke = Ink, StrokeThickness = 1.5, RadiusX = 8, RadiusY = 8 }, "stroke:rect-1.5-r8"));
        strokes.Add(Id(new Rectangle { WidthRequest = 60, HeightRequest = 40, Stroke = Ink, StrokeThickness = 1, RadiusX = 8, RadiusY = 8, StrokeDashArray = [4, 3] }, "stroke:rect-dash"));
        strokes.Add(Id(new Ellipse { WidthRequest = 40, HeightRequest = 40, Stroke = Ink, StrokeThickness = 1.5 }, "stroke:ellipse-1.5"));
        strokes.Add(Id(new Ellipse { WidthRequest = 8, HeightRequest = 8, Stroke = Ink, StrokeThickness = 1.5, VerticalOptions = LayoutOptions.Center }, "stroke:ring-8"));
        strokes.Add(Id(new BoxView { WidthRequest = 60, HeightRequest = 1, Color = Ink, VerticalOptions = LayoutOptions.Center }, "stroke:box-1"));
        strokes.Add(Id(new BoxView { WidthRequest = 60, HeightRequest = 1.5, Color = Ink, VerticalOptions = LayoutOptions.Center }, "stroke:box-1.5"));
        strokes.Add(Id(new BoxView { WidthRequest = 60, HeightRequest = 1, Color = Ink, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 10.5, 0, 0) }, "stroke:box-1-at-half-px"));
        rows.Add(strokes);

        // D. Truncation.
        var trunc = new HorizontalStackLayout { Spacing = 12 };
        trunc.Add(Id(new Label { Text = LongText, WidthRequest = 200, LineBreakMode = LineBreakMode.TailTruncation, FontFamily = "Geist400", FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, "trunc:tail"));
        trunc.Add(Id(new Label { Text = LongText, WidthRequest = 200, LineBreakMode = LineBreakMode.NoWrap, FontFamily = "Geist400", FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, "trunc:nowrap"));
        trunc.Add(Id(new Label { Text = LongText + " " + LongText, WidthRequest = 200, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, FontFamily = "Geist400", FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, "trunc:maxlines-2"));
        trunc.Add(Id(new Label { Text = LongText, WidthRequest = 200, FontFamily = "Geist400", FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, "trunc:wrap"));
        trunc.Add(Id(new Label { Text = "workspace", TextTransform = TextTransform.Uppercase, FontFamily = "Geist400", FontSize = 13, TextColor = Ink, VerticalOptions = LayoutOptions.Start }, "transform:upper"));
        rows.Add(trunc);

        // F. Tracking.
        var tracking = new VerticalStackLayout { Spacing = 2 };
        tracking.Add(Id(new Label { Text = Tracked, FontFamily = "Geist600", FontSize = 12, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "track:0"));
        tracking.Add(Id(new Label { Text = Tracked, FontFamily = "Geist600", FontSize = 12, CharacterSpacing = 0.84, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "track:0.84"));
        tracking.Add(Id(new Label { Text = Tracked, FontFamily = "Geist600", FontSize = 12, CharacterSpacing = 3, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "track:3"));

        tracking.Add(Id(new Label { Text = Tracked, FontFamily = "Geist600", FontSize = 12, CharacterSpacing = 0.84, LineBreakMode = LineBreakMode.NoWrap, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "track:nowrap:0.84"));

        // G. Coloured spans in one label.
        var formatted = new FormattedString();
        formatted.Spans.Add(new Span { Text = "Both findings stand. " });
        formatted.Spans.Add(new Span { Text = "provider.models()", FontFamily = "GeistMono400", FontSize = 12.5, TextColor = Color.FromArgb("#ff0000") });
        formatted.Spans.Add(new Span { Text = " bold", FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#00a000") });
        formatted.Spans.Add(new Span { Text = " semi", FontFamily = "Geist600", TextColor = Color.FromArgb("#0000ff") });
        formatted.Spans.Add(new Span { Text = " tracked", CharacterSpacing = 3 });
        var spans = new VerticalStackLayout { Spacing = 2 };
        spans.Add(Id(new Label { FormattedText = formatted, FontFamily = "Geist400", FontSize = 14, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "span:mixed"));
        spans.Add(Id(new Label { Text = "provider.models()", FontFamily = "GeistMono400", FontSize = 12.5, TextColor = Color.FromArgb("#ff0000"), HorizontalOptions = LayoutOptions.Start }, "spanref:mono-12.5"));
        spans.Add(Id(new Label { Text = " tracked", FontFamily = "Geist400", FontSize = 14, CharacterSpacing = 3, TextColor = Ink, HorizontalOptions = LayoutOptions.Start }, "spanref:tracked-3"));
        var text = new HorizontalStackLayout { Spacing = 24 };
        text.Add(tracking);
        text.Add(spans);
        rows.Add(text);

        // H. Path icons.
        var icons = new HorizontalStackLayout { Spacing = 12 };
        Path Stock(string data, double size, double stroke, Stretch aspect, PenLineCap cap, string id) => Id(new Path
        {
            Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString(data)!,
            Stroke = Ink, StrokeThickness = stroke, StrokeLineCap = cap, Aspect = aspect, WidthRequest = size, HeightRequest = size,
        }, id);
        Path Fixed(string svg, double size, double stroke, Color color, string id)
        {
            var path = new Path { Stroke = color };
            Icon.SetSize(path, size);
            Icon.SetStrokeWidth(path, stroke);
            Icon.SetSvg(path, svg);
            return Id(path, id);
        }
        icons.Add(Stock(History.Replace('|', ' '), 24, 2, Stretch.None, PenLineCap.Round, "path:stock-history-24"));
        icons.Add(Stock(History.Replace('|', ' '), 18, 2, Stretch.Uniform, PenLineCap.Round, "path:stock-history-18-uniform"));
        icons.Add(Stock(History.Replace('|', ' '), 96, 2, Stretch.Uniform, PenLineCap.Round, "path:stock-history-96-uniform"));
        icons.Add(Fixed(History, 24, 2, Ink, "path:fixed-history-24"));
        icons.Add(Fixed(History, 18, 2, Ink, "path:fixed-history-18"));
        icons.Add(Fixed(History, 96, 2, Ink, "path:fixed-history-96"));
        icons.Add(Fixed("M5 12h14", 96, 2.5, Ink, "path:caps-round-96"));
        icons.Add(Stock("M20 48h56", 96, 10, Stretch.None, PenLineCap.Flat, "path:caps-flat-96"));
        icons.Add(Fixed("M5 12h14|M12 5v14", 96, 2.5, Color.FromArgb("#ff0000"), "path:tint-red"));
        icons.Add(Fixed("M5 12h14|M12 5v14", 96, 2.5, Color.FromArgb("#0000ff"), "path:tint-blue"));
        rows.Add(icons);

        // I. Pointer-over, K. selection, L. keys.
        var hover = Id(new Border { StrokeThickness = 0, BackgroundColor = Color.FromArgb("#cccccc"), StrokeShape = new RoundRectangle { CornerRadius = 8 }, Content = new Grid { WidthRequest = 80, HeightRequest = 40 } }, "hover:border");
        var hoverIcon = Fixed("M5 12h14|M12 5v14", 40, 2.5, Ink, "hover:path");
        foreach (var (element, property, normal, over) in new (VisualElement, BindableProperty, Color, Color)[]
                 {
                     (hover, VisualElement.BackgroundColorProperty, Color.FromArgb("#cccccc"), Color.FromArgb("#ff0000")),
                     (hoverIcon, Shape.StrokeProperty, Ink, Color.FromArgb("#ff0000")),
                 })
        {
            var group = new VisualStateGroup { Name = "CommonStates" };
            var normalState = new VisualState { Name = "Normal" };
            normalState.Setters.Add(new Setter { Property = property, Value = property == Shape.StrokeProperty ? new SolidColorBrush(normal) : normal });
            var overState = new VisualState { Name = "PointerOver" };
            overState.Setters.Add(new Setter { Property = property, Value = property == Shape.StrokeProperty ? new SolidColorBrush(over) : over });
            group.States.Add(normalState);
            group.States.Add(overState);
            VisualStateManager.SetVisualStateGroups(element, [group]);
        }

        var interactive = new HorizontalStackLayout { Spacing = 16 };
        interactive.Add(hover);
        interactive.Add(hoverIcon);
        interactive.Add(SelectableLabel);
        interactive.Add(Id(new Label { Text = "Stock label, drag across me too", FontFamily = "Geist400", FontSize = 16, TextColor = Ink }, "select:stock"));
        rows.Add(interactive);

        var keys = new HorizontalStackLayout { Spacing = 16 };
        keys.Add(Id(HookedEditor, "keys:editor-hooked"));
        keys.Add(Id(StockEditor, "keys:editor-stock"));
        keys.Add(Id(StockEntry, "keys:entry-stock"));
        rows.Add(keys);

        Content = rows;
    }

    static T Id<T>(T element, string id) where T : BindableObject
    {
        Design.SetId(element, id);
        return element;
    }
}
