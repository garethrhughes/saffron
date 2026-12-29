using System.Text.Json.Serialization;

namespace Saffron.Fidelity.Compare;

/// <summary>A box in CSS pixels at 1x, origin at the top left of the window.</summary>
public readonly record struct Box(double X, double Y, double W, double H);

/// <summary>The size of the window, in CSS pixels at 1x.</summary>
public sealed record Viewport(double W, double H);

/// <summary>docs/design/reference/&lt;Frame&gt;.geometry.json.</summary>
/// <param name="Viewport">What a dialog's buttons must be inside of; not asked where the file doesn't say.</param>
public sealed record ReferenceFile(string Frame, IReadOnlyList<ReferenceElement> Elements, Viewport? Viewport = null);

public sealed record ReferenceElement(string Tag, string Label, double X, double Y, double W, double H);

/// <summary>One entry of the app's geometry.json.</summary>
public sealed record DumpElement(string Id, bool Visible, double X, double Y, double W, double H);

/// <summary>
/// The elements a slice has built and must match, owned by the slice (tests/fidelity/*.json).
/// Every entry must be found in both files: a comparison that silently compares nothing cannot pass.
/// </summary>
public sealed record ExpectationFile(string Frame, IReadOnlyList<Expectation> Elements);

/// <param name="Id">The design id the app's element carries.</param>
/// <param name="Reference">
/// "tag:label" as the reference file writes it, with "#n" for the nth element of that tag and label.
/// Defaults to <paramref name="Id"/>.
/// </param>
/// <param name="Compare">
/// Which of "x", "y", "w" and "h" are judged against the tolerance. Defaults to all four. The others are
/// still shown, in parentheses, and never cause a miss.
/// </param>
/// <param name="TextSized">
/// A header control whose width comes from its words (DQ-111): GTK lays text out in whole pixels, so its x and w are
/// judged within <see cref="GeometryComparison.TextSizedTolerance"/>; y and h keep the usual tolerance.
/// </param>
/// <param name="Anchor">
/// The id of another element, in both files: the box's y is judged from the anchor's top, not the window's, so a panel that sits
/// higher or lower as a whole (WsDone under a strip of another height, DQ-221) still has every box inside it judged.
/// </param>
/// <param name="Above">
/// The id of another element in the dump: the box's bottom must be at or above that element's top in the app, whatever the reference
/// says, so a line drawn in its place but clipped under a footer is a defect (review of feature 0035 stream C).
/// </param>
/// <param name="Below">
/// The counterpart of <paramref name="Above"/>: the box's top must be at or below that element's bottom in the app, so a strip pushed
/// up over the body or the files is a defect (final review of feature 0035 stream C).
/// </param>
public sealed record Expectation(string Id, string? Reference = null, IReadOnlyList<string>? Compare = null, bool TextSized = false, string? Anchor = null, string? Above = null, string? Below = null);

/// <summary>
/// One entry of the app's samples.json: a point, in CSS pixels at 1x from the top left of the window, and
/// the colour its role has in the theme on screen.
/// </summary>
/// <param name="Expected">"#rrggbb".</param>
/// <param name="Within">
/// How many steps each channel may be off: 0, exact, for a flat fill; for the end of a gradient, whose last pixel is a 48th of it short of its colour (feature 0050).
/// </param>
public sealed record ColourSample(string Id, string Role, string Expected, double X, double Y, int Within = 0);

/// <summary>An input the tool cannot judge: the run is a usage error, never a pass or a defect.</summary>
public sealed class FidelityInputException(string message) : Exception(message);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ReferenceFile))]
[JsonSerializable(typeof(ExpectationFile))]
[JsonSerializable(typeof(List<DumpElement>))]
[JsonSerializable(typeof(List<ColourSample>))]
internal sealed partial class FidelityJson : JsonSerializerContext;
