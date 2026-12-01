using System.Globalization;
using System.Text.RegularExpressions;

namespace Saffron.Tokens.Generator;

/// <summary>
/// The colour values tokens.css may hold, and nothing more: <c>#rrggbb</c>, <c>transparent</c>,
/// <c>rgba(r, g, b, a)</c>, <c>var(--role)</c> and <c>color-mix(in srgb, A p%, B)</c> over any of them.
/// color-mix follows CSS Color 5: premultiplied sRGB, and one percentage leaves the rest to the other colour.
/// </summary>
public static partial class CssColourExpression
{
    private const double ByteMax = 255;
    private const double Hundred = 100;

    /// <param name="expression">The value as written, whitespace already collapsed.</param>
    /// <param name="role">Resolves <c>var(--name)</c> to the named role's value in the theme being built.</param>
    /// <param name="where">Names the declaration in an error.</param>
    public static Rgba Evaluate(string expression, Func<string, Rgba> role, string where) =>
        Parse(expression.Trim(), role, where).ToRgba();

    private static Colour Parse(string text, Func<string, Rgba> role, string where)
    {
        if (text == "transparent")
        {
            return new Colour(0, 0, 0, 0);
        }

        if (text.StartsWith('#'))
        {
            return Colour.Of(Rgba.ParseHex(text));
        }

        if (Function().Match(text) is not { Success: true } call)
        {
            throw new TokensFormatException($"{where}: '{text}' is not a colour tokens.css may use (#rrggbb, transparent, rgba, var or color-mix).");
        }

        string[] arguments = SplitTopLevel(call.Groups["args"].Value);
        return call.Groups["name"].Value switch
        {
            "var" => Var(arguments, role, where),
            "rgba" => RgbaFunction(arguments, where),
            "color-mix" => ColourMix(arguments, role, where),
            string other => throw new TokensFormatException($"{where}: '{other}()' is not a colour function tokens.css may use."),
        };
    }

    private static Colour Var(string[] arguments, Func<string, Rgba> role, string where) =>
        arguments is [var name] && RoleName().Match(name) is { Success: true } match
            ? Colour.Of(role(match.Groups["role"].Value))
            : throw new TokensFormatException($"{where}: var() takes one '--role' and no fallback.");

    private static Colour RgbaFunction(string[] arguments, string where)
    {
        if (arguments.Length != 4)
        {
            throw new TokensFormatException($"{where}: rgba() takes four numbers.");
        }

        double Channel(string text) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value <= ByteMax
                ? value
                : throw new TokensFormatException($"{where}: '{text}' is not a whole number from 0 to 255.");

        double alpha = double.TryParse(arguments[3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double a) && a <= 1
            ? a
            : throw new TokensFormatException($"{where}: '{arguments[3]}' is not an alpha from 0 to 1.");
        return new Colour(Channel(arguments[0]), Channel(arguments[1]), Channel(arguments[2]), alpha);
    }

    private static Colour ColourMix(string[] arguments, Func<string, Rgba> role, string where)
    {
        if (arguments.Length != 3 || arguments[0] != "in srgb")
        {
            throw new TokensFormatException($"{where}: color-mix() must be 'color-mix(in srgb, A [p%], B [q%])'.");
        }

        (Colour first, double? p1) = MixOperand(arguments[1], role, where);
        (Colour second, double? p2) = MixOperand(arguments[2], role, where);
        double w1 = p1 ?? (p2 is { } q ? Hundred - q : Hundred / 2);
        double w2 = p2 ?? Hundred - w1;
        if (Math.Abs(w1 + w2 - Hundred) > double.Epsilon)
        {
            throw new TokensFormatException($"{where}: color-mix() percentages must add up to 100%.");
        }

        w1 /= Hundred;
        w2 /= Hundred;
        double alpha = (first.A * w1) + (second.A * w2);
        if (alpha <= 0)
        {
            return new Colour(0, 0, 0, 0);
        }

        double Mix(double c1, double c2) => ((c1 * first.A * w1) + (c2 * second.A * w2)) / alpha;
        return new Colour(Mix(first.R, second.R), Mix(first.G, second.G), Mix(first.B, second.B), alpha);
    }

    private static (Colour Colour, double? Percent) MixOperand(string text, Func<string, Rgba> role, string where)
    {
        Match percent = TrailingPercent().Match(text);
        if (!percent.Success)
        {
            return (Parse(text, role, where), null);
        }

        double value = double.Parse(percent.Groups["value"].Value, CultureInfo.InvariantCulture);
        return value <= Hundred
            ? (Parse(text[..percent.Index].Trim(), role, where), value)
            : throw new TokensFormatException($"{where}: '{percent.Value.Trim()}' is over 100%.");
    }

    /// <summary>Splits on commas that are not inside parentheses.</summary>
    private static string[] SplitTopLevel(string text)
    {
        List<string> parts = [];
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(text[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }

        parts.Add(text[start..].Trim());
        return [.. parts];
    }

    /// <summary>Channels 0 to 255 and alpha 0 to 1, unrounded until the end.</summary>
    private readonly record struct Colour(double R, double G, double B, double A)
    {
        public static Colour Of(Rgba value) => new(value.R, value.G, value.B, value.A / ByteMax);

        public Rgba ToRgba() => new(Round(R), Round(G), Round(B), Round(A * ByteMax));

        private static byte Round(double value) => (byte)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    [GeneratedRegex(@"^(?<name>[a-z-]+)\((?<args>.*)\)$", RegexOptions.Singleline)]
    private static partial Regex Function();

    [GeneratedRegex(@"^--(?<role>[a-z0-9-]+)$")]
    private static partial Regex RoleName();

    [GeneratedRegex(@"\s(?<value>\d+(\.\d+)?)%$")]
    private static partial Regex TrailingPercent();
}
