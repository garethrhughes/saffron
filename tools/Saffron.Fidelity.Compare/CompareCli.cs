using System.Globalization;
using System.Text.Json;

namespace Saffron.Fidelity.Compare;

/// <summary>
/// <c>Saffron.Fidelity.Compare &lt;reference.geometry.json&gt; &lt;app geometry.json&gt; &lt;expectations.json&gt;</c>.
/// Prints a table and exits 0 only when every expected element is within tolerance.
/// </summary>
public static class CompareCli
{
    private const int Success = 0;
    private const int Failed = 1;
    private const int UsageError = 2;

    public static int Run(IReadOnlyList<string> args, TextWriter output)
    {
        if (args.Count != 3)
        {
            output.WriteLine("usage: Saffron.Fidelity.Compare <reference.geometry.json> <app geometry.json> <expectations.json>");
            return UsageError;
        }

        ComparisonResult result;
        try
        {
            ReferenceFile reference = Read(args[0], FidelityJson.Default.ReferenceFile);
            List<DumpElement> dump = Read(args[1], FidelityJson.Default.ListDumpElement);
            ExpectationFile expectations = Read(args[2], FidelityJson.Default.ExpectationFile);
            result = GeometryComparison.Compare(reference, dump, expectations);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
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
        output.WriteLine($"{result.Passed} of {result.Elements.Count} boxes within {GeometryComparison.Tolerance} px; {misses} outside (defects), {missing} missing.");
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
