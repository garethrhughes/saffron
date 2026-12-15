using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a loop's round came to (feature 0028, AC-1; ADR 0069, point 1), as one hash: the thread's diff as the round left it,
/// each <c>run</c> step's exit code and its sorted failing tests (or, when none were recognised, its output with every digit
/// removed), and each gate's decision and feedback. Two rounds with the same fingerprint changed nothing. Only the hash is
/// kept, on the loop's <c>condition</c> event; nothing it is made from is stored or logged.
/// </summary>
public static class RoundFingerprint
{
    /// <summary>What stands for a step that has no output, or whose latest execution is a skip.</summary>
    private const string Skipped = "skipped";

    /// <summary>A gate's accept, as its output's raw JSON.</summary>
    private const string AcceptAnswer = "\"accept\"";

    /// <summary>
    /// The loop a condition event's <paramref name="path"/> names, as one key: each frame's index, round and branch. The loop's
    /// own frame has no round, so every round of one run of the loop has the same key, and the same loop in another round of a
    /// loop around it another.
    /// </summary>
    public static string Key(IReadOnlyList<Frame> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return string.Join('/', path.Select(frame => string.Create(CultureInfo.InvariantCulture, $"{frame.Index}:{frame.Round}:{frame.Branch}")));
    }

    /// <summary>
    /// The round's fingerprint as <paramref name="values"/> hold it at the round's end, as 64 hex characters; null when it is not
    /// judged: the diff is not known, a gate in the round was answered with anything but accept (the user chose another round,
    /// so it is never unchanged; round 2 review), or the thread has no diff and no run step or gate gave the round anything to
    /// compare.
    /// </summary>
    public static string? Of(LoopBlock loop, IWorkflowValues values)
    {
        ArgumentNullException.ThrowIfNull(loop);
        ArgumentNullException.ThrowIfNull(values);
        if (values.RoundDiff is not string diff)
        {
            return null;
        }

        StringBuilder parts = new();
        parts.Append("diff\0").Append(diff).Append('\n');
        bool anyRan = false;
        foreach (WorkflowBlock block in new WorkflowDefinition(string.Empty, string.Empty, null, [], loop.Steps).AllBlocks())
        {
            if (block is not (RunBlock or GateBlock) || block.Own || block.Id is not string id)
            {
                continue;
            }

            JsonElement? output = values.IsSkipped(id) ? null : values.Resolve(new Reference(ReferenceKind.Step, id, []));
            parts.Append(block.Kind).Append('\0').Append(id).Append('\0');
            if (output is not JsonElement ran || ran.ValueKind != JsonValueKind.Object)
            {
                parts.Append(Skipped).Append('\n');
                continue;
            }

            if (block is GateBlock && Raw(ran, "decision") != AcceptAnswer)
            {
                return null;
            }

            anyRan = true;
            parts.Append(block is RunBlock ? OfRun(ran) : OfGate(ran)).Append('\n');
        }

        return diff.Length == 0 && !anyRan ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(parts.ToString())));
    }

    private static string OfRun(JsonElement output)
    {
        string exit = Raw(output, RunStepOutput.ExitCode);
        if (output.TryGetProperty(RunStepOutput.FailuresKnown, out JsonElement known) && known.ValueKind == JsonValueKind.True
            && output.TryGetProperty(RunStepOutput.Failures, out JsonElement names) && names.ValueKind == JsonValueKind.Array)
        {
            IEnumerable<string> sorted = names.EnumerateArray().Select(name => name.ValueKind == JsonValueKind.String ? name.GetString()! : name.GetRawText()).Order(StringComparer.Ordinal);
            return exit + "\0failures\0" + string.Join('\0', sorted);
        }

        // Nothing recognised: the output itself, without the digits a time or a count changes from one run to the next.
        string text = output.TryGetProperty(RunStepOutput.OutputField, out JsonElement written) && written.ValueKind == JsonValueKind.String ? written.GetString()! : string.Empty;
        string withoutDigits = string.Concat(text.Where(character => !char.IsAsciiDigit(character)));
        return exit + "\0output\0" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(withoutDigits)));
    }

    private static string OfGate(JsonElement output) => Raw(output, "decision") + "\0" + Raw(output, "feedback");

    private static string Raw(JsonElement output, string field) => output.TryGetProperty(field, out JsonElement value) ? value.GetRawText() : "none";
}
