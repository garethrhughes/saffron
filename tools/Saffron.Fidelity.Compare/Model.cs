using System.Text.Json.Serialization;

namespace Saffron.Fidelity.Compare;

/// <summary>A box in CSS pixels at 1x, origin at the top left of the window.</summary>
public readonly record struct Box(double X, double Y, double W, double H);

/// <summary>docs/design/reference/&lt;Frame&gt;.geometry.json.</summary>
public sealed record ReferenceFile(string Frame, IReadOnlyList<ReferenceElement> Elements);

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
public sealed record Expectation(string Id, string? Reference = null);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ReferenceFile))]
[JsonSerializable(typeof(ExpectationFile))]
[JsonSerializable(typeof(List<DumpElement>))]
internal sealed partial class FidelityJson : JsonSerializerContext;
