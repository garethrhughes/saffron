using System.Globalization;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a condition reads (feature 0016, section 1): a reference's value from the latest execution of its step, an input,
/// and whether a step's latest execution is a skip. Confidential: nothing read through it is logged.
/// </summary>
public interface IWorkflowValues
{
    /// <summary>
    /// The value, or null when the step never ran, was passed over in its latest execution, or the field is missing. Only an
    /// agent step's <c>with:</c> is given a passed-over step's last fields, marked with their round (feature 0026); a
    /// condition never reads them.
    /// </summary>
    JsonElement? Resolve(Reference reference);

    /// <summary>True when the step's latest execution is a skip (ADR 0058, point 2).</summary>
    bool IsSkipped(string stepId);

    /// <summary>
    /// Feature 0028, AC-1: the hash of the thread's diff as the round that is ending left it; empty for a thread that has no
    /// diff (the Scratchpad); null when it is not known, and then no round is judged unchanged.
    /// </summary>
    string? RoundDiff => null;

    /// <summary>Feature 0028, AC-1: the last round the loop <paramref name="loopKey"/> (<see cref="RoundFingerprint.Key"/>) recorded; null for none.</summary>
    RoundMark? LastRound(string loopKey) => null;

    /// <summary>
    /// ADR 0069, amendment 2: the step that just ran said it is blocked, and its round has changed the working tree so far, so
    /// the rest of the round still runs. False when the round changed nothing, or that is not known (the round then ends at once).
    /// </summary>
    bool BlockedRoundChanged => false;

    /// <summary>The round of the innermost loop the step's latest execution ran in; null for none, or outside every loop.</summary>
    int? RoundOf(string stepId) => null;

    /// <summary>Feature 0051, AC-15: some project of the repository's several has not passed its check on the files as they are, or that can't be told.</summary>
    bool IsCheckOwed => false;

    /// <summary>Feature 0051, AC-15: the later the higher, when the check step last ran to its end; -1 for never.</summary>
    int CheckOrder(string stepId) => -1;
}

/// <summary>A loop's round and its fingerprint, as its <c>condition</c> event recorded them (feature 0028, AC-1).</summary>
public sealed record RoundMark(int Round, string Fingerprint);

/// <summary>
/// Evaluates a parsed condition (feature 0016, section 1; ADR 0058, point 2). Pure; nothing is evaluated as code. A value
/// that is absent or JSON <c>null</c> is null: <c>== null</c> is true for it and every other comparison with it is false.
/// Equality is by JSON value (<c>1 == 1.0</c>); the orderings compare numbers only.
/// </summary>
public static class ConditionEvaluator
{
    public static bool Evaluate(Condition condition, IWorkflowValues values)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(values);
        return condition switch
        {
            CompareCondition compare => Compare(Value(values, compare.Reference), compare.Op, compare.Value),
            InCondition among => among.Values.Any(literal => Compare(Value(values, among.Reference), CompareOp.Equal, literal)),
            SkippedCondition skipped => values.IsSkipped(skipped.StepId),
            AllCondition all => all.Conditions.All(part => Evaluate(part, values)),
            AnyCondition any => any.Conditions.Any(part => Evaluate(part, values)),
            _ => throw new ArgumentOutOfRangeException(nameof(condition), "A condition of a kind this build does not know."),
        };
    }

    /// <summary>The value, with JSON <c>null</c> read as none.</summary>
    private static JsonElement? Value(IWorkflowValues values, Reference reference) =>
        values.Resolve(reference) is JsonElement value && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? value : null;

    private static bool Compare(JsonElement? value, CompareOp op, Literal literal)
    {
        if (value is not JsonElement present)
        {
            return op == CompareOp.Equal && literal.Kind == LiteralKind.Null;
        }

        return op switch
        {
            CompareOp.Equal => EqualTo(present, literal),
            CompareOp.NotEqual => !EqualTo(present, literal),
            _ => Order(present, literal) is int order && op switch
            {
                CompareOp.Greater => order > 0,
                CompareOp.Less => order < 0,
                CompareOp.GreaterOrEqual => order >= 0,
                _ => order <= 0,
            },
        };
    }

    private static bool EqualTo(JsonElement value, Literal literal) => (value.ValueKind, literal.Kind) switch
    {
        (JsonValueKind.String, LiteralKind.Text) => string.Equals(value.GetString(), literal.Text, StringComparison.Ordinal),
        (JsonValueKind.Number, LiteralKind.Number) => Order(value, literal) == 0,
        (JsonValueKind.True, LiteralKind.Boolean) => literal.Text == "true",
        (JsonValueKind.False, LiteralKind.Boolean) => literal.Text == "false",
        _ => false,
    };

    /// <summary>The order of a number against a number literal; null for anything else.</summary>
    private static int? Order(JsonElement value, Literal literal)
    {
        if (value.ValueKind != JsonValueKind.Number || literal.Kind != LiteralKind.Number)
        {
            return null;
        }

        if (!value.TryGetDouble(out double wide) || !double.TryParse(literal.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double other))
        {
            return null;
        }

        // Decimal where both sides fit it exactly, so 0.1 + 0.2 style rounding never decides; double otherwise, so a value
        // too small or too precise for a decimal (1e-30) is not read as 0 (review of stream A, nit).
        return value.TryGetDecimal(out decimal left) && Exact(left, wide)
            && decimal.TryParse(literal.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal right) && Exact(right, other)
            ? left.CompareTo(right)
            : wide.CompareTo(other);
    }

    /// <summary>True when <paramref name="parsed"/> holds the number <paramref name="wide"/> holds, so nothing was lost to a decimal.</summary>
    private static bool Exact(decimal parsed, double wide) => (double)parsed == wide;
}
