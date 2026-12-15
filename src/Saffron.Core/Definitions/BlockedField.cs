using System.Text.Json;
using Saffron.Core.Text;

namespace Saffron.Core.Definitions;

/// <summary>
/// The reserved returned field <c>blocked</c> (feature 0028, AC-5; ADR 0069, point 3): every agent may return it beside its
/// declared fields, to say the remaining problem is outside its task or cannot be fixed by it. It is never declared, never
/// refused as an extra field, kept cleaned of hidden characters and cut to <see cref="MostCharacters"/>. The agent's text is
/// confidential: never logged.
/// </summary>
public static class BlockedField
{
    public const string Name = "blocked";

    /// <summary>The most characters kept.</summary>
    public const int MostCharacters = 2000;

    /// <summary>The schema's description of the field: agent-facing, as the preamble's words are.</summary>
    public const string Description =
        "Only when nothing more can be done and another round would repeat the same result: why. Findings you chose not to do, "
        + "or that need a decision, go in your summary, not here. Leave it out otherwise.";

    /// <summary>What a <c>blocked</c> value is kept as: its text cleaned, trimmed and cut; null for one that is empty or not text.</summary>
    public static string? Clean(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string text;
        try
        {
            text = value.GetString() ?? string.Empty;
        }
        catch (InvalidOperationException)
        {
            // A lone surrogate: not text an agent can be shown back, nor the user.
            return null;
        }

        string cleaned = HiddenCharacters.Replace(text, keepLineBreaksAndTabs: true).Trim();
        if (cleaned.Length > MostCharacters)
        {
            int take = char.IsHighSurrogate(cleaned[MostCharacters - 1]) ? MostCharacters - 1 : MostCharacters;
            cleaned = cleaned[..take];
        }

        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>The <c>blocked</c> an agent's kept output carries, or null.</summary>
    public static string? Of(JsonElement output) =>
        output.ValueKind == JsonValueKind.Object && output.TryGetProperty(Name, out JsonElement value) ? Clean(value) : null;
}
