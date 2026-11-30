using Saffron.Contracts.Input;

namespace Saffron.Core.Input;

/// <summary>How a platform writes shortcuts on key caps.</summary>
public enum KeyCapStyle
{
    /// <summary>Linux and Windows: words separated by spaces, "Ctrl K".</summary>
    Words,

    /// <summary>macOS: modifier symbols run together with the key, "⌘K".</summary>
    AppleSymbols,
}

/// <summary>
/// Writes a chord the way the platform's key caps do. Linux and Windows show and use Ctrl; macOS keeps the
/// Command symbol (ADR 0003, amendment of 2026-11-30; top-bar delta, section 2).
/// </summary>
public static class KeyCapText
{
    private const string WordSeparator = " ";

    public static string Describe(KeyChord chord, KeyCapStyle style) =>
        style == KeyCapStyle.AppleSymbols ? AppleSymbols(chord) : Words(chord);

    private static string Words(KeyChord chord)
    {
        List<string> parts = [];
        if (chord.Modifiers.HasFlag(KeyModifiers.Primary))
        {
            parts.Add("Ctrl");
        }

        if (chord.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (chord.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        parts.Add(chord.Key);
        return string.Join(WordSeparator, parts);
    }

    // Apple's order: Option, Shift, Command, then the key.
    private static string AppleSymbols(KeyChord chord) =>
        (chord.Modifiers.HasFlag(KeyModifiers.Alt) ? "⌥" : string.Empty)
        + (chord.Modifiers.HasFlag(KeyModifiers.Shift) ? "⇧" : string.Empty)
        + (chord.Modifiers.HasFlag(KeyModifiers.Primary) ? "⌘" : string.Empty)
        + chord.Key switch
        {
            KeyNames.Enter => "↵",
            KeyNames.Escape => "⎋",
            KeyNames.Tab => "⇥",
            _ => chord.Key,
        };
}
