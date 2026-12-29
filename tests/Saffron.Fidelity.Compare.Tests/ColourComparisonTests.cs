using Shouldly;
using Xunit;

namespace Saffron.Fidelity.Compare.Tests;

public sealed class ColourComparisonTests
{
    private const int Width = 4;
    private const int Height = 3;
    private const int BytesPerPixel = 3;

    /// <summary>A black capture with one pixel painted.</summary>
    private static Capture CaptureWith(int x, int y, (byte Red, byte Green, byte Blue) colour, int width = Width, int height = Height, double scale = 1)
    {
        byte[] pixels = new byte[width * height * BytesPerPixel];
        int offset = ((y * width) + x) * BytesPerPixel;
        pixels[offset] = colour.Red;
        pixels[offset + 1] = colour.Green;
        pixels[offset + 2] = colour.Blue;
        return new Capture(pixels, width, height, scale);
    }

    private static readonly (byte Red, byte Green, byte Blue) Accent = (0xf4, 0xa1, 0x1b);

    private static SampledColour Sample(Capture capture, double x, double y, string expected = "#f4a11b") =>
        ColourComparison.Compare(capture, [new ColourSample("button:Send", "accent", expected, x, y)])
            .Samples.ShouldHaveSingleItem();

    [Fact]
    public void A_pixel_equal_to_the_expected_colour_is_equal()
    {
        Sample(CaptureWith(2, 1, Accent), 2, 1).Equal.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0xf5, 0xa1, 0x1b)]
    [InlineData(0xf4, 0xa0, 0x1b)]
    [InlineData(0xf4, 0xa1, 0x1c)]
    public void One_step_on_any_channel_is_a_difference(byte red, byte green, byte blue)
    {
        Sample(CaptureWith(2, 1, (red, green, blue)), 2, 1).Equal.ShouldBeFalse();
    }

    /// <summary>Feature 0050, AC-4: the last pixel of a fade is a little short of its colour.</summary>
    [Theory]
    [InlineData(0xf7, 0xa1, 0x18, true)]
    [InlineData(0xf8, 0xa1, 0x1b, false)]
    [InlineData(0xf4, 0x9d, 0x1b, false)]
    [InlineData(0xf4, 0xa1, 0x1f, false)]
    public void A_sample_may_say_how_many_steps_each_channel_may_be_off(byte red, byte green, byte blue, bool equal) =>
        ColourComparison.Compare(CaptureWith(2, 1, (red, green, blue)), [new ColourSample("fade:diff right", "term-bg", "#f4a11b", 2, 1, Within: 3)])
            .Samples.ShouldHaveSingleItem().Equal.ShouldBe(equal);

    [Fact]
    public void The_sampled_colour_is_reported_as_lower_case_hex()
    {
        Sample(CaptureWith(2, 1, (0x0A, 0xBC, 0x0D)), 2, 1).Sampled.ShouldBe("#0abc0d");
    }

    [Fact]
    public void An_upper_case_expected_colour_equals_the_same_pixel()
    {
        Sample(CaptureWith(2, 1, Accent), 2, 1, expected: "#F4A11B").Equal.ShouldBeTrue();
    }

    [Fact]
    public void The_column_is_read_from_x_and_the_row_from_y()
    {
        // Painted at column 2 of row 0: reading x as the row would find it.
        Sample(CaptureWith(2, 0, Accent), 0, 2).Sampled.ShouldBe("#000000");
    }

    [Theory]
    [InlineData(1.5, 0.5)]
    [InlineData(2.49, 1.49)]
    [InlineData(1.6, 0.6)]
    public void A_fractional_point_samples_the_nearest_pixel(double x, double y)
    {
        Sample(CaptureWith(2, 1, Accent), x, y).Equal.ShouldBeTrue();
    }

    [Fact]
    public void The_point_is_multiplied_by_the_scale_of_the_capture()
    {
        Capture capture = CaptureWith(5, 3, Accent, width: 8, height: 6, scale: 2);

        Sample(capture, 2.5, 1.5).Equal.ShouldBeTrue();
    }

    [Theory]
    [InlineData(-5, -5, 0, 0)]
    [InlineData(100, 100, Width - 1, Height - 1)]
    [InlineData(3.6, 2.6, Width - 1, Height - 1)]
    public void A_point_outside_the_capture_samples_the_nearest_edge_pixel(double x, double y, int column, int row)
    {
        Sample(CaptureWith(column, row, Accent), x, y).Equal.ShouldBeTrue();
    }

    [Fact]
    public void One_differing_sample_fails_a_run_whose_other_samples_are_equal()
    {
        ColourResult result = ColourComparison.Compare(
            CaptureWith(2, 1, Accent),
            [new ColourSample("a", "accent", "#f4a11b", 2, 1), new ColourSample("b", "accent", "#f4a11b", 0, 0)]);

        result.Succeeded.ShouldBeFalse();
    }

    [Fact]
    public void A_run_whose_samples_are_all_equal_succeeds()
    {
        ColourComparison.Compare(CaptureWith(2, 1, Accent), [new ColourSample("a", "accent", "#f4a11b", 2, 1)])
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void A_run_with_no_samples_is_refused()
    {
        Should.Throw<FidelityInputException>(() => ColourComparison.Compare(CaptureWith(0, 0, Accent), []));
    }

    [Theory]
    [InlineData("f4a11b")]
    [InlineData("#f4a11")]
    [InlineData("#f4a11b0")]
    [InlineData("#f4a11g")]
    [InlineData("#+4a11b")]
    [InlineData("")]
    public void An_expected_colour_that_is_not_six_hex_digits_is_refused_naming_the_element(string expected)
    {
        FidelityInputException exception = Should.Throw<FidelityInputException>(
            () => Sample(CaptureWith(0, 0, Accent), 0, 0, expected));

        exception.Message.ShouldContain("button:Send");
    }

    [Theory]
    [InlineData((Width * Height * BytesPerPixel) - 1)]
    [InlineData((Width * Height * BytesPerPixel) + 1)]
    [InlineData(Width * Height * 4)]
    public void A_capture_that_is_not_three_bytes_per_pixel_is_refused(int length)
    {
        Capture capture = new(new byte[length], Width, Height);

        Should.Throw<FidelityInputException>(
            () => ColourComparison.Compare(capture, [new ColourSample("a", "accent", "#000000", 0, 0)]));
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 1, -1)]
    [InlineData(1, 1, double.NaN)]
    [InlineData(1, 1, double.PositiveInfinity)]
    public void A_capture_with_no_size_or_no_usable_scale_is_refused(int width, int height, double scale)
    {
        Capture capture = new(new byte[width * height * BytesPerPixel], width, height, scale);

        Should.Throw<FidelityInputException>(
            () => ColourComparison.Compare(capture, [new ColourSample("a", "accent", "#000000", 0, 0)]));
    }
}
