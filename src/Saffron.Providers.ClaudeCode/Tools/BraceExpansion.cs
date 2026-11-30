using System.Globalization;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// The brace expansions of a Glob pattern, for the policy's check of each alternative (the second review of
/// slice 2a): <c>src/*.{ts,tsx}</c> is <c>src/*.ts</c> and <c>src/*.tsx</c>. Nested braces are followed. A brace with
/// no comma is kept as written, except a range: a range of numbers (<c>{1..3}</c>) can only give digits and is
/// kept as one digit, and any other range (<c>{a..z}</c>, <c>{.../}</c>) cannot be followed. Bounded: past
/// <c>limit</c> expansions, past <see cref="MostBraces"/> braces, or with a brace that is never closed, the pattern cannot be followed.
/// </summary>
internal static class BraceExpansion
{
    private const string Range = "..";

    /// <summary>The most braces a pattern may open: each is one level of recursion, so the depth is bounded too.</summary>
    private const int MostBraces = 64;

    /// <summary>Adds every expansion of <paramref name="pattern"/> to <paramref name="expansions"/>; false when it cannot be followed.</summary>
    public static bool TryExpand(string pattern, int limit, List<string> expansions)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(expansions);
        if (pattern.Count(character => character == '{') > MostBraces)
        {
            return false;
        }

        List<string>? found = Expand(pattern, limit);
        if (found is null)
        {
            return false;
        }

        expansions.AddRange(found);
        return true;
    }

    private static List<string>? Expand(string pattern, int limit)
    {
        int open = pattern.IndexOf('{', StringComparison.Ordinal);
        if (open < 0)
        {
            return [pattern];
        }

        int close = Closing(pattern, open);
        if (close < 0)
        {
            return null;
        }

        string prefix = pattern[..open];
        string body = pattern[(open + 1)..close];
        List<string>? suffixes = Expand(pattern[(close + 1)..], limit);
        List<string>? alternatives = Alternatives(body, limit);
        if (suffixes is null || alternatives is null || (long)suffixes.Count * alternatives.Count > limit)
        {
            return null;
        }

        List<string> expanded = new(alternatives.Count * suffixes.Count);
        foreach (string alternative in alternatives)
        {
            foreach (string suffix in suffixes)
            {
                expanded.Add(prefix + alternative + suffix);
            }
        }

        return expanded;
    }

    /// <summary>The alternatives of one brace's body, each expanded; null when they cannot be followed.</summary>
    private static List<string>? Alternatives(string body, int limit)
    {
        List<string> parts = TopLevelParts(body);
        if (parts.Count == 1)
        {
            if (body.Contains(Range, StringComparison.Ordinal))
            {
                return IsNumberRange(body) ? ["0"] : null;
            }

            // No comma: the braces are kept as written, and what is inside them is still expanded.
            List<string>? inner = Expand(body, limit);
            return inner?.Select(text => "{" + text + "}").ToList();
        }

        List<string> alternatives = [];
        foreach (string part in parts)
        {
            List<string>? expanded = Expand(part, limit);
            if (expanded is null || alternatives.Count + expanded.Count > limit)
            {
                return null;
            }

            alternatives.AddRange(expanded);
        }

        return alternatives;
    }

    /// <summary>Where the brace opened at <paramref name="open"/> closes, or -1.</summary>
    private static int Closing(string pattern, int open)
    {
        int depth = 0;
        for (int index = open; index < pattern.Length; index++)
        {
            if (pattern[index] == '{')
            {
                depth++;
            }
            else if (pattern[index] == '}' && --depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>The body split at its commas that are not inside a nested brace.</summary>
    private static List<string> TopLevelParts(string body)
    {
        List<string> parts = [];
        int depth = 0;
        int start = 0;
        for (int index = 0; index < body.Length; index++)
        {
            switch (body[index])
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(body[start..index]);
                    start = index + 1;
                    break;
                default:
                    break;
            }
        }

        parts.Add(body[start..]);
        return parts;
    }

    /// <summary><c>{1..3}</c> or <c>{-2..10..2}</c>: whole numbers, which expand to digits and signs only.</summary>
    private static bool IsNumberRange(string body)
    {
        string[] ends = body.Split(Range);
        return ends.Length is 2 or 3 && ends.All(end => int.TryParse(end, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
    }
}
