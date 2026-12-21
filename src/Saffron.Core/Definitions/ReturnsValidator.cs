using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Saffron.Core.Definitions;

/// <summary>A reply checked against a declaration: the object when it matches, otherwise the reasons (never null both).</summary>
public sealed record ReturnsCheck(JsonElement? Output, IReadOnlyList<string> Problems)
{
    public bool IsValid => Output is not null;
}

/// <summary>
/// Checks a reply against an agent's <see cref="ReturnsDeclaration"/> (feature 0008, section 2). Core is the one judge:
/// a provider's own schema check is not relied on. Reasons are Saffron's fixed sentences naming the field and the type
/// expected, never a returned value, so they can be sent back to the agent and stored without carrying its output.
/// </summary>
public static class ReturnsValidator
{
    /// <summary>The most a reply may be, in UTF-8 bytes.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>The most items an array field may hold.</summary>
    public const int MaxItems = 1000;

    /// <summary>The most reasons reported; past it, one more says there are more.</summary>
    public const int MaxProblems = 20;

    public static ReturnsCheck Check(ReturnsDeclaration declaration, string? json)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        if (json is null)
        {
            return Refused("No JSON was returned.");
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            return Refused($"The JSON is larger than {MaxBytes / 1024} KiB.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return Refused("The reply is not valid JSON.");
        }

        using (document)
        {
            List<string> problems = [];
            try
            {
                CheckObject(document.RootElement, declaration.Fields, prefix: string.Empty, problems);
            }
            catch (InvalidOperationException)
            {
                // Review 0001, 3b m1: a field name that is not valid text (a lone surrogate escape) cannot be read at all (DQ-131, as built).
                return Refused("The reply is not valid text.");
            }

            if (problems.Count > MaxProblems)
            {
                problems = [.. problems.Take(MaxProblems), $"And {problems.Count - MaxProblems} more."];
            }

            if (problems.Count > 0)
            {
                return new ReturnsCheck(null, problems);
            }

            // Infosec review of 3b, L-2: the cap holds for the form that is kept, its fields in declaration order and its
            // text escaped as the event store writes it, which can be larger than the reply.
            JsonElement kept = WithBlocked(ReturnedJson.Ordered(declaration, document.RootElement), document.RootElement);
            return Encoding.UTF8.GetByteCount(kept.GetRawText()) > MaxBytes ? Refused($"The JSON is larger than {MaxBytes / 1024} KiB.") : new ReturnsCheck(kept, []);
        }
    }

    private static ReturnsCheck Refused(string reason) => new(null, [reason]);

    /// <summary>Feature 0028, AC-5: the kept object with the reply's <c>blocked</c>, cleaned and cut, after its declared fields; none when empty.</summary>
    private static JsonElement WithBlocked(JsonElement kept, JsonElement reply)
    {
        if (BlockedField.Of(reply) is not string blocked)
        {
            return kept;
        }

        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in kept.EnumerateObject())
            {
                property.WriteTo(writer);
            }

            writer.WriteString(BlockedField.Name, blocked);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private static void CheckObject(JsonElement element, IReadOnlyList<ReturnField> fields, string prefix, List<string> problems)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems.Add(prefix.Length == 0 ? "The reply is not a JSON object." : $"{prefix.TrimEnd('.')} is not an object.");
            return;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                problems.Add($"A field appears twice in {(prefix.Length == 0 ? "the reply" : prefix.TrimEnd('.'))}.");
                continue;
            }

            if (prefix.Length == 0 && property.Name == BlockedField.Name)
            {
                // Feature 0028, AC-5: reserved for every agent; text, or null for none.
                if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) || IsInvalidText(property.Value))
                {
                    problems.Add($"{BlockedField.Name} must be text.");
                }

                continue;
            }

            if (!fields.Any(field => field.Name == property.Name))
            {
                // The name is the model's, not the user's: it is not repeated.
                problems.Add($"{(prefix.Length == 0 ? "The reply" : prefix.TrimEnd('.'))} has a field that is not declared.");
            }
        }

        foreach (ReturnField field in fields)
        {
            string name = prefix + field.Name;
            if (!element.TryGetProperty(field.Name, out JsonElement value))
            {
                problems.Add($"{name} is missing.");
                continue;
            }

            CheckField(value, field, name, problems);
        }
    }

    private static void CheckField(JsonElement value, ReturnField field, string name, List<string> problems)
    {
        switch (field.Type)
        {
            case ReturnFieldType.Text:
                if (IsInvalidText(value))
                {
                    problems.Add(NotValidText(name));
                }
                else if (value.ValueKind != JsonValueKind.String || (!field.MayBeEmpty && string.IsNullOrWhiteSpace(value.GetString())))
                {
                    problems.Add($"{name} must be text, not empty.");
                }

                break;
            case ReturnFieldType.Number:
                if (value.ValueKind != JsonValueKind.Number)
                {
                    problems.Add($"{name} must be a number.");
                }

                break;
            case ReturnFieldType.Boolean:
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    problems.Add($"{name} must be true or false.");
                }

                break;
            case ReturnFieldType.OneOf:
                if (IsInvalidText(value))
                {
                    problems.Add(NotValidText(name));
                }
                else if (value.ValueKind != JsonValueKind.String || !field.Values.Contains(value.GetString(), StringComparer.Ordinal))
                {
                    problems.Add($"{name} must be one of: {string.Join(", ", field.Values)}.");
                }

                break;
            case ReturnFieldType.Path:
                if (IsInvalidText(value))
                {
                    problems.Add(NotValidText(name));
                }
                else if (!IsPath(value))
                {
                    problems.Add($"{name} must be a relative path in the working folder.");
                }

                break;
            case ReturnFieldType.Paths:
                CheckArray(value, name, problems, item => IsPath(item) ? null : "a relative path in the working folder");
                break;
            case ReturnFieldType.List:
                CheckArray(value, name, problems, item => item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()) ? null : "text, not empty");
                break;
            case ReturnFieldType.Objects:
                if (value.ValueKind != JsonValueKind.Array)
                {
                    problems.Add($"{name} must be a list of objects.");
                    break;
                }

                if (value.GetArrayLength() > MaxItems)
                {
                    problems.Add($"{name} has more than {MaxItems} items.");
                    break;
                }

                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    CheckObject(item, field.Fields, $"{name}[{index}].", problems);
                    index++;
                }

                break;
            default:
                throw new InvalidOperationException("Unknown field type.");
        }
    }

    private static void CheckArray(JsonElement value, string name, List<string> problems, Func<JsonElement, string?> item)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            problems.Add($"{name} must be a list.");
            return;
        }

        if (value.GetArrayLength() > MaxItems)
        {
            problems.Add($"{name} has more than {MaxItems} items.");
            return;
        }

        int index = 0;
        foreach (JsonElement element in value.EnumerateArray())
        {
            if (IsInvalidText(element))
            {
                problems.Add(NotValidText($"{name}[{index}]"));
            }
            else if (item(element) is string expected)
            {
                problems.Add($"{name}[{index}] must be {expected}.");
            }

            index++;
        }
    }

    /// <summary>
    /// A string that is not valid UTF-16 (a lone surrogate escape such as <c>\ud800</c>), which parses but cannot be read as
    /// text: <see cref="JsonElement.GetString"/> throws for it (review 0001, 3b m1).
    /// </summary>
    private static bool IsInvalidText(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            _ = value.GetString();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    // A field's text holds a lone surrogate (review 0001, 3b m1; DQ-131, as built: the agent reads it, not the user).
    private static string NotValidText(string name) => $"{name} is not valid text.";

    /// <summary>A relative path: a string, not empty, not rooted, no <c>..</c> part, no control or format character.</summary>
    private static bool IsPath(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } path)
        {
            return false;
        }

        // Infosec review of 3b, L-4: no format character either, which can show a path as another (U+202E, U+200B).
        if (path.Any(character => char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format) || path.StartsWith('/') || path.StartsWith('\\') || path.StartsWith('~') || (path.Length > 1 && path[1] == ':'))
        {
            return false;
        }

        return !path.Split('/', '\\').Any(part => part == "..");
    }
}
