namespace Saffron.Contracts.Threads;

/// <summary>A text whose hidden characters Core has already drawn as codes (<c>\u{202E}</c>).</summary>
public static class CodedText
{
    /// <summary><paramref name="shown"/> in at most <paramref name="most"/> characters, the ellipsis included, never cut inside a drawn code or a surrogate pair.</summary>
    public static string Cut(string shown, int most)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 2);
        if (shown.Length <= most)
        {
            return shown;
        }

        int cut = most - 1;
        // A drawn code is "\\u{" and up to six digits and "}": one that starts before the cut and ends at or after it goes whole.
        int code = shown.AsSpan(0, Math.Min(shown.Length, cut + 3)).LastIndexOf("\\u{", StringComparison.Ordinal);
        if (code >= 0 && code < cut && shown.IndexOf('}', code) >= cut)
        {
            cut = code;
        }
        else if (char.IsHighSurrogate(shown[cut - 1]))
        {
            cut--;
        }

        return shown[..cut] + "\u2026";
    }
}
