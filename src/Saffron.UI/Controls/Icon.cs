using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Controls;

/// <summary>
/// A stroked icon drawn from a frame's SVG path data, as attached properties on a stock <see cref="Path"/>
/// (which is sealed). <c>Stroke</c> stays an ordinary property so it can be bound to a colour role, the way
/// the frames use <c>currentColor</c>. Caps are round, as in every icon in the frames. A filled figure
/// (<c>Icon.Filled</c>, with <c>Fill</c> bound to a role) has no stroke; <c>Icon.Rotation</c> turns the data
/// about a pivot before it is scaled, as the app mark's petals need.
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

    /// <summary>True for a filled shape with no stroke (the app mark's petals); false for a stroked icon.</summary>
    public static readonly BindableProperty FilledProperty = BindableProperty.CreateAttached(
        "Filled", typeof(bool), typeof(Icon), false, propertyChanged: Rebuild);

    /// <summary>Degrees clockwise the drawing is turned about (<c>PivotX</c>, <c>PivotY</c>).</summary>
    public static readonly BindableProperty RotationProperty = BindableProperty.CreateAttached(
        "Rotation", typeof(double), typeof(Icon), 0d, propertyChanged: Rebuild);

    /// <summary>The centre of rotation, in view-box units.</summary>
    public static readonly BindableProperty PivotXProperty = BindableProperty.CreateAttached(
        "PivotX", typeof(double), typeof(Icon), 0d, propertyChanged: Rebuild);

    /// <summary>The centre of rotation, in view-box units.</summary>
    public static readonly BindableProperty PivotYProperty = BindableProperty.CreateAttached(
        "PivotY", typeof(double), typeof(Icon), 0d, propertyChanged: Rebuild);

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

    public static bool GetFilled(BindableObject path) => (bool)path.GetValue(FilledProperty);

    public static void SetFilled(BindableObject path, bool value) => path.SetValue(FilledProperty, value);

    public static double GetRotation(BindableObject path) => (double)path.GetValue(RotationProperty);

    public static void SetRotation(BindableObject path, double value) => path.SetValue(RotationProperty, value);

    public static double GetPivotX(BindableObject path) => (double)path.GetValue(PivotXProperty);

    public static void SetPivotX(BindableObject path, double value) => path.SetValue(PivotXProperty, value);

    public static double GetPivotY(BindableObject path) => (double)path.GetValue(PivotYProperty);

    public static void SetPivotY(BindableObject path, double value) => path.SetValue(PivotYProperty, value);

    private static void Rebuild(BindableObject bindable, object oldValue, object newValue)
    {
        Path path = (Path)bindable;
        double size = GetSize(path);
        double scale = size / GetViewBox(path);
        path.WidthRequest = size;
        path.HeightRequest = size;
        path.Aspect = Microsoft.Maui.Controls.Stretch.None;
        bool filled = GetFilled(path);
        path.StrokeLineCap = PenLineCap.Round;
        path.StrokeThickness = filled ? 0 : GetStrokeWidth(path) * scale;
        SvgPathPlacement placement = new(scale, GetRotation(path), GetPivotX(path), GetPivotY(path), filled);
        path.Data = GetData(path) is { Length: > 0 } data ? SvgPathData.Parse(data, placement) : null;
    }
}
