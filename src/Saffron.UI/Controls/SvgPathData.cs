using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace Saffron.UI.Controls;

/// <summary>How path data is placed: scaled, optionally turned about a point, and stroked or filled.</summary>
/// <param name="Scale">Output units per data unit.</param>
/// <param name="RotationDegrees">Clockwise, as SVG's <c>rotate</c>.</param>
/// <param name="PivotX">The centre of rotation, in the data's units.</param>
/// <param name="PivotY">The centre of rotation, in the data's units.</param>
/// <param name="Filled">True for filled figures (the app mark's petals); false for stroked icons.</param>
public sealed record SvgPathPlacement(double Scale, double RotationDegrees = 0, double PivotX = 0, double PivotY = 0, bool Filled = false);

/// <summary>
/// Turns the SVG path data the frames use into a MAUI <see cref="PathGeometry"/> at a given scale.
/// Works around GTK4 backend gap 9 (spike S1): its shape handler draws geometry unscaled (<c>Aspect</c> is a
/// no-op) and draws an <c>ArcSegment</c> as a straight chord. So the data is scaled here and every elliptical
/// arc becomes cubic Beziers. When upstream fixes both, this can become <c>PathGeometryConverter</c> plus
/// <c>Aspect="Uniform"</c>.
/// Supported commands: M L H V C A Z and their relative forms, which is every command in the frames' icons.
/// Several <c>&lt;path&gt;</c> elements of one icon are separated by '|'.
/// </summary>
public static partial class SvgPathData
{
    public const char SubPathSeparator = '|';

    private const double QuarterTurn = Math.PI / 2;
    private const double HalfTurnDegrees = 180;
    private const double SegmentCountTolerance = 1e-9;

    public static PathGeometry Parse(string data, double scale) => Parse(data, new SvgPathPlacement(scale));

    /// <summary>
    /// As <see cref="Parse(string, double)"/>, with the figures filled or stroked and the whole path turned
    /// about a point given in the data's own units (SVG <c>rotate(a cx cy)</c>: clockwise, y down). The
    /// rotation is applied to the coordinates here, not left to the view, because the backend cannot be
    /// relied on to turn a shape about anything but its centre.
    /// </summary>
    public static PathGeometry Parse(string data, SvgPathPlacement placement)
    {
        PathGeometry geometry = new();
        foreach (string part in data.Split(SubPathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            new Reader(Token().Matches(part), part, placement, geometry).Read();
        }

        return geometry;
    }

    [GeneratedRegex(@"(?<command>[A-Za-z])|(?<number>[-+]?(?:\d*\.\d+|\d+\.?)(?:[eE][-+]?\d+)?)")]
    private static partial Regex Token();

    /// <summary>
    /// SVG 1.1 implementation notes, F.6.5: endpoint to centre parameterisation, then at most one cubic per
    /// quarter turn.
    /// </summary>
    private static IEnumerable<(Point Control1, Point Control2, Point End)> ArcToBeziers(Point from, Point to, Size radii, double rotationDegrees, bool largeArc, bool sweep)
    {
        if (radii.Width == 0 || radii.Height == 0 || from == to)
        {
            yield return (from, to, to);
            yield break;
        }

        double rx = Math.Abs(radii.Width);
        double ry = Math.Abs(radii.Height);
        double phi = rotationDegrees * Math.PI / HalfTurnDegrees;
        double cos = Math.Cos(phi);
        double sin = Math.Sin(phi);
        double dx = (from.X - to.X) / 2;
        double dy = (from.Y - to.Y) / 2;
        double x1 = (cos * dx) + (sin * dy);
        double y1 = (-sin * dx) + (cos * dy);
        double lambda = (x1 * x1 / (rx * rx)) + (y1 * y1 / (ry * ry));
        if (lambda > 1)
        {
            rx *= Math.Sqrt(lambda);
            ry *= Math.Sqrt(lambda);
        }

        double numerator = (rx * rx * ry * ry) - (rx * rx * y1 * y1) - (ry * ry * x1 * x1);
        double denominator = (rx * rx * y1 * y1) + (ry * ry * x1 * x1);
        double coefficient = (largeArc == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, numerator / denominator));
        double cxp = coefficient * rx * y1 / ry;
        double cyp = -coefficient * ry * x1 / rx;
        double cx = (cos * cxp) - (sin * cyp) + ((from.X + to.X) / 2);
        double cy = (sin * cxp) + (cos * cyp) + ((from.Y + to.Y) / 2);

        double theta1 = Math.Atan2((y1 - cyp) / ry, (x1 - cxp) / rx);
        double theta2 = Math.Atan2((-y1 - cyp) / ry, (-x1 - cxp) / rx);
        double delta = theta2 - theta1;
        if (sweep && delta < 0)
        {
            delta += 2 * Math.PI;
        }
        else if (!sweep && delta > 0)
        {
            delta -= 2 * Math.PI;
        }

        int segments = (int)Math.Ceiling((Math.Abs(delta) / QuarterTurn) - SegmentCountTolerance);
        double step = delta / segments;
        double handle = 4.0 / 3.0 * Math.Tan(step / 4);

        Point At(double angle) => new(
            cx + (rx * Math.Cos(angle) * cos) - (ry * Math.Sin(angle) * sin),
            cy + (rx * Math.Cos(angle) * sin) + (ry * Math.Sin(angle) * cos));
        Point Tangent(double angle) => new(
            (-rx * Math.Sin(angle) * cos) - (ry * Math.Cos(angle) * sin),
            (-rx * Math.Sin(angle) * sin) + (ry * Math.Cos(angle) * cos));

        for (int index = 0; index < segments; index++)
        {
            double start = theta1 + (index * step);
            double end = start + step;
            Point startPoint = At(start);
            Point endPoint = At(end);
            Point startTangent = Tangent(start);
            Point endTangent = Tangent(end);
            yield return (
                new Point(startPoint.X + (handle * startTangent.X), startPoint.Y + (handle * startTangent.Y)),
                new Point(endPoint.X - (handle * endTangent.X), endPoint.Y - (handle * endTangent.Y)),
                endPoint);
        }
    }

    private sealed class Reader(MatchCollection tokens, string source, SvgPathPlacement placement, PathGeometry geometry)
    {
        private readonly double _cos = Math.Cos(placement.RotationDegrees * Math.PI / HalfTurnDegrees);
        private readonly double _sin = Math.Sin(placement.RotationDegrees * Math.PI / HalfTurnDegrees);

        private int _index;
        private Point _current;
        private Point _start;
        private PathFigure? _figure;

        public void Read()
        {
            char command = '\0';
            while (_index < tokens.Count)
            {
                if (tokens[_index].Groups["command"].Success)
                {
                    command = tokens[_index++].Value[0];
                }
                else if (command is '\0' or 'Z' or 'z')
                {
                    throw Malformed("a number where a command was expected");
                }

                command = Apply(command);
            }
        }

        /// <summary>Applies one command and returns the command that further bare numbers repeat.</summary>
        private char Apply(char command)
        {
            bool relative = char.IsLower(command);
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    _current = Target(relative && _figure is not null, Number(), Number());
                    _start = _current;
                    _figure = new PathFigure { StartPoint = Scaled(_current), IsClosed = false, IsFilled = placement.Filled };
                    geometry.Figures.Add(_figure);
                    return relative ? 'l' : 'L'; // further coordinate pairs are implicit line-tos
                case 'L':
                    LineTo(Target(relative, Number(), Number()));
                    break;
                case 'H':
                    double x = Number();
                    LineTo(new Point(relative ? _current.X + x : x, _current.Y));
                    break;
                case 'V':
                    double y = Number();
                    LineTo(new Point(_current.X, relative ? _current.Y + y : y));
                    break;
                case 'C':
                    Point control1 = Target(relative, Number(), Number());
                    Point control2 = Target(relative, Number(), Number());
                    Point end = Target(relative, Number(), Number());
                    Figure().Segments.Add(new BezierSegment(Scaled(control1), Scaled(control2), Scaled(end)));
                    _current = end;
                    break;
                case 'A':
                    Size radii = new(Number(), Number());
                    double rotation = Number();
                    bool largeArc = Number() != 0;
                    bool sweep = Number() != 0;
                    Point arcEnd = Target(relative, Number(), Number());
                    foreach ((Point c1, Point c2, Point point) in ArcToBeziers(_current, arcEnd, radii, rotation, largeArc, sweep))
                    {
                        Figure().Segments.Add(new BezierSegment(Scaled(c1), Scaled(c2), Scaled(point)));
                    }

                    _current = arcEnd;
                    break;
                case 'Z':
                    Figure().IsClosed = true;
                    _current = _start;
                    break;
                default:
                    throw Malformed($"command '{command}' is not supported");
            }

            return command;
        }

        private void LineTo(Point point)
        {
            Figure().Segments.Add(new LineSegment(Scaled(point)));
            _current = point;
        }

        private PathFigure Figure() => _figure ?? throw Malformed("a drawing command before the first move-to");

        private Point Target(bool relative, double x, double y) =>
            relative ? new Point(_current.X + x, _current.Y + y) : new Point(x, y);

        private Point Scaled(Point point)
        {
            double x = point.X - placement.PivotX;
            double y = point.Y - placement.PivotY;
            return new Point(
                (placement.PivotX + (x * _cos) - (y * _sin)) * placement.Scale,
                (placement.PivotY + (x * _sin) + (y * _cos)) * placement.Scale);
        }

        private double Number()
        {
            if (_index >= tokens.Count || !tokens[_index].Groups["number"].Success)
            {
                throw Malformed("a number is missing");
            }

            return double.Parse(tokens[_index++].Value, CultureInfo.InvariantCulture);
        }

        private FormatException Malformed(string why) => new($"SVG path data '{source}': {why}.");
    }
}
