namespace Saffron.Fidelity.Compare;

public enum Verdict
{
    Ok,

    /// <summary>Outside tolerance.</summary>
    Miss,

    /// <summary>The element is not in the reference file, not in the dump, or not visible.</summary>
    Missing,
}

public sealed record ComparedElement(string Id, Box? Reference, Box? App, Verdict Verdict, string Detail);

public sealed record ComparisonResult(IReadOnlyList<ComparedElement> Elements)
{
    public int Passed => Elements.Count(element => element.Verdict == Verdict.Ok);

    public bool Succeeded => Elements.Count > 0 && Passed == Elements.Count;
}

/// <summary>
/// Tolerance, per ADR 0015 as amended on 2026-11-30: 1 px on any edge, for position and size, on every
/// platform. On Linux the GTK4 backend truncates sizes and rounds text runs to whole pixels; that rounding
/// is inside the tolerance, and a difference over 1 px is a defect.
/// </summary>
public static class GeometryComparison
{
    public const double Tolerance = 1;

    // The reference rounds to half a pixel and the dump to a thousandth: compare without float noise.
    private const double Epsilon = 1e-9;

    public static ComparisonResult Compare(ReferenceFile reference, IReadOnlyList<DumpElement> dump, ExpectationFile expectations)
    {
        Dictionary<string, Box> referenceBoxes = IndexReference(reference);
        List<ComparedElement> compared = [];
        foreach (Expectation expectation in expectations.Elements)
        {
            string selector = expectation.Reference ?? expectation.Id;
            DumpElement[] found = [.. dump.Where(element => element.Id == expectation.Id)];
            Box? referenceBox = referenceBoxes.TryGetValue(selector, out Box box) ? box : null;
            Box? appBox = found.Length == 1 ? new Box(found[0].X, found[0].Y, found[0].W, found[0].H) : null;

            if (referenceBox is null)
            {
                compared.Add(new ComparedElement(expectation.Id, null, appBox, Verdict.Missing, $"'{selector}' is not in the reference"));
            }
            else if (found.Length != 1)
            {
                compared.Add(new ComparedElement(expectation.Id, referenceBox, null, Verdict.Missing, $"{found.Length} elements in the dump carry this id"));
            }
            else if (!found[0].Visible)
            {
                compared.Add(new ComparedElement(expectation.Id, referenceBox, appBox, Verdict.Missing, "the element is not visible"));
            }
            else
            {
                compared.Add(Judge(expectation, referenceBox.Value, appBox!.Value));
            }
        }

        return new ComparisonResult(compared);
    }

    /// <summary>"tag:label" to box; the nth duplicate is also "tag:label#n" (the first is both).</summary>
    public static Dictionary<string, Box> IndexReference(ReferenceFile reference)
    {
        Dictionary<string, Box> boxes = [];
        Dictionary<string, int> seen = [];
        foreach (ReferenceElement element in reference.Elements)
        {
            string key = $"{element.Tag}:{element.Label}";
            int occurrence = seen[key] = seen.GetValueOrDefault(key) + 1;
            Box box = new(element.X, element.Y, element.W, element.H);
            boxes[$"{key}#{occurrence}"] = box;
            boxes.TryAdd(key, box);
        }

        return boxes;
    }

    private static ComparedElement Judge(Expectation expectation, Box reference, Box app)
    {
        bool within = Within(app.X - reference.X) && Within(app.Y - reference.Y)
            && Within(app.W - reference.W) && Within(app.H - reference.H);
        Verdict verdict = within ? Verdict.Ok : Verdict.Miss;

        string detail = FormattableString.Invariant($"{app.X - reference.X:+0.###;-0.###;0}, {app.Y - reference.Y:+0.###;-0.###;0}, {app.W - reference.W:+0.###;-0.###;0}, {app.H - reference.H:+0.###;-0.###;0}");
        return new ComparedElement(expectation.Id, reference, app, verdict, detail);
    }

    private static bool Within(double delta) => Math.Abs(delta) <= Tolerance + Epsilon;
}
