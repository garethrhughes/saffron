using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a workflow step is sent (feature 0013, section 4.3, AC-6): the thread's task, then each <c>with:</c> value under
/// its name. Confidential (task text and returned fields): never logged, and never stored; a step's <c>step_started</c>
/// keeps only its size.
/// </summary>
public static class StepMessage
{
    /// <summary>The most of one value a step is sent, in UTF-16 characters (64 Ki).</summary>
    public const int MaxValueCharacters = 64 * 1024;

    /// <summary>The most of the whole message, in UTF-16 characters (256 Ki).</summary>
    public const int MaxMessageCharacters = 256 * 1024;

    public const string Heading = "## What you are given";

    /// <summary>What a reference to a step that has not run, a field it did not return, or <c>null</c>, is sent as.</summary>
    public const string None = "(none)";

    public const string CutNote = "(cut at 64 KiB)";

    private const string ItemMark = "- ";
    private const string ItemIndent = "  ";

    /// <summary>The JSON a step is shown: indented, and with letters written as themselves, for a model to read.</summary>
    private static readonly JsonWriterOptions Indented = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="resolve">A reference's value: the field of the step's latest completed execution, the task or an input; null for none.</param>
    public static string Compose(string task, AgentBlock step, Func<Reference, JsonElement?> resolve)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(resolve);
        if (step.With.Count == 0)
        {
            return Cut(task, MaxMessageCharacters);
        }

        StringBuilder message = new(task);
        message.Append("\n\n").Append(Heading);
        foreach (WithEntry given in step.With)
        {
            string value = Render(given.Value, resolve);
            message.Append("\n\n### ").Append(given.Name).Append('\n');
            message.Append(value.Length > MaxValueCharacters ? Cut(value, MaxValueCharacters) + "\n" + CutNote : value);
            if (message.Length >= MaxMessageCharacters)
            {
                break;
            }
        }

        return Cut(message.ToString(), MaxMessageCharacters);
    }

    /// <summary>The field <paramref name="fields"/> names inside <paramref name="output"/>; null when a part of the path is not there.</summary>
    public static JsonElement? Field(JsonElement output, IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        JsonElement current = output;
        foreach (string field in fields)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(field, out current))
            {
                return null;
            }
        }

        return current;
    }

    private static string Render(WithValue value, Func<Reference, JsonElement?> resolve) => value switch
    {
        WithLiteral literal => literal.Text,
        WithReference reference => Render(resolve(reference.Reference)),
        WithList list => string.Join('\n', list.Items.Select(item => ItemMark + Render(item, resolve).Replace("\n", "\n" + ItemIndent, StringComparison.Ordinal))),
        _ => None,
    };

    private static string Render(JsonElement? value) => value switch
    {
        null or { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => None,
        { ValueKind: JsonValueKind.String } text => text.GetString() ?? string.Empty,
        { ValueKind: JsonValueKind.Object or JsonValueKind.Array } structured => "```json\n" + IndentedJson(structured) + "\n```",
        { } other => other.GetRawText(),
    };

    private static string IndentedJson(JsonElement value)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, Indented))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>At most <paramref name="length"/> characters, never ending in half of a surrogate pair.</summary>
    private static string Cut(string text, int length)
    {
        if (text.Length <= length)
        {
            return text;
        }

        int end = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
        return text[..end];
    }
}
