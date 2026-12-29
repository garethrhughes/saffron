using System.Globalization;

namespace Saffron.Fidelity.Compare;

/// <param name="Expected">The role's colour, as lower-case "#rrggbb".</param>
/// <param name="Sampled">The pixel on screen, as lower-case "#rrggbb".</param>
public sealed record SampledColour(string Id, string Role, string Expected, string Sampled, bool Equal);

public sealed record ColourResult(IReadOnlyList<SampledColour> Samples)
{
    public int Equal => Samples.Count(sample => sample.Equal);

    public bool Succeeded => Samples.Count > 0 && Equal == Samples.Count;
}

/// <summary>A raw capture: 3 bytes per pixel (R, G, B), row-major.</summary>
/// <param name="Scale">Capture pixels per CSS pixel.</param>
public sealed record Capture(byte[] Pixels, int Width, int Height, double Scale = 1);

/// <summary>
/// Fidelity layer 2 (ADR 0015): a sampled colour must equal its token. There is no tolerance: a pixel one
/// step off on one channel is a defect, but for a sample that says how many steps it may be off (the ends of a fade).
/// </summary>
public static class ColourComparison
{
    public const int BytesPerPixel = 3;

    private const int HexLength = 7;
    private const char HexPrefix = '#';

    /// <exception cref="FidelityInputException">
    /// No samples, an expected colour that is not "#rrggbb", or a capture that is not width * height * 3 bytes.
    /// </exception>
    public static ColourResult Compare(Capture capture, IReadOnlyList<ColourSample> samples)
    {
        Validate(capture);
        if (samples.Count == 0)
        {
            throw new FidelityInputException("There are no samples: a run that samples nothing cannot pass.");
        }

        List<SampledColour> sampled = [];
        foreach (ColourSample? sample in samples)
        {
            if (sample is null)
            {
                throw new FidelityInputException("A sample is null.");
            }

            Rgb expected = ParseHex(sample);
            Rgb pixel = PixelAt(capture, sample.X, sample.Y);
            sampled.Add(new SampledColour(sample.Id, sample.Role, expected.ToHex(), pixel.ToHex(), expected.IsWithin(sample.Within, pixel)));
        }

        return new ColourResult(sampled);
    }

    private static void Validate(Capture capture)
    {
        if (capture.Width <= 0 || capture.Height <= 0)
        {
            throw new FidelityInputException(
                string.Create(CultureInfo.InvariantCulture, $"A capture of {capture.Width} x {capture.Height} pixels has no pixels."));
        }

        if (!double.IsFinite(capture.Scale) || capture.Scale <= 0)
        {
            throw new FidelityInputException(
                string.Create(CultureInfo.InvariantCulture, $"The scale must be a number above 0, not {capture.Scale}."));
        }

        long expectedLength = (long)capture.Width * capture.Height * BytesPerPixel;
        if (capture.Pixels.LongLength != expectedLength)
        {
            throw new FidelityInputException(string.Create(
                CultureInfo.InvariantCulture,
                $"The capture is {capture.Pixels.LongLength} bytes; {capture.Width} x {capture.Height} at {BytesPerPixel} bytes per pixel is {expectedLength}."));
        }
    }

    private static Rgb PixelAt(Capture capture, double x, double y)
    {
        int column = Nearest(x * capture.Scale, capture.Width);
        int row = Nearest(y * capture.Scale, capture.Height);
        long offset = (((long)row * capture.Width) + column) * BytesPerPixel;
        return new Rgb(capture.Pixels[offset], capture.Pixels[offset + 1], capture.Pixels[offset + 2]);
    }

    /// <summary>The nearest pixel, clamped inside the image.</summary>
    private static int Nearest(double position, int size)
    {
        if (double.IsNaN(position))
        {
            throw new FidelityInputException("A sample's position is not a number.");
        }

        // Clamp before the cast: a huge double does not fit an int.
        return (int)Math.Clamp(Math.Round(position, MidpointRounding.AwayFromZero), 0, size - 1);
    }

    private static Rgb ParseHex(ColourSample sample)
    {
        // A sample written without "expected" deserialises to null whatever the record says.
        string? text = sample.Expected;
        if (text is { Length: HexLength } && text[0] == HexPrefix
            && TryParseChannel(text, 0, out byte red) && TryParseChannel(text, 1, out byte green) && TryParseChannel(text, 2, out byte blue))
        {
            return new Rgb(red, green, blue);
        }

        throw new FidelityInputException($"'{sample.Id}' expects '{text}', which is not a colour written as #rrggbb.");
    }

    private static bool TryParseChannel(string hex, int channel, out byte value)
    {
        const int DigitsPerChannel = 2;
        ReadOnlySpan<char> digits = hex.AsSpan(1 + (channel * DigitsPerChannel), DigitsPerChannel);

        // AllowHexSpecifier takes hex digits only: no sign, no white space.
        return byte.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private readonly record struct Rgb(byte Red, byte Green, byte Blue)
    {
        public bool IsWithin(int steps, Rgb other) =>
            Math.Abs(Red - other.Red) <= steps && Math.Abs(Green - other.Green) <= steps && Math.Abs(Blue - other.Blue) <= steps;

        public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"{HexPrefix}{Red:x2}{Green:x2}{Blue:x2}");
    }
}
