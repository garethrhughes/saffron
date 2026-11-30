using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Controls;

/// <summary>
/// A stroked icon drawn from a frame's SVG path data, as attached properties on a stock <see cref="Path"/>
/// (which is sealed). <c>Stroke</c> stays an ordinary property so it can be bound to a colour role, the way
/// the frames use <c>currentColor</c>. Caps are round, as in every icon in the frames.
/// The scaling and arc conversion in <see cref="SvgPathData"/> work around GTK4 backend gap 9.
/// </summary>
public static class Icon
{
    /// <summary>The view box of the frames' icons, except the 10-unit window button glyphs.</summary>
    public const double DefaultViewBox = 24;

    public static readonly BindableProperty DataProperty = BindableProperty.CreateAttached(
        "Data", typeof(string), typeof(Icon), null, propertyChanged: Rebuild);

    public static readonly BindableProperty SizeProperty = BindableProperty.CreateAttached(
        "Size", typeof(double), typeof(Icon), DefaultViewBox, propertyChanged: Rebuild);

    public static readonly BindableProperty StrokeWidthProperty = BindableProperty.CreateAttached(
        "StrokeWidth", typeof(double), typeof(Icon), 2d, propertyChanged: Rebuild);

    public static readonly BindableProperty ViewBoxProperty = BindableProperty.CreateAttached(
        "ViewBox", typeof(double), typeof(Icon), DefaultViewBox, propertyChanged: Rebuild);

    public static string? GetData(BindableObject path) => (string?)path.GetValue(DataProperty);

    public static void SetData(BindableObject path, string? value) => path.SetValue(DataProperty, value);

    /// <summary>The drawn width and height, in px.</summary>
    public static double GetSize(BindableObject path) => (double)path.GetValue(SizeProperty);

    public static void SetSize(BindableObject path, double value) => path.SetValue(SizeProperty, value);

    /// <summary>The SVG <c>stroke-width</c>, in view-box units as the frame writes it.</summary>
    public static double GetStrokeWidth(BindableObject path) => (double)path.GetValue(StrokeWidthProperty);

    public static void SetStrokeWidth(BindableObject path, double value) => path.SetValue(StrokeWidthProperty, value);

    public static double GetViewBox(BindableObject path) => (double)path.GetValue(ViewBoxProperty);

    public static void SetViewBox(BindableObject path, double value) => path.SetValue(ViewBoxProperty, value);

    private static void Rebuild(BindableObject bindable, object oldValue, object newValue)
    {
        Path path = (Path)bindable;
        double size = GetSize(path);
        double scale = size / GetViewBox(path);
        path.WidthRequest = size;
        path.HeightRequest = size;
        path.Aspect = Microsoft.Maui.Controls.Stretch.None;
        path.StrokeLineCap = PenLineCap.Round;
        path.StrokeThickness = GetStrokeWidth(path) * scale;
        path.Data = GetData(path) is { Length: > 0 } data ? SvgPathData.Parse(data, scale) : null;
    }
}
