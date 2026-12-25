using System.Text.RegularExpressions;
using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>What looks like a key in a command's arguments or an address (feature 0042, AC-28).</summary>
/// <param name="Place">The text it is in.</param>
/// <param name="Name">The name beside it, as written; null when it has none.</param>
/// <param name="Setting">It is a setting as the Add form finds them (issue #86), its value and at most a quote or a space after it; null for any other.</param>
internal sealed record FoundKey(int Place, int Start, int End, string? Name, CommandSetting? Setting = null);

/// <summary>
/// Looks for keys by their place, a name beside them or a known shape. A help and not a wall: it can't recognise every key, and marks some texts that are none.
/// Pure, and nothing of a text is in what it throws.
/// </summary>
internal static partial class ImportKeys
{
    /// <summary>A longer text is hidden whole. No connection can have one (<see cref="ConnectionsFile.MaxArgumentLength"/>).</summary>
    private const int LongestLookedAt = ConnectionsFile.MaxArgumentLength;

    private const string Placeholder = "${";

    /// <summary>In the arguments of a command, in order, no two over each other.</summary>
    public static IReadOnlyList<FoundKey> InArguments(string command, IReadOnlyList<string> arguments)
    {
        List<FoundKey> found = [];
        foreach (CommandSetting setting in CommandSettings.In(command, arguments))
        {
            found.Add(new FoundKey(setting.Place, setting.ValueStart, setting.ValueStart + setting.ValueIn(arguments).Length, setting.Name, setting));
        }

        // Where one such setting ends can't be told, so all of the argument goes.
        found.AddRange(CommandSettings.FurtherOn(command, arguments).Select(mention => new FoundKey(mention.Place, 0, arguments[mention.Place].Length, null)));
        for (int place = 0; place < arguments.Count; place++)
        {
            found.AddRange(AfterOption(place == 0 ? string.Empty : arguments[place - 1], arguments[place]).Select(key => key with { Place = place }));
            found.AddRange(InText(arguments[place]).Select(key => key with { Place = place }));
        }

        return Apart(found);
    }

    /// <summary>In one text by itself, such as a command.</summary>
    public static IReadOnlyList<FoundKey> In(string text) => InArguments(string.Empty, [text]);

    /// <summary>In an address Saffron can use, which has neither a user name nor a key's name in its query: what is left is a key by its shape.</summary>
    public static IReadOnlyList<FoundKey> InAddress(string address) => Apart([.. OfShape(address)]);

    /// <summary>In one it can't use, whatever is wrong with it: all before the last <c>@</c>, and the value of every such name.</summary>
    public static IReadOnlyList<FoundKey> InRefusedAddress(string address)
    {
        if (address.Length > LongestLookedAt)
        {
            return [new FoundKey(0, 0, address.Length, null)];
        }

        List<FoundKey> found = [.. In(address)];
        int start = Scheme().Match(address).Length;
        int at = address.LastIndexOf('@');
        if (at > start)
        {
            found.Add(new FoundKey(0, start, at, null));
        }

        return Apart(found);
    }

    /// <summary>What an argument is by the option before it: <c>--api-key X</c>, <c>--header "Name: X"</c>.</summary>
    private static IEnumerable<FoundKey> AfterOption(string option, string argument)
    {
        if (!option.StartsWith('-') || option.Contains('=', StringComparison.Ordinal) || argument.Length == 0)
        {
            yield break;
        }

        if (IsHeaderOption(option))
        {
            (int start, string? name) = AfterColon(argument, 0);
            yield return new FoundKey(0, start, argument.Length, name);
        }
        else if (WebAddress.IsKeysName(option) && !IsOption().IsMatch(argument))
        {
            yield return new FoundKey(0, 0, argument.Length, option);
        }
    }

    private static bool IsHeaderOption(string option) => option is "-H" or "--header" or "--headers";

    /// <summary>Where a header's value begins, and its name; all of the text when it has no name.</summary>
    private static (int Start, string? Name) AfterColon(string text, int from)
    {
        int colon = text.IndexOf(':', from);
        if (colon < 0 || !ConnectionHeaderNames.HasForm(text[from..colon].Trim()))
        {
            return (from, null);
        }

        int start = colon + 1;
        while (start < text.Length && text[start] == ' ')
        {
            start++;
        }

        return (start, text[from..colon].Trim());
    }

    private static List<FoundKey> InText(string text)
    {
        if (text.Length > LongestLookedAt)
        {
            return [new FoundKey(0, 0, text.Length, null)];
        }

        List<FoundKey> found = [.. OfShape(text)];
        foreach (Match option in OptionWithValue().Matches(text))
        {
            string name = option.Groups["name"].Value;
            Group value = option.Groups["value"];
            if (IsHeaderOption(name))
            {
                (int start, string? header) = AfterColon(text, value.Index);
                found.Add(new FoundKey(0, start, text.Length, header));
            }
            else if (WebAddress.IsKeysName(name) && !IsOption().IsMatch(value.Value))
            {
                found.Add(new FoundKey(0, value.Index, value.Index + value.Length, name));
            }
        }

        // A name and a colon, as a header's line is written.
        (int from, string? named) = AfterColon(text, 0);
        if (named is not null && WebAddress.IsKeysName(named))
        {
            found.Add(new FoundKey(0, from, text.Length, named));
        }

        found.AddRange(Bearer().Matches(text).Select(match => Of(match.Groups["value"], null)));
        found.AddRange(QueryPart().Matches(text).Where(match => WebAddress.IsKeysName(match.Groups["name"].Value)).Select(match => Of(match.Groups["value"], match.Groups["name"].Value)));
        foreach (Match scheme in SchemeInside().Matches(text))
        {
            if (UserIn(text, scheme.Index + scheme.Length, scheme.Value) is (int start, int end))
            {
                found.Add(new FoundKey(0, start, end, null));
            }
        }

        return found;
    }

    /// <summary>
    /// What stands before an address's host. A name alone counts only on the web, where it is a key's place; elsewhere, as in <c>ssh://git@host</c>, it is just a name.
    /// </summary>
    private static (int Start, int End)? UserIn(string text, int start, string scheme)
    {
        int space = text.AsSpan(start).IndexOfAny(' ', '\t', '\n');
        ReadOnlySpan<char> rest = space < 0 ? text.AsSpan(start) : text.AsSpan(start, space);
        int end = rest.IndexOfAny('/', '?', '#');
        ReadOnlySpan<char> authority = end < 0 ? rest : rest[..end];
        int colon = authority.IndexOf(':');
        if (authority.LastIndexOf('@') is > 0 and int at)
        {
            return colon >= 0 || scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? (start, start + at) : null;
        }

        // A password with a '/' in it, written as it is: what follows the colon is no port then.
        return colon >= 0 && authority[(colon + 1)..].ContainsAnyExceptInRange('0', '9') && !authority.StartsWith("[") && rest.LastIndexOf('@') is > 0 and int last ? (start, start + last) : null;
    }

    private static IEnumerable<FoundKey> OfShape(string text) => text.Length > LongestLookedAt ? [new FoundKey(0, 0, text.Length, null)] : Shape().Matches(text).Select(match => Of(match, null));

    private static FoundKey Of(Group found, string? name) => new(0, found.Index, found.Index + found.Length, name);

    /// <summary>In order, with those that lie over each other made one. It is a setting when the first of them is: past a setting's value there is only a quote or a space in its argument.</summary>
    private static List<FoundKey> Apart(IReadOnlyList<FoundKey> found)
    {
        List<FoundKey> apart = [];
        foreach (FoundKey key in found.Where(key => key.End > key.Start).OrderBy(key => key.Place).ThenBy(key => key.Start).ThenBy(key => key.Setting is null))
        {
            if (apart.Count == 0 || apart[^1] is not FoundKey last || last.Place != key.Place || last.End <= key.Start)
            {
                apart.Add(key);
                continue;
            }

            apart[^1] = last with { End = Math.Max(last.End, key.End), Name = last.Name ?? key.Name };
        }

        return apart;
    }

    /// <summary>Whether a text names a place another tool fills in.</summary>
    public static bool HasPlaceholder(string text) => text.Contains(Placeholder, StringComparison.Ordinal);

    /// <summary>What follows an option without being its value: the next option. A key can begin with a hyphen, and two are taken for an option's only before a word.</summary>
    [GeneratedRegex(@"\A--[A-Za-z][A-Za-z0-9_-]{0,30}(?:=.*)?\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex IsOption();

    /// <summary>An option with its value in one text, by itself or in a line for a shell.</summary>
    [GeneratedRegex("""(?<=\A|[\s"'])(?<name>--?[A-Za-z][A-Za-z0-9_-]*)(?:=|\s+)(?<value>"[^"]+"|'[^']+'|\S+)""", RegexOptions.CultureInvariant)]
    private static partial Regex OptionWithValue();

    [GeneratedRegex("""\bBearer\s+(?<value>[^\s"']+)""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();

    [GeneratedRegex("""[?&;#](?<name>[^=&;#?\s]+)=(?<value>[^&;#\s"']+)""", RegexOptions.CultureInvariant)]
    private static partial Regex QueryPart();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9+.-]*:[/\\]*", RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"(?<![A-Za-z0-9+.-])[A-Za-z][A-Za-z0-9+.-]*://", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeInside();

    /// <summary>The forms in which well-known services make their keys.</summary>
    [GeneratedRegex(
        @"(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]{20,}"
        + @"|glpat-[A-Za-z0-9_-]{16,}"
        + @"|(?:(?<![A-Za-z])|(?<=ctx7))sk-[A-Za-z0-9_-]{16,}"
        + @"|[rsp]k_(?:live|test)_[A-Za-z0-9]{10,}"
        + @"|xox[a-z]-[A-Za-z0-9-]{10,}|xapp-[A-Za-z0-9-]{10,}"
        + @"|(?:AKIA|ASIA)[0-9A-Z]{16}"
        + @"|AIza[0-9A-Za-z_-]{30,}|ya29\.[0-9A-Za-z_-]{20,}"
        + @"|npm_[A-Za-z0-9]{30,}|hf_[A-Za-z0-9]{20,}|ntn_[A-Za-z0-9]{20,}|lin_api_[A-Za-z0-9]{20,}|pypi-[A-Za-z0-9_-]{40,}"
        + @"|(?<![A-Za-z0-9_-])eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(?:\.[A-Za-z0-9_-]*)?"
        + @"|-----BEGIN [A-Z ]*PRIVATE KEY[\s\S]*",
        RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
