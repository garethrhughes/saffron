using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Spike.UI;

/// <summary>
/// Workaround, as attached properties on a stock MAUI <see cref="Path"/> (Path is sealed): the SVG path data from
/// the frame is scaled from its 24-unit view box to the icon size here, and elliptical arcs are converted to cubic
/// Beziers, because the GTK4 shape handler draws geometry unscaled and draws an ArcSegment as a straight line.
/// Sub-paths (one per &lt;path&gt; element in the frame) are separated by '|'.
/// </summary>
public static class Icon
{
    public const double ViewBox = 24;

    public static readonly BindableProperty SvgProperty = BindableProperty.CreateAttached(
        "Svg", typeof(string), typeof(Icon), null, propertyChanged: (b, _, _) => Rebuild((Path)b));

    public static readonly BindableProperty SizeProperty = BindableProperty.CreateAttached(
        "Size", typeof(double), typeof(Icon), 18d, propertyChanged: (b, _, _) => Rebuild((Path)b));

    public static readonly BindableProperty StrokeWidthProperty = BindableProperty.CreateAttached(
        "StrokeWidth", typeof(double), typeof(Icon), 2d, propertyChanged: (b, _, _) => Rebuild((Path)b));

    public static string? GetSvg(BindableObject b) => (string?)b.GetValue(SvgProperty);
    public static void SetSvg(BindableObject b, string? value) => b.SetValue(SvgProperty, value);
    public static double GetSize(BindableObject b) => (double)b.GetValue(SizeProperty);
    public static void SetSize(BindableObject b, double value) => b.SetValue(SizeProperty, value);
    public static double GetStrokeWidth(BindableObject b) => (double)b.GetValue(StrokeWidthProperty);
    public static void SetStrokeWidth(BindableObject b, double value) => b.SetValue(StrokeWidthProperty, value);

    static void Rebuild(Path path)
    {
        double size = GetSize(path);
        path.WidthRequest = size;
        path.HeightRequest = size;
        path.StrokeLineCap = PenLineCap.Round;
        path.Aspect = Stretch.None;
        var svg = GetSvg(path);
        if (string.IsNullOrWhiteSpace(svg))
            return;
        double scale = size / ViewBox;
        path.StrokeThickness = GetStrokeWidth(path) * scale;
        path.Data = SvgPath.Parse(svg, scale);
    }
}

public static partial class SvgPath
{
    [GeneratedRegex(@"([MmLlHhVvCcAaZz])|([-+]?(?:\d*\.\d+|\d+\.?)(?:[eE][-+]?\d+)?)")]
    private static partial Regex Token();

    public static PathGeometry Parse(string svg, double scale)
    {
        var geometry = new PathGeometry();
        foreach (var part in svg.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            ParseOne(part, scale, geometry);
        return geometry;
    }

    static void ParseOne(string d, double s, PathGeometry geometry)
    {
        var tokens = Token().Matches(d);
        int i = 0;
        char cmd = ' ';
        Point cur = default, start = default;
        PathFigure? figure = null;
        bool first = true;

        double Num() => double.Parse(tokens[i++].Value, CultureInfo.InvariantCulture);
        bool MoreNumbers() => i < tokens.Count && tokens[i].Groups[2].Success;
        Point P(double x, double y) => new(x * s, y * s);

        while (i < tokens.Count)
        {
            if (tokens[i].Groups[1].Success)
                cmd = tokens[i++].Value[0];
            bool rel = char.IsLower(cmd);
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                {
                    double x = Num(), y = Num();
                    cur = rel && !first ? new Point(cur.X + x, cur.Y + y) : new Point(x, y);
                    start = cur;
                    figure = new PathFigure { StartPoint = P(cur.X, cur.Y), IsClosed = false, IsFilled = false };
                    geometry.Figures.Add(figure);
                    cmd = rel ? 'l' : 'L'; // further coordinate pairs are implicit line-tos
                    break;
                }
                case 'L':
                {
                    double x = Num(), y = Num();
                    cur = rel ? new Point(cur.X + x, cur.Y + y) : new Point(x, y);
                    figure!.Segments.Add(new LineSegment(P(cur.X, cur.Y)));
                    break;
                }
                case 'H':
                {
                    double x = Num();
                    cur = new Point(rel ? cur.X + x : x, cur.Y);
                    figure!.Segments.Add(new LineSegment(P(cur.X, cur.Y)));
                    break;
                }
                case 'V':
                {
                    double y = Num();
                    cur = new Point(cur.X, rel ? cur.Y + y : y);
                    figure!.Segments.Add(new LineSegment(P(cur.X, cur.Y)));
                    break;
                }
                case 'C':
                {
                    double x1 = Num(), y1 = Num(), x2 = Num(), y2 = Num(), x = Num(), y = Num();
                    var o = rel ? cur : default;
                    figure!.Segments.Add(new BezierSegment(P(o.X + x1, o.Y + y1), P(o.X + x2, o.Y + y2), P(o.X + x, o.Y + y)));
                    cur = new Point(o.X + x, o.Y + y);
                    break;
                }
                case 'A':
                {
                    double rx = Num(), ry = Num(), rot = Num();
                    bool large = Num() != 0, sweep = Num() != 0;
                    double x = Num(), y = Num();
                    var end = rel ? new Point(cur.X + x, cur.Y + y) : new Point(x, y);
                    foreach (var (c1, c2, p) in ArcToBeziers(cur, end, rx, ry, rot, large, sweep))
                        figure!.Segments.Add(new BezierSegment(P(c1.X, c1.Y), P(c2.X, c2.Y), P(p.X, p.Y)));
                    cur = end;
                    break;
                }
                case 'Z':
                    figure!.IsClosed = true;
                    cur = start;
                    break;
                default:
                    throw new NotSupportedException($"SVG path command '{cmd}'");
            }
            first = false;
            if (char.ToUpperInvariant(cmd) != 'Z' && !MoreNumbers() && i < tokens.Count && !tokens[i].Groups[1].Success)
                throw new FormatException(d);
        }
    }

    /// <summary>SVG 1.1 implementation notes F.6.5: endpoint to centre parameterisation, then one cubic per quarter turn at most.</summary>
    static IEnumerable<(Point C1, Point C2, Point End)> ArcToBeziers(Point p0, Point p1, double rx, double ry, double rotationDegrees, bool large, bool sweep)
    {
        if (rx == 0 || ry == 0 || p0 == p1)
        {
            yield return (p0, p1, p1);
            yield break;
        }

        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        double phi = rotationDegrees * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (p0.X - p1.X) / 2, dy = (p0.Y - p1.Y) / 2;
        double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
        double lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if (lambda > 1)
        {
            rx *= Math.Sqrt(lambda);
            ry *= Math.Sqrt(lambda);
        }

        double num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
        double den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        double coef = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, num / den));
        double cxp = coef * rx * y1 / ry, cyp = -coef * ry * x1 / rx;
        double cx = cos * cxp - sin * cyp + (p0.X + p1.X) / 2, cy = sin * cxp + cos * cyp + (p0.Y + p1.Y) / 2;

        double theta1 = Math.Atan2((y1 - cyp) / ry, (x1 - cxp) / rx);
        double theta2 = Math.Atan2((-y1 - cyp) / ry, (-x1 - cxp) / rx);
        double delta = theta2 - theta1;
        if (sweep && delta < 0) delta += 2 * Math.PI;
        if (!sweep && delta > 0) delta -= 2 * Math.PI;

        int segments = (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9);
        double step = delta / segments, t = 4.0 / 3.0 * Math.Tan(step / 4);
        Point At(double a) => new(cx + rx * Math.Cos(a) * cos - ry * Math.Sin(a) * sin, cy + rx * Math.Cos(a) * sin + ry * Math.Sin(a) * cos);
        Point Tangent(double a) => new(-rx * Math.Sin(a) * cos - ry * Math.Cos(a) * sin, -rx * Math.Sin(a) * sin + ry * Math.Cos(a) * cos);

        for (int k = 0; k < segments; k++)
        {
            double a0 = theta1 + k * step, a1 = a0 + step;
            Point s0 = At(a0), s1 = At(a1), d0 = Tangent(a0), d1 = Tangent(a1);
            yield return (new Point(s0.X + t * d0.X, s0.Y + t * d0.Y), new Point(s1.X - t * d1.X, s1.Y - t * d1.Y), s1);
        }
    }
}
