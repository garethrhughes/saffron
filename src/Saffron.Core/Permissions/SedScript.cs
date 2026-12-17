namespace Saffron.Core.Permissions;

/// <summary>
/// A sed script that only prints (feature 0031, the table's sed row): <c>p</c> commands separated by <c>;</c>, each with no
/// address, one, or a range, where an address is a line number, <c>$</c> or <c>/regex/</c> (optionally <c>I</c> or
/// <c>M</c>), and a range's end may also be <c>+N</c>. No other command (<c>w</c>, <c>W</c>, <c>e</c>, <c>r</c>, <c>R</c>,
/// <c>s</c>), no <c>!</c>, no braces, no other delimiter.
/// </summary>
internal static class SedScript
{
    public static bool PrintsOnly(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        int at = 0;
        bool any = false;
        while (true)
        {
            SkipSpaces(script, ref at);
            if (at == script.Length)
            {
                return any;
            }

            if (Address(script, ref at, first: true))
            {
                SkipSpaces(script, ref at);
                if (at < script.Length && script[at] == ',')
                {
                    at++;
                    SkipSpaces(script, ref at);
                    if (!Address(script, ref at, first: false))
                    {
                        return false;
                    }

                    SkipSpaces(script, ref at);
                }
            }

            if (at == script.Length || script[at] != 'p')
            {
                return false;
            }

            at++;
            any = true;
            SkipSpaces(script, ref at);
            if (at == script.Length)
            {
                return true;
            }

            if (script[at] != ';')
            {
                return false;
            }

            at++;
            SkipSpaces(script, ref at);
            if (at < script.Length && script[at] == ';')
            {
                return false;
            }
        }
    }

    private static void SkipSpaces(string script, ref int at)
    {
        while (at < script.Length && script[at] == ' ')
        {
            at++;
        }
    }

    /// <summary>Reads one address at <paramref name="at"/>; false, with <paramref name="at"/> unmoved, when there is none.</summary>
    private static bool Address(string script, ref int at, bool first)
    {
        if (at >= script.Length)
        {
            return false;
        }

        char c = script[at];
        if (c == '$')
        {
            at++;
            return true;
        }

        if (char.IsAsciiDigit(c) || (!first && c == '+' && at + 1 < script.Length && char.IsAsciiDigit(script[at + 1])))
        {
            at++;
            while (at < script.Length && char.IsAsciiDigit(script[at]))
            {
                at++;
            }

            return true;
        }

        if (c != '/')
        {
            return false;
        }

        int end = at + 1;
        while (end < script.Length && script[end] != '/')
        {
            end += script[end] == '\\' ? 2 : 1;
        }

        if (end >= script.Length)
        {
            return false;
        }

        at = end + 1;
        while (at < script.Length && script[at] is 'I' or 'M')
        {
            at++;
        }

        return true;
    }
}
