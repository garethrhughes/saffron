using System.Globalization;
using System.Text.Json;

namespace Saffron.Fidelity.Compare;

/// <summary>
/// <c>Saffron.Fidelity.Compare &lt;reference.geometry.json&gt; &lt;app geometry.json&gt; &lt;expectations.json&gt;</c>
/// prints a table and exits 0 only when every expected element is within tolerance.
/// <c>Saffron.Fidelity.Compare colours &lt;samples.json&gt; &lt;screen.rgb&gt; &lt;width&gt; &lt;height&gt; [&lt;scale&gt;]</c>
/// prints a table and exits 0 only when every sampled pixel equals the colour of its role.
/// Both exit 1 on a defect and 2 on input they cannot judge.
/// </summary>
public static class CompareCli
{
    private const int Success = 0;
    private const int Failed = 1;
    private const int UsageError = 2;

    private const string ColoursCommand = "colours";
    private const int GeometryArguments = 3;
    private const int ColoursArguments = 5;
    private const int ColoursArgumentsWithScale = 6;
    private const double DefaultScale = 1;

    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        // Three arguments are always the geometry comparison, so its command line is unchanged.
        if (args.Count == GeometryArguments)
        {
            return RunGeometry(args, output);
        }

        if (args.Count is ColoursArguments or ColoursArgumentsWithScale && args[0] == ColoursCommand)
        {
            return RunColours(args, output);
        }

        output.WriteLine("usage: Saffron.Fidelity.Compare <reference.geometry.json> <app geometry.json> <expectations.json>");
        output.WriteLine($"       Saffron.Fidelity.Compare {ColoursCommand} <samples.json> <screen.rgb> <width> <height> [<scale>]");
        return UsageError;
    }

    private static int RunColours(IReadOnlyList<string> args, TextWriter output)
    {
        ColourResult result;
        try
        {
            int width = ReadSize(args[3], "width");
            int height = ReadSize(args[4], "height");
            double scale = args.Count == ColoursArgumentsWithScale ? ReadScale(args[5]) : DefaultScale;
            List<ColourSample> samples = Read(args[1], FidelityJson.Default.ListColourSample);
            result = ColourComparison.Compare(new Capture(File.ReadAllBytes(args[2]), width, height, scale), samples);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or FidelityInputException)
        {
            output.WriteLine($"error: {exception.Message}");
            return UsageError;
        }

        Write(result, output);
        return result.Succeeded ? Success : Failed;
    }

    private static int ReadSize(string text, string name) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size > 0
            ? size
            : throw new FidelityInputException($"The {name} must be a whole number of pixels above 0, not '{text}'.");

    private static double ReadScale(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double scale) && scale > 0
            ? scale
            : throw new FidelityInputException($"The scale must be a number above 0, not '{text}'.");

    private static void Write(ColourResult result, TextWriter output)
    {
        output.WriteLine("| element | role | expected | sampled | verdict |");
        output.WriteLine("|---|---|---|---|---|");
        foreach (SampledColour sample in result.Samples)
        {
            output.WriteLine($"| {sample.Id} | {sample.Role} | {sample.Expected} | {sample.Sampled} | {(sample.Equal ? "ok" : "FAIL")} |");
        }

        output.WriteLine();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{result.Equal} of {result.Samples.Count} sampled colours equal their role; {result.Samples.Count - result.Equal} differ (defects)."));
    }

    private static int RunGeometry(IReadOnlyList<string> args, TextWriter output)
    {
        ComparisonResult result;
        try
        {
            ReferenceFile reference = Read(args[0], FidelityJson.Default.ReferenceFile);
            List<DumpElement> dump = Read(args[1], FidelityJson.Default.ListDumpElement);
            ExpectationFile expectations = Read(args[2], FidelityJson.Default.ExpectationFile);
            result = GeometryComparison.Compare(reference, dump, expectations);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or FidelityInputException)
        {
            output.WriteLine($"error: {exception.Message}");
            return UsageError;
        }

        Write(result, output);
        return result.Succeeded ? Success : Failed;
    }

    private static void Write(ComparisonResult result, TextWriter output)
    {
        output.WriteLine("| element | reference x, y, w, h | app x, y, w, h | delta x, y, w, h | verdict |");
        output.WriteLine("|---|---|---|---|---|");
        foreach (ComparedElement element in result.Elements)
        {
            string verdict = element.Verdict switch
            {
                Verdict.Ok => "ok",
                Verdict.Missing => "MISSING",
                _ => "FAIL",
            };
            output.WriteLine($"| {element.Id} | {Format(element.Reference)} | {Format(element.App)} | {element.Detail} | {verdict} |");
        }

        output.WriteLine();
        int missing = result.Elements.Count(element => element.Verdict == Verdict.Missing);
        int misses = result.Elements.Count(element => element.Verdict == Verdict.Miss);
        output.WriteLine($"{result.Passed} of {result.Elements.Count} boxes within tolerance ({GeometryComparison.Tolerance} px; {GeometryComparison.TextSizedTolerance} px on x and w of text-sized controls); {misses} outside (defects), {missing} missing.");
    }

    private static string Format(Box? box) => box is { } value
        ? string.Create(CultureInfo.InvariantCulture, $"{value.X:0.###}, {value.Y:0.###}, {value.W:0.###}, {value.H:0.###}")
        : "-";

    private static T Read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        using FileStream stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, type) ?? throw new JsonException($"{path} is empty.");
    }
}
