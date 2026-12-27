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

    /// <summary>
    /// DQ-111 (designer, 2026-12-08): x and w of a header control whose width comes from its text, which GTK lays out in
    /// whole pixels. Its y and h keep <see cref="Tolerance"/>.
    /// </summary>
    public const double TextSizedTolerance = 3;

    private const string DialogButton = "button:dialog ";

    // The reference rounds to half a pixel and the dump to a thousandth: compare without float noise.
    private const double Epsilon = 1e-9;

    /// <exception cref="FidelityInputException">An expectation lists no value to compare, or an unknown one.</exception>
    public static ComparisonResult Compare(ReferenceFile reference, IReadOnlyList<DumpElement> dump, ExpectationFile expectations)
    {
        // Before anything is judged: a bad list must stop the run even when its element is missing.
        JudgedValues[] judged = [.. expectations.Elements.Select(ReadJudgedValues)];
        Dictionary<string, Box> referenceBoxes = IndexReference(reference);
        List<ComparedElement> compared = [];
        for (int index = 0; index < expectations.Elements.Count; index++)
        {
            Expectation expectation = expectations.Elements[index];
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
            else if (expectation.Anchor is { } anchor)
            {
                DumpElement[] anchors = [.. dump.Where(element => element.Id == anchor)];
                if (!referenceBoxes.TryGetValue(anchor, out Box referenceAnchor) || anchors.Length != 1)
                {
                    compared.Add(new ComparedElement(expectation.Id, referenceBox, appBox, Verdict.Missing, $"its anchor '{anchor}' is not in both files once"));
                }
                else
                {
                    // The app's box moved by as much as its anchor moved is where the reference puts it.
                    Box app = appBox!.Value;
                    Box moved = app with { Y = app.Y - (anchors[0].Y - referenceAnchor.Y) };
                    compared.Add(Judge(expectation.Id, judged[index], expectation.TextSized, referenceBox.Value, moved));
                }
            }
            else
            {
                compared.Add(Judge(expectation.Id, judged[index], expectation.TextSized, referenceBox.Value, appBox!.Value));
            }
        }

        return new ComparisonResult([.. compared.Select((element, index) => HeldBetween(element, expectations.Elements[index], dump)), .. OutsideTheWindow(reference.Viewport, dump)]);
    }

    /// <summary>
    /// A dialog can only be answered with the buttons that are in the window, so one outside it is a defect, listed or not, and also where a reference measured from the app
    /// has it there too.
    /// </summary>
    private static IEnumerable<ComparedElement> OutsideTheWindow(Viewport? window, IReadOnlyList<DumpElement> dump) =>
        window is null ? [] : dump.Where(element => element.Visible && element.Id.StartsWith(DialogButton, StringComparison.Ordinal)
                && (element.X < -Epsilon || element.Y < -Epsilon || element.X + element.W > window.W + Epsilon || element.Y + element.H > window.H + Epsilon))
            .Select(element => new ComparedElement(element.Id, null, new Box(element.X, element.Y, element.W, element.H), Verdict.Miss, "outside the window"));

    /// <summary>
    /// A box judged in its place that runs past the top of the element it must be over (<see cref="Expectation.Above"/>), or starts
    /// above the bottom of the element it must be under (<see cref="Expectation.Below"/>), is a defect all the same.
    /// </summary>
    private static ComparedElement HeldBetween(ComparedElement element, Expectation expectation, IReadOnlyList<DumpElement> dump)
    {
        if (element.Verdict == Verdict.Missing)
        {
            return element;
        }

        foreach ((string? edgeId, bool over) in new[] { (expectation.Above, true), (expectation.Below, false) })
        {
            if (edgeId is null)
            {
                continue;
            }

            DumpElement[] edges = [.. dump.Where(candidate => candidate.Id == edgeId && candidate.Visible)];
            if (edges.Length != 1)
            {
                return element with { Verdict = Verdict.Missing, Detail = $"'{edgeId}', which it must be {(over ? "over" : "under")}, is not visible in the dump once" };
            }

            Box box = element.App!.Value;
            double past = over ? box.Y + box.H - edges[0].Y : edges[0].Y + edges[0].H - box.Y;
            if (past > Epsilon)
            {
                string where = over
                    ? FormattableString.Invariant($"ends {past:0.###} below the top of")
                    : FormattableString.Invariant($"starts {past:0.###} above the bottom of");
                element = element with { Verdict = Verdict.Miss, Detail = FormattableString.Invariant($"{element.Detail}; {where} '{edgeId}'") };
            }
        }

        return element;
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

    private static ComparedElement Judge(string id, JudgedValues judged, bool textSized, Box reference, Box app)
    {
        double across = textSized ? TextSizedTolerance : Tolerance;
        (JudgedValues Value, double Delta, double Allowed)[] deltas =
        [
            (JudgedValues.X, app.X - reference.X, across),
            (JudgedValues.Y, app.Y - reference.Y, Tolerance),
            (JudgedValues.W, app.W - reference.W, across),
            (JudgedValues.H, app.H - reference.H, Tolerance),
        ];
        bool within = deltas.All(delta => !judged.HasFlag(delta.Value) || Within(delta.Delta, delta.Allowed));
        string detail = string.Join(", ", deltas.Select(delta => Format(delta.Delta, judged.HasFlag(delta.Value))));
        return new ComparedElement(id, reference, app, within ? Verdict.Ok : Verdict.Miss, detail);
    }

    /// <summary>A value that was not judged is shown in parentheses.</summary>
    private static string Format(double delta, bool judged)
    {
        string text = FormattableString.Invariant($"{delta:+0.###;-0.###;0}");
        return judged ? text : $"({text})";
    }

    private static JudgedValues ReadJudgedValues(Expectation expectation)
    {
        if (expectation.Compare is not { } names)
        {
            return JudgedValues.All;
        }

        JudgedValues judged = JudgedValues.None;
        foreach (string? name in names)
        {
            judged |= name switch
            {
                "x" => JudgedValues.X,
                "y" => JudgedValues.Y,
                "w" => JudgedValues.W,
                "h" => JudgedValues.H,
                _ => throw new FidelityInputException($"'{expectation.Id}' compares '{name}', which is not one of x, y, w, h."),
            };
        }

        return judged != JudgedValues.None
            ? judged
            : throw new FidelityInputException($"'{expectation.Id}' compares nothing: list at least one of x, y, w, h, or leave 'compare' out.");
    }

    private static bool Within(double delta, double allowed) => Math.Abs(delta) <= allowed + Epsilon;

    [Flags]
    private enum JudgedValues
    {
        None = 0,
        X = 1,
        Y = 2,
        W = 4,
        H = 8,
        All = X | Y | W | H,
    }
}
