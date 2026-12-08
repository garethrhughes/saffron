using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Fidelity.Compare.Tests;

public sealed class CompareCliTests : IDisposable
{
    private static readonly string Reference = RepositoryRoot.Combine("docs", "design", "reference", "Main.geometry.json");
    private static readonly string Expectations = RepositoryRoot.Combine("tests", "fidelity", "Main.slice1.json");

    private readonly string _directory = Directory.CreateTempSubdirectory("saffron-fidelity-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData("WsNew", 27)]
    [InlineData("Main", 26)]
    [InlineData("Providers", 21)]
    public void Every_slice_1_expectation_names_an_element_of_the_real_reference_file(string frame, int elements)
    {
        // A dump with nothing in it: every row must be MISSING because the dump lacks it, never because the
        // reference does.
        using StringWriter output = new();
        string reference = RepositoryRoot.Combine("docs", "design", "reference", frame + ".geometry.json");
        string expectations = RepositoryRoot.Combine("tests", "fidelity", frame + ".slice1.json");

        CompareCli.Run([reference, Dump("[]"), expectations], output).ShouldBe(1);

        output.ToString().ShouldNotContain("is not in the reference");
        output.ToString().ShouldContain($"0 of {elements} boxes within tolerance (1 px; 3 px on x and w of text-sized controls);");
    }

    [Fact]
    public void Passes_when_the_dump_matches_the_real_reference()
    {
        using StringWriter output = new();
        string dump = Dump("""[{ "id": "nav:Destinations", "type": "Grid", "visible": true, "x": 0, "y": 44, "w": 56, "h": 856 }]""");
        string expectations = Path.Combine(_directory, "expect.json");
        File.WriteAllText(expectations, """{ "frame": "Main.dc.html", "elements": [{ "id": "nav:Destinations" }] }""");

        CompareCli.Run([Reference, dump, expectations], output).ShouldBe(0);
        output.ToString().ShouldContain("1 of 1 boxes within tolerance (1 px; 3 px on x and w of text-sized controls);");
    }

    [Fact]
    public void Fails_and_shows_the_delta_when_a_box_is_off()
    {
        using StringWriter output = new();
        string dump = Dump("""[{ "id": "nav:Destinations", "type": "Grid", "visible": true, "x": 0, "y": 44, "w": 72, "h": 856 }]""");
        string expectations = Path.Combine(_directory, "expect.json");
        File.WriteAllText(expectations, """{ "frame": "Main.dc.html", "elements": [{ "id": "nav:Destinations" }] }""");

        CompareCli.Run([Reference, dump, expectations], output).ShouldBe(1);
        output.ToString().ShouldContain("| 0, 0, +16, 0 | FAIL |");
    }

    [Fact]
    public void Reports_usage_when_an_argument_is_missing_or_extra()
    {
        using StringWriter output = new();

        CompareCli.Run([Reference, Dump("[]")], output).ShouldBe(2);
        CompareCli.Run([Reference, Dump("[]"), Expectations, "linux"], output).ShouldBe(2);
    }

    [Fact]
    public void Reports_an_error_for_a_dump_that_is_not_json()
    {
        using StringWriter output = new();

        CompareCli.Run([Reference, Dump("not json"), Expectations], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
    }

    [Fact]
    public void Passes_and_brackets_the_delta_of_a_value_the_expectation_does_not_compare()
    {
        using StringWriter output = new();
        string dump = Dump("""[{ "id": "nav:Destinations", "type": "Grid", "visible": true, "x": 0, "y": 44, "w": 72, "h": 856 }]""");

        CompareCli.Run([Reference, dump, Expect("""{ "id": "nav:Destinations", "compare": ["x", "y", "h"] }""")], output).ShouldBe(0);
        output.ToString().ShouldContain("| 0, 0, (+16), 0 | ok |");
    }

    [Fact]
    public void Fails_when_a_compared_value_is_off()
    {
        using StringWriter output = new();
        string dump = Dump("""[{ "id": "nav:Destinations", "type": "Grid", "visible": true, "x": 0, "y": 44, "w": 72, "h": 856 }]""");

        CompareCli.Run([Reference, dump, Expect("""{ "id": "nav:Destinations", "compare": ["w"] }""")], output).ShouldBe(1);
        output.ToString().ShouldContain("| (0), (0), +16, (0) | FAIL |");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""["x", "depth"]""")]
    [InlineData("[null]")]
    public void Reports_an_error_naming_the_element_whose_compare_list_is_empty_or_unknown(string compare)
    {
        using StringWriter output = new();
        string dump = Dump("""[{ "id": "nav:Destinations", "type": "Grid", "visible": true, "x": 0, "y": 44, "w": 56, "h": 856 }]""");

        CompareCli.Run([Reference, dump, Expect($$"""{ "id": "nav:Destinations", "compare": {{compare}} }""")], output).ShouldBe(2);
        output.ToString().ShouldStartWith("error:");
        output.ToString().ShouldContain("nav:Destinations");
    }

    private string Expect(string element)
    {
        string path = Path.Combine(_directory, "expect.json");
        File.WriteAllText(path, $$"""{ "frame": "Main.dc.html", "elements": [{{element}}] }""");
        return path;
    }

    private string Dump(string json)
    {
        string path = Path.Combine(_directory, "geometry.json");
        File.WriteAllText(path, json);
        return path;
    }
}
