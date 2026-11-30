using Shouldly;
using Xunit;

namespace Saffron.Fidelity.Compare.Tests;

public sealed class ColoursCliTests : IDisposable
{
    private const string OneAccentSample = """[{ "id": "button:Send", "role": "accent", "expected": "#f4a11b", "x": 1, "y": 1 }]""";
    private const int BytesPerPixel = 3;

    private readonly string _directory = Directory.CreateTempSubdirectory("saffron-fidelity-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Passes_and_prints_the_table_when_every_sample_equals_its_role()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(2, 2, (1, 1)), "2", "2"], output).ShouldBe(0);

        string text = output.ToString();
        text.ShouldContain("| element | role | expected | sampled | verdict |");
        text.ShouldContain("| button:Send | accent | #f4a11b | #f4a11b | ok |");
        text.ShouldContain("1 of 1 sampled colours equal their role; 0 differ (defects).");
    }

    [Fact]
    public void Fails_and_shows_the_sampled_colour_when_a_sample_differs()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(2, 2, (0, 0)), "2", "2"], output).ShouldBe(1);

        string text = output.ToString();
        text.ShouldContain("| button:Send | accent | #f4a11b | #000000 | FAIL |");
        text.ShouldContain("0 of 1 sampled colours equal their role; 1 differ (defects).");
    }

    [Fact]
    public void Samples_at_the_scale_given_as_the_fifth_argument()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(4, 4, (2, 2)), "4", "4", "2"], output).ShouldBe(0);
    }

    [Fact]
    public void Reads_a_fractional_scale_written_with_a_point()
    {
        using StringWriter output = new();

        // x = 1 at 1.5x is 1.5, which rounds to pixel 2.
        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(4, 4, (2, 2)), "4", "4", "1.5"], output).ShouldBe(0);
    }

    [Fact]
    public void Reports_an_error_when_the_capture_is_not_width_by_height_by_three_bytes()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(2, 2, (1, 1)), "3", "2"], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Fact]
    public void Reports_an_error_when_the_capture_cannot_be_read()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Path.Combine(_directory, "absent.rgb"), "2", "2"], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Fact]
    public void Reports_an_error_naming_the_element_whose_expected_colour_is_not_hex()
    {
        using StringWriter output = new();
        string samples = Samples("""[{ "id": "button:Send", "role": "accent", "expected": "orange", "x": 1, "y": 1 }]""");

        CompareCli.Run(["colours", samples, Screen(2, 2, (1, 1)), "2", "2"], output).ShouldBe(2);
        output.ToString().ShouldContain("button:Send");
    }

    [Fact]
    public void Reports_an_error_for_a_sample_with_no_expected_colour()
    {
        using StringWriter output = new();
        string samples = Samples("""[{ "id": "button:Send", "role": "accent", "x": 1, "y": 1 }]""");

        CompareCli.Run(["colours", samples, Screen(2, 2, (1, 1)), "2", "2"], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Fact]
    public void Reports_an_error_for_an_empty_sample_list()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples("[]"), Screen(2, 2, (1, 1)), "2", "2"], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Fact]
    public void Reports_an_error_for_samples_that_are_not_json()
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples("not json"), Screen(2, 2, (1, 1)), "2", "2"], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Theory]
    [InlineData("two", "2", "1")]
    [InlineData("2", "2.5", "1")]
    [InlineData("2", "2", "big")]
    [InlineData("2", "2", "0")]
    [InlineData("-2", "2", "1")]
    public void Reports_an_error_for_a_size_or_scale_that_is_not_a_usable_number(string width, string height, string scale)
    {
        using StringWriter output = new();

        CompareCli.Run(["colours", Samples(OneAccentSample), Screen(2, 2, (1, 1)), width, height, scale], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    public void Reports_usage_when_a_colours_argument_is_missing_or_extra(int count)
    {
        using StringWriter output = new();
        string[] all = ["colours", Samples(OneAccentSample), Screen(2, 2, (1, 1)), "2", "2", "1", "extra"];

        CompareCli.Run(all[..count], output).ShouldBe(2);
        output.ToString().ShouldContain("usage:");
    }

    private string Samples(string json)
    {
        string path = Path.Combine(_directory, "samples.json");
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>A black capture with the accent colour at one pixel.</summary>
    private string Screen(int width, int height, (int X, int Y) accent)
    {
        byte[] pixels = new byte[width * height * BytesPerPixel];
        int offset = ((accent.Y * width) + accent.X) * BytesPerPixel;
        pixels[offset] = 0xf4;
        pixels[offset + 1] = 0xa1;
        pixels[offset + 2] = 0x1b;
        string path = Path.Combine(_directory, "screen.rgb");
        File.WriteAllBytes(path, pixels);
        return path;
    }
}
