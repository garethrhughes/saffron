namespace Saffron.Platform.Linux.Terminal;

/// <summary>A filled box in a cell or a row.</summary>
/// <param name="Opacity">Under 1 for a shade.</param>
internal readonly record struct Box(double X, double Y, double Width, double Height, double Opacity = 1);

/// <summary>A quarter of a rounded frame: from the middle of one side of a cell to the middle of the next.</summary>
/// <param name="ToRight">It leaves the cell on the right, else on the left.</param>
/// <param name="ToBottom">It leaves the cell at the bottom, else at the top.</param>
internal readonly record struct Bend(double X, double Y, double Width, double Height, double Line, bool ToRight, bool ToBottom);

/// <summary>
/// The lines and blocks (U+2500 to U+259F) that programs draw frames, tables and bars of. A font draws them as high as its own text, which leaves gaps in rows that are as far apart as the frame's; here
/// they fill the cell and meet. The three diagonals are left to the font.
/// </summary>
internal static class BoxDrawing
{
    private const char First = '\u2500';
    private const char Last = '\u259f';
    private const double Light = 1;
    private const double Heavy = 2;

    // For each of U+2500 to U+257F, from its Unicode name, the strokes up, right, down and left: 0 none, 1 light, 2 heavy, 3 double. Dots: a dashed line, a bend, or one the font draws.
    private const string Strokes =
        "0101020210102020................................0110021001200220" + // 2500
        "0011001200210022110012002100220010011002200120021110121021101120" + // 2510
        "2120221012202220101110122011102120212012102220220111011202110212" + // 2520
        "0121012202210222110111021201120221012102220122021111111212111212" + // 2530
        "211111212121211222111122122122121222212222212222................" + // 2540
        "0303303003100130033000130031003313003100330010033001300313103130" + // 2550
        "3330101330313033031301310333130331013303131331313333............" + // 2560
        "................000110000100001000022000020000200201102001022010"; // 2570

    /// <summary>What to fill for <paramref name="character"/> in a cell of this size, or null when the font draws it.</summary>
    public static IReadOnlyList<Box>? Of(char character, double width, double height) => character switch
    {
        < First or > Last => null,
        >= '\u2580' => Block(character, width, height),
        >= '\u256d' and <= '\u2573' => null,
        _ => Dashes(character, width, height) ?? Lines(Arms(character), width, height),
    };

    /// <summary>The bend of one of the four rounded corners, or null.</summary>
    public static Bend? BendOf(char character, double width, double height) => character switch
    {
        '\u256d' => new Bend(0, 0, width, height, Light, ToRight: true, ToBottom: true),
        '\u256e' => new Bend(0, 0, width, height, Light, ToRight: false, ToBottom: true),
        '\u256f' => new Bend(0, 0, width, height, Light, ToRight: false, ToBottom: false),
        '\u2570' => new Bend(0, 0, width, height, Light, ToRight: true, ToBottom: false),
        _ => null,
    };

    /// <summary>The strokes from the middle to each side.</summary>
    internal static (int Up, int Right, int Down, int Left) Arms(char character)
    {
        int at = (character - First) * 4;
        return (Strokes[at] - '0', Strokes[at + 1] - '0', Strokes[at + 2] - '0', Strokes[at + 3] - '0');
    }

    private static List<Box> Lines((int Up, int Right, int Down, int Left) arms, double width, double height)
    {
        double x = Math.Floor(width / 2), y = Math.Floor(height / 2);
        double across = Thick(Math.Max(arms.Left, arms.Right)), down = Thick(Math.Max(arms.Up, arms.Down));
        List<Box> boxes = [];

        // Each arm reaches over the middle, so that a corner is whole.
        Arm(arms.Left, 0, x + down, y, horizontal: true, arms.Up == 3 || arms.Down == 3);
        Arm(arms.Right, x, width - x, y, horizontal: true, arms.Up == 3 || arms.Down == 3);
        Arm(arms.Up, 0, y + across, x, horizontal: false, arms.Left == 3 || arms.Right == 3);
        Arm(arms.Down, y, height - y, x, horizontal: false, arms.Left == 3 || arms.Right == 3);
        return boxes;

        void Arm(int stroke, double from, double length, double middle, bool horizontal, bool meetsDouble)
        {
            if (stroke == 0)
            {
                return;
            }

            if (stroke != 3)
            {
                Add(from, length, middle, Thick(stroke), horizontal);
                return;
            }

            // Two lines with a gap of one. Where they meet other double lines, both run through: close enough to a corner to read, and never a gap.
            double begin = from > 0 && meetsDouble ? from - 1 : from;
            double end = from + length;
            Add(begin, end - begin, middle - 1, Light, horizontal);
            Add(begin, end - begin, middle + 1, Light, horizontal);
        }

        void Add(double from, double length, double middle, double thick, bool horizontal) =>
            boxes.Add(horizontal ? new Box(from, middle, length, thick) : new Box(middle, from, thick, length));

        static double Thick(int stroke) => stroke switch { 0 => 0, 2 => Heavy, 3 => 2, _ => Light };
    }

    private static List<Box>? Dashes(char character, double width, double height)
    {
        (int count, bool horizontal, double thick) = character switch
        {
            '\u2504' => (3, true, Light),
            '\u2505' => (3, true, Heavy),
            '\u2506' => (3, false, Light),
            '\u2507' => (3, false, Heavy),
            '\u2508' => (4, true, Light),
            '\u2509' => (4, true, Heavy),
            '\u250a' => (4, false, Light),
            '\u250b' => (4, false, Heavy),
            '\u254c' => (2, true, Light),
            '\u254d' => (2, true, Heavy),
            '\u254e' => (2, false, Light),
            '\u254f' => (2, false, Heavy),
            _ => (0, false, 0),
        };
        if (count == 0)
        {
            return null;
        }

        double step = (horizontal ? width : height) / count;
        double middle = Math.Floor((horizontal ? height : width) / 2);
        return
        [
            .. Enumerable.Range(0, count).Select(dash => horizontal
                ? new Box(dash * step, middle, step * 0.6, thick)
                : new Box(middle, dash * step, thick, step * 0.6)),
        ];
    }

    private static List<Box> Block(char character, double width, double height)
    {
        double half = Math.Round(height / 2), middle = Math.Round(width / 2);
        int at = character - '\u2580';
        return at switch
        {
            0 => [new Box(0, 0, width, half)],
            <= 8 => Lower(at),
            <= 15 => [new Box(0, 0, width * (16 - at) / 8, height)],
            16 => [new Box(middle, 0, width - middle, height)],
            <= 19 => [new Box(0, 0, width, height, (at - 16) / 4.0)],
            20 => [new Box(0, 0, width, Math.Round(height / 8))],
            21 => [new Box(width * 7 / 8, 0, width / 8, height)],
            _ => Quarters(at - 22),
        };

        List<Box> Lower(int eighths)
        {
            double tall = eighths == 4 ? height - half : Math.Round(height * eighths / 8);
            return [new Box(0, height - tall, width, tall)];
        }

        List<Box> Quarters(int which)
        {
            // Upper left 1, upper right 2, lower left 4, lower right 8, for U+2596 to U+259F.
            int quarters = (ReadOnlySpan<int>)[4, 8, 1, 13, 9, 7, 11, 2, 6, 14] is var all ? all[which] : 0;
            List<Box> boxes = [];
            foreach ((int bit, double x, double y) in new[] { (1, 0.0, 0.0), (2, middle, 0.0), (4, 0.0, half), (8, middle, half) })
            {
                if ((quarters & bit) != 0)
                {
                    boxes.Add(new Box(x, y, x == 0 ? middle : width - middle, y == 0 ? half : height - half));
                }
            }

            return boxes;
        }
    }
}
