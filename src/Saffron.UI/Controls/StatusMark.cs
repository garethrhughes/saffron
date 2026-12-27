using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Controls;

/// <summary>
/// One status mark, drawn from shapes (docs/design/WsStates.dc.html): the ring, the bar, the dot, the
/// diamond, the tick, the cross and the square. <c>SemanticProperties.Description</c> on it is the mark's accessible name.
/// </summary>
public sealed class StatusMark : ContentView
{
    private const string Tick = "m4 12 5 5L20 6";
    private const string Cross = "M6 6l12 12|M18 6 6 18";

    // A 7px square turned 45 degrees about its centre, in the 10px box its diagonal fills.
    private const string Diamond = "M5 0.05 L9.95 5 L5 9.95 L0.05 5 Z";

    public static readonly BindableProperty KindProperty = BindableProperty.Create(
        nameof(Kind), typeof(StatusMarkKind), typeof(StatusMark), StatusMarkKind.None, propertyChanged: (mark, _, _) => ((StatusMark)mark).Rebuild());

    /// <summary>The size of a tick or a cross: 12 in a list, 11 beside a card's status text.</summary>
    public static readonly BindableProperty GlyphSizeProperty = BindableProperty.Create(
        nameof(GlyphSize), typeof(double), typeof(StatusMark), Metrics.Marks.Glyph, propertyChanged: (mark, _, _) => ((StatusMark)mark).Rebuild());

    public StatusMarkKind Kind
    {
        get => (StatusMarkKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double GlyphSize
    {
        get => (double)GetValue(GlyphSizeProperty);
        set => SetValue(GlyphSizeProperty, value);
    }

    /// <summary>The box a mark is drawn in, as the frame gives it.</summary>
    public static Size SizeOf(StatusMarkKind kind, double glyphSize) => kind switch
    {
        StatusMarkKind.None => Size.Zero,
        StatusMarkKind.Queued => new Size(Metrics.Marks.BarWidth, Metrics.Marks.BarHeight),
        StatusMarkKind.NeedsYou => new Size(Metrics.SidePanel.DiamondBox, Metrics.SidePanel.DiamondBox),
        StatusMarkKind.Done or StatusMarkKind.Stopped => new Size(glyphSize, glyphSize),
        StatusMarkKind.StoppedByUser => new Size(Metrics.Marks.Square, Metrics.Marks.Square),
        StatusMarkKind.Caution => new Size(Metrics.Marks.Caution, Metrics.Marks.Caution),
        _ => new Size(Metrics.Marks.Dot, Metrics.Marks.Dot),
    };

    private void Rebuild()
    {
        Size size = SizeOf(Kind, GlyphSize);
        WidthRequest = size.Width;
        HeightRequest = size.Height;
        Content = Kind switch
        {
            StatusMarkKind.Waiting => Ring(),
            StatusMarkKind.Queued => Bar(),
            StatusMarkKind.Working => Dot("Color.Warn"),
            StatusMarkKind.Connected => Dot("Color.Ok"),
            StatusMarkKind.Broken => Dot("Color.Danger"),
            StatusMarkKind.NeedsYou => Filled(Diamond, Metrics.SidePanel.DiamondBox, "Color.Warn"),
            StatusMarkKind.Done => Stroked(Tick, "Color.Ok"),
            StatusMarkKind.Stopped => Stroked(Cross, "Color.Danger"),
            StatusMarkKind.StoppedByUser => Square(),
            StatusMarkKind.Caution => Caution(),
            _ => null,
        };
    }

    private static Border Round()
    {
        Border border = new()
        {
            WidthRequest = Metrics.Marks.Dot,
            HeightRequest = Metrics.Marks.Dot,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.FullyRounded },
        };
        return border;
    }

    private static Border Dot(string role)
    {
        Border dot = Round();
        dot.StrokeThickness = 0;
        dot.SetDynamicResource(BackgroundColorProperty, role);
        return dot;
    }

    private static Border Ring()
    {
        Border ring = Round();
        ring.StrokeThickness = Metrics.Marks.RingStroke;
        ring.SetDynamicResource(Border.StrokeProperty, "Color.TextSecondary");
        return ring;
    }

    private static Border Square()
    {
        Border square = new()
        {
            WidthRequest = Metrics.Marks.Square,
            HeightRequest = Metrics.Marks.Square,
            StrokeThickness = Metrics.Marks.SquareStroke,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Marks.SquareRadius },
        };
        square.SetDynamicResource(Border.StrokeProperty, "Color.TextSecondary");
        return square;
    }

    private static BoxView Bar()
    {
        BoxView bar = new() { WidthRequest = Metrics.Marks.BarWidth, HeightRequest = Metrics.Marks.BarHeight };
        bar.SetDynamicResource(BoxView.ColorProperty, "Color.TextSecondary");
        return bar;
    }

    private Path Stroked(string data, string role)
    {
        Path path = new();
        Icon.SetSize(path, GlyphSize);
        Icon.SetStrokeWidth(path, Metrics.Marks.GlyphStroke);
        Icon.SetData(path, data);
        path.SetDynamicResource(Shape.StrokeProperty, role);
        return path;
    }

    private static Path Caution()
    {
        Path path = new();
        Icon.SetSize(path, Metrics.Marks.Caution);
        Icon.SetStrokeWidth(path, Metrics.Marks.CautionStroke);
        Icon.SetData(path, IconPaths.Warn);
        path.SetDynamicResource(Shape.StrokeProperty, "Color.Warn");
        return path;
    }

    private static Path Filled(string data, double box, string role)
    {
        Path path = new();
        Icon.SetViewBox(path, box);
        Icon.SetSize(path, box);
        Icon.SetFilled(path, true);
        Icon.SetData(path, data);
        path.SetDynamicResource(Shape.FillProperty, role);
        return path;
    }
}
