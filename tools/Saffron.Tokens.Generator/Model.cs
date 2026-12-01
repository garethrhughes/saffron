using System.Globalization;

namespace Saffron.Tokens.Generator;

/// <summary>An sRGB colour with an 8-bit alpha, which is what a XAML colour literal can hold.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    private const int HexLength = 7;
    private const double PercentToByte = 255.0 / 100.0;

    public bool IsOpaque => A == byte.MaxValue;

    /// <summary>Parses "#rrggbb". Three-digit and alpha forms are rejected: tokens.css does not use them.</summary>
    public static Rgba ParseHex(string hex)
    {
        if (hex.Length != HexLength || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value))
        {
            throw new TokensFormatException($"'{hex}' is not a #rrggbb colour.");
        }

        return new Rgba((byte)(value >> 16), (byte)(value >> 8), (byte)value, byte.MaxValue);
    }

    /// <summary>CSS <c>color-mix(in srgb, X n%, transparent)</c>: the same RGB at n% alpha.</summary>
    public Rgba WithAlphaPercent(int percent) =>
        this with { A = (byte)Math.Round(percent * PercentToByte, MidpointRounding.AwayFromZero) };

    /// <summary>This colour drawn over an opaque <paramref name="below"/> (source-over compositing).</summary>
    public Rgba Over(Rgba below)
    {
        if (!below.IsOpaque)
        {
            throw new TokensFormatException("A colour can only be composited over an opaque one.");
        }

        double alpha = A / 255.0;
        byte Channel(byte top, byte bottom) => (byte)Math.Round((top * alpha) + (bottom * (1 - alpha)), MidpointRounding.AwayFromZero);
        return new Rgba(Channel(R, below.R), Channel(G, below.G), Channel(B, below.B), byte.MaxValue);
    }

    /// <summary>"#rrggbb" when opaque, else "#aarrggbb" (the order MAUI's XAML colour converter reads).</summary>
    public string ToXamlHex() => IsOpaque
        ? string.Create(CultureInfo.InvariantCulture, $"#{R:x2}{G:x2}{B:x2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{A:x2}{R:x2}{G:x2}{B:x2}");
}

/// <summary>One colour role in one theme. <paramref name="CssName"/> is the custom property without its dashes.</summary>
public sealed record TokenRole(string CssName, Rgba Value, string Origin);

/// <summary>One theme block of tokens.css. <paramref name="CssName"/> is "dark", "light" or "flexoki-dark".</summary>
public sealed record ThemeTokens(string CssName, IReadOnlyList<TokenRole> Roles)
{
    public Rgba ValueOf(string roleCssName) =>
        Roles.FirstOrDefault(role => role.CssName == roleCssName)?.Value
        ?? throw new TokensFormatException($"Theme '{CssName}' has no role '{roleCssName}'.");
}

public sealed class TokensFormatException : Exception
{
    public TokensFormatException()
    {
    }

    public TokensFormatException(string message)
        : base(message)
    {
    }

    public TokensFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
