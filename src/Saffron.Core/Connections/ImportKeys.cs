using System.Buffers;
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

    /// <summary>From how many characters on a part of an address's path that mixes letters and digits may be a key.</summary>
    private const int LongPart = 20;

    /// <summary>Where a value in an address's query ends when the address is in a line with other words.</summary>
    private static readonly SearchValues<char> EndsInLine = SearchValues.Create("& \t\r\n\"'");

    private static readonly SearchValues<char> Quotes = SearchValues.Create(" \t\r\n\"'");

    private static readonly SearchValues<char> EndsOfPath = SearchValues.Create("?# \t\r\n\"'");

    /// <summary>In the arguments of a command, in order, no two over each other.</summary>
    public static IReadOnlyList<FoundKey> InArguments(string command, IReadOnlyList<string> arguments)
    {
        List<FoundKey> found = [];
        foreach (CommandSetting setting in CommandSettings.In(command, arguments))
        {
            found.Add(new FoundKey(setting.Place, setting.ValueStart, setting.ValueStart + setting.ValueIn(arguments).Length, setting.Name, setting));
        }

        // To docker and podman a user is a name and a group's.
        bool hasUsers = !CommandSettings.IsNamed(command, "docker") && !CommandSettings.IsNamed(command, "podman");
        for (int place = 0; place < arguments.Count; place++)
        {
            found.AddRange(AfterOption(place == 0 ? string.Empty : arguments[place - 1], arguments[place], hasUsers).Select(key => key with { Place = place }));
            found.AddRange(InText(arguments[place], hasUsers).Select(key => key with { Place = place }));
        }

        found.RemoveAll(key => IsPlace().IsMatch(arguments[key.Place][key.Start..key.End]));

        // Where one such setting ends can't be told, so all of the argument goes.
        found.AddRange(CommandSettings.FurtherOn(command, arguments).Select(mention => new FoundKey(mention.Place, 0, arguments[mention.Place].Length, null)));
        return Apart(found);
    }

    /// <summary>In one text by itself, such as a command or a name.</summary>
    public static IReadOnlyList<FoundKey> In(string text) => InArguments(string.Empty, [text]);

    /// <summary>In an address Saffron can use, which has neither a user name nor a key's name in its query: what is left is a key by its shape, or by how its part of the path looks.</summary>
    public static IReadOnlyList<FoundKey> InAddress(string address) => Apart([.. OfShape(address), .. InPath(address, Scheme().Match(address).Length)]);

    /// <summary>In one it can't use, whatever is wrong with it: all before the last <c>@</c>, and all from the first value of a key's name on, as nobody can say where it ends.</summary>
    public static IReadOnlyList<FoundKey> InRefusedAddress(string address)
    {
        if (address.Length > LongestLookedAt)
        {
            return [new FoundKey(0, 0, address.Length, null)];
        }

        int start = Scheme().Match(address).Length;
        List<FoundKey> found = [.. In(address), .. InPath(address, start)];
        int at = address.LastIndexOf('@');
        if (at > start)
        {
            found.Add(new FoundKey(0, start, at, null));
        }

        if (QueryName().Matches(address).FirstOrDefault(match => WebAddress.IsKeysName(match.Groups["name"].Value)) is Match first)
        {
            found.Add(new FoundKey(0, first.Index + first.Length, address.Length, first.Groups["name"].Value));
        }

        return Apart(found);
    }

    /// <summary>What an argument is by the one before it: <c>--api-key X</c>, <c>--header "Name: X"</c>, <c>--user me:X</c>, <c>bearer X</c>.</summary>
    private static IEnumerable<FoundKey> AfterOption(string option, string argument, bool hasUsers)
    {
        if (argument.Length == 0)
        {
            yield break;
        }

        if (EndsWithBearer().IsMatch(option) && !IsOption().IsMatch(argument))
        {
            yield return new FoundKey(0, 0, argument.Length, null);
        }

        if (!option.StartsWith('-') || option.Contains('=', StringComparison.Ordinal))
        {
            yield break;
        }

        if (IsHeaderOption(option))
        {
            (int start, string? name) = AfterColon(argument, 0);
            if (!IsBearer().IsMatch(argument[start..]))
            {
                yield return new FoundKey(0, start, argument.Length, name);
            }
        }
        else if (IsKeyOf(option, argument) && !IsOption().IsMatch(argument))
        {
            yield return new FoundKey(0, 0, argument.Length, option);
        }
        else if (hasUsers && IsUserOption(option) && PasswordOf().Match(argument) is { Success: true } user)
        {
            yield return Of(user.Groups["value"], option);
        }
    }

    private static bool IsUserOption(string option) => option is "-u" or "--user" or "--proxy-user";

    /// <summary>
    /// Whether what stands beside a name is a key: by the name, unless it is the name of a file, a variable, a name or a number that only has to do with one and
    /// the value has no known shape of a key. <c>bearer</c> says that the key comes next.
    /// </summary>
    private static bool IsKeyOf(string name, string value) =>
        WebAddress.IsKeysName(name) && !IsBearer().IsMatch(value) && (!IsAboutKey().IsMatch(name) || Shape().IsMatch(value));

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

    private static List<FoundKey> InText(string text, bool hasUsers)
    {
        if (text.Length > LongestLookedAt)
        {
            return [new FoundKey(0, 0, text.Length, null)];
        }

        List<FoundKey> found = [.. OfShape(text)];
        int begins = AfterQuotes(text, 0);
        int looked = 0;
        foreach (Match match in NameBeforeValue().Matches(text))
        {
            string name = match.Groups["name"].Value;
            bool hasSign = match.Groups["sign"].Success;
            int start = match.Index + match.Length;

            // The text is this one option or setting, perhaps in another's value: all that follows is its value. In a line for a shell it ends with the word.
            bool isWhole = hasSign && match.Index == begins;
            begins = isWhole ? AfterQuotes(text, start) : begins;
            if (start < looked || start == text.Length || (!hasSign && !name.StartsWith('-')))
            {
                continue;
            }

            if (IsHeaderOption(name))
            {
                (int from, string? header) = AfterColon(text, start);
                found.Add(new FoundKey(0, from, text.Length, header));
                break;
            }

            int end = isWhole ? text.Length : start + Word().Match(text, start).Length;
            string value = text[start..end];
            if (IsKeyOf(name, value) && (hasSign || !IsOption().IsMatch(value)))
            {
                found.Add(new FoundKey(0, start, end, name));
                looked = end;
            }
            else if (hasUsers && IsUserOption(name) && PasswordOf().Match(value).Groups["value"] is { Success: true } password)
            {
                found.Add(new FoundKey(0, start + password.Index, end, name));
            }
        }

        found.AddRange(QuotedNameBeforeValue().Matches(text).Where(match => IsKeyOf(match.Groups["name"].Value, match.Groups["value"].Value)).Select(match => Of(match.Groups["value"], match.Groups["name"].Value)));

        // A name and a colon, as a header's line is written.
        (int after, string? named) = AfterColon(text, 0);
        if (named is not null && IsKeyOf(named, text[after..]))
        {
            found.Add(new FoundKey(0, after, text.Length, named));
        }

        found.AddRange(Bearer().Matches(text).Concat(UserBeforeHost().Matches(text)).Select(match => Of(match.Groups["value"], null)));

        // A text that is one address ends where the text does; in a line, at a space or a quote.
        bool isAddress = SchemeInside().Match(text, begins) is { Success: true } first && first.Index == begins;
        foreach (Match match in QueryName().Matches(text))
        {
            int start = match.Index + match.Length;
            int length = isAddress ? text.AsSpan(start).IndexOf('&') : text.AsSpan(start).IndexOfAny(EndsInLine);
            if (WebAddress.IsKeysName(match.Groups["name"].Value))
            {
                found.Add(new FoundKey(0, start, length < 0 ? text.Length : start + length, match.Groups["name"].Value));
            }
        }

        foreach (Match scheme in SchemeInside().Matches(text))
        {
            int host = scheme.Index + scheme.Length;
            if (UserIn(text, host, scheme.Value, isAddress && scheme.Index == begins) is (int start, int end))
            {
                found.Add(new FoundKey(0, start, end, null));
            }

            if (scheme.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                found.AddRange(InPath(text, host));
            }
        }

        return found;
    }

    /// <summary>Where a text begins past the white space and quotes in front of it.</summary>
    private static int AfterQuotes(string text, int start) => text.AsSpan(start).IndexOfAnyExcept(Quotes) is >= 0 and int length ? start + length : text.Length;

    /// <summary>The long parts of an address's path that mix letters and digits: some services have the key there, and nothing else says so. Many are only an id.</summary>
    /// <param name="start">Where its host begins.</param>
    private static List<FoundKey> InPath(string text, int start)
    {
        List<FoundKey> found = [];
        int length = text.AsSpan(start).IndexOfAny(EndsOfPath);
        int end = length < 0 ? text.Length : start + length;
        int slash = text.IndexOf('/', start, end - start);
        while (slash >= 0)
        {
            int next = text.IndexOf('/', slash + 1, end - slash - 1);
            int stop = next < 0 ? end : next;
            ReadOnlySpan<char> part = text.AsSpan(slash + 1, stop - slash - 1);
            if (part.Length >= LongPart && part.ContainsAnyInRange('0', '9') && (part.ContainsAnyInRange('a', 'z') || part.ContainsAnyInRange('A', 'Z')))
            {
                found.Add(new FoundKey(0, slash + 1, stop, null));
            }

            slash = next;
        }

        return found;
    }

    /// <summary>
    /// What stands before an address's host. A name alone counts only on the web, where it is a key's place; elsewhere, as in <c>ssh://git@host</c>, it is just a name.
    /// </summary>
    /// <param name="isWhole">The text is this address, so a space is part of it.</param>
    private static (int Start, int End)? UserIn(string text, int start, string scheme, bool isWhole)
    {
        int space = isWhole ? -1 : text.AsSpan(start).IndexOfAny(' ', '\t', '\n');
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

    /// <summary>A name with what parts it from its value: an option's, a setting's in a line for a shell, or one of the text a database is reached by. Without the '=' only an option has one.</summary>
    [GeneratedRegex("""(?<=\A|[\s"';,=])(?<name>-{0,2}[A-Za-z_][A-Za-z0-9_.-]*)(?:(?<sign>\s*=\s*)|\s+)""", RegexOptions.CultureInvariant)]
    private static partial Regex NameBeforeValue();

    /// <summary>A word of a line for a shell from where it is asked for: what is in quotes, and what follows them at once. Quotes that aren't closed go on to the end.</summary>
    [GeneratedRegex("""\G(?:(?:\\*"[^"]*(?:"|\z)|\\*'[^']*(?:'|\z))+\S*|\S+)""", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    /// <summary>As JSON has it, also where its quotes have backslashes because it stands in another text.</summary>
    [GeneratedRegex(
        """(?<!\\)(?<slashes>\\*)(?<quote>["'])(?<name>[^"'\\]{1,100})\k<slashes>\k<quote>\s*:\s*\k<slashes>\k<quote>(?<value>(?:(?!(?<!\\)\k<slashes>\k<quote>).)+)""",
        RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex QuotedNameBeforeValue();

    /// <summary>A place another tool fills in, by its name and nothing else: no key, and the user is to see which.</summary>
    [GeneratedRegex("""\A\s*(?:Bearer\s+)?["']?\$\{[A-Za-z_][A-Za-z0-9_]*\}["']?\s*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsPlace();

    [GeneratedRegex(@"-(?:file|env|name|limit)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsAboutKey();

    [GeneratedRegex("""\A[\s"']*Bearer\s+(?<value>[\s\S]+)|\bBearer\s+(?<value>[^\s"']+)""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();

    [GeneratedRegex("""\A[\s"']*Bearer[\s"']*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsBearer();

    [GeneratedRegex("""\bBearer[\s"']*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EndsWithBearer();

    /// <summary>A user and a password as one word; two numbers are a user's and a group's.</summary>
    [GeneratedRegex("""\A["']?(?!\d+:\d+["']?\z)[^\s:/"']+:(?!//)(?<value>[\s\S]+)\z""", RegexOptions.CultureInvariant)]
    private static partial Regex PasswordOf();

    /// <summary><c>me:password@host</c> without a scheme. Not a package's or an image's version, nor an address of mail.</summary>
    [GeneratedRegex(
        """(?<=\A|[\s"'=])(?!(?:npm|jsr|github|gitlab|git|file|workspace|docker|oci|mailto|acct|sip):)[A-Za-z0-9._%+-]+:(?!/|[0-9]{1,5}/)(?<value>[^\s"'/]+)@(?!sha[0-9])[A-Za-z0-9\[]""",
        RegexOptions.CultureInvariant)]
    private static partial Regex UserBeforeHost();

    [GeneratedRegex(@"[?&;#](?<name>[^=&;#?\s]+)=", RegexOptions.CultureInvariant)]
    private static partial Regex QueryName();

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
        + @"|(?<![A-Za-z0-9])(?:fc|xai|pplx)-[A-Za-z0-9]{20,}|(?<![A-Za-z0-9])tvly-[A-Za-z0-9-]{20,}|gsk_[A-Za-z0-9]{20,}|sbp_[A-Za-z0-9_]{20,}|sb_secret_[A-Za-z0-9_-]{10,}"
        + @"|figd_[A-Za-z0-9_-]{20,}|shpat_[A-Za-z0-9]{20,}|glsa_[A-Za-z0-9_]{20,}|do[opr]_v1_[A-Za-z0-9]{20,}|ATATT[A-Za-z0-9_=-]{20,}"
        + @"|phx_[A-Za-z0-9]{20,}|sntry[su]_[A-Za-z0-9_+/=-]{20,}|(?<![A-Za-z0-9])(?:r8|secret)_[A-Za-z0-9]{20,}|AGE-SECRET-KEY-[0-9A-Z-]{20,}"
        + @"|(?<![A-Za-z0-9])SG\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}"
        + @"|(?<![A-Za-z0-9_-])eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(?:\.[A-Za-z0-9_-]*)?"
        + @"|-----BEGIN [A-Z ]*PRIVATE KEY[\s\S]*",
        RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
