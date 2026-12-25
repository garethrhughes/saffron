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

    /// <summary>Where a value of JSON that is no text, list or set ends.</summary>
    private static readonly SearchValues<char> EndsOfWord = SearchValues.Create(" \t\r\n,:{}[]\"'\\");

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
        return Apart(found, arguments);
    }

    /// <summary>In one text by itself, such as a command or a name.</summary>
    public static IReadOnlyList<FoundKey> In(string text) => InArguments(string.Empty, [text]);

    /// <summary>In an address Saffron can use, which has neither a user name nor a key's name in its query: what is left is a key by its shape, or by how its part of the path looks.</summary>
    public static IReadOnlyList<FoundKey> InAddress(string address) => Apart([.. OfShape(address), .. InPath(address, Scheme().Match(address).Length)], [address]);

    /// <summary>In one it can't use, whatever is wrong with it: all before the last <c>@</c>, and to the end, as nobody can say where a key ends,
    /// all after a key's name, after a <c>#</c>, and after the host's colon when that is no port.</summary>
    public static IReadOnlyList<FoundKey> InRefusedAddress(string address)
    {
        if (address.Length > LongestLookedAt)
        {
            return [new FoundKey(0, 0, address.Length, null)];
        }

        int start = RefusedScheme().Match(address).Length;
        List<FoundKey> found = [.. In(address), .. InPath(address, start)];
        int at = address.LastIndexOf('@');
        if (at > start)
        {
            found.Add(new FoundKey(0, start, at, null));
        }

        int fragment = address.IndexOf('#', start);
        if (fragment >= 0)
        {
            found.Add(new FoundKey(0, fragment + 1, address.Length, null));
        }

        if (NoPort().Match(address, start) is { Success: true } user && !IsPlace().IsMatch(user.Groups["port"].Value))
        {
            found.Add(new FoundKey(0, user.Groups["port"].Index, address.Length, null));
        }

        if (RefusedQueryName().Matches(address).FirstOrDefault(match => WebAddress.IsKeysName(match.Groups["name"].Value)) is Match first)
        {
            found.Add(new FoundKey(0, first.Index + first.Length, address.Length, first.Groups["name"].Value));
        }

        return Apart(found, [address]);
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
    /// the value has no known shape of a key; or it is a small number of tokens or a limit. <c>bearer</c> says that the key comes next.
    /// </summary>
    private static bool IsKeyOf(string name, string value) =>
        WebAddress.IsKeysName(name) && !IsBearer().IsMatch(value) && (!IsAboutKey().IsMatch(name) || Shape().IsMatch(value)) && !(IsCounts().IsMatch(name) && IsCount().IsMatch(value));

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

            int end = isWhole ? text.Length : WordEnd(text, start);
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

        found.AddRange(InJson(text));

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

    /// <summary>
    /// Where a word of a line for a shell ends: at white space, when it is plain or in one pair of quotes with nothing of a shell's in it. Where any other
    /// ends is a shell's to say, so it goes on to the end of the text.
    /// </summary>
    private static int WordEnd(string text, int start) => PlainWord().Match(text, start) is { Success: true } plain ? start + plain.Length : text.Length;

    /// <summary>What has a key's name in JSON, or in what is written nearly as JSON, whatever kind of value it is; but not <c>true</c>, <c>false</c> or <c>null</c>, which say nothing.</summary>
    private static IEnumerable<FoundKey> InJson(string text)
    {
        foreach (Match match in NameBeforeColon().Matches(text))
        {
            (int start, int end) = JsonValue(text, match.Index + match.Length);
            if (end > start && WebAddress.IsKeysName(match.Groups["name"].Value) && text[start..end] is not ("true" or "false" or "null") and string value && IsKeyOf(match.Groups["name"].Value, value))
            {
                yield return new FoundKey(0, start, end, match.Groups["name"].Value);
            }
        }
    }

    /// <summary>The value that begins there: a text without its quotes, a list or a set with its brackets, or a word. One that isn't closed goes on to the end.</summary>
    private static (int Start, int End) JsonValue(string text, int start)
    {
        if (OpensText(text, start) is int slashes)
        {
            int first = start + slashes + 1;
            int close = CloseOf(text, first, slashes);
            return (first, close < 0 ? text.Length : close - slashes);
        }

        if (start == text.Length || text[start] is not ('[' or '{'))
        {
            int length = text.AsSpan(start).IndexOfAny(EndsOfWord);
            return (start, length < 0 ? text.Length : start + length);
        }

        int depth = 0;
        for (int at = start; at < text.Length; at++)
        {
            if (OpensText(text, at) is int before)
            {
                at = CloseOf(text, at + before + 1, before);
                if (at < 0)
                {
                    break;
                }
            }
            else if (text[at] is '[' or '{')
            {
                depth++;
            }
            else if (text[at] is ']' or '}' && --depth == 0)
            {
                return (start, at + 1);
            }
        }

        return (start, text.Length);
    }

    /// <summary>How many backslashes stand before the quote a text begins with there, as it stands in another text; null when none begins.</summary>
    private static int? OpensText(string text, int start) =>
        text.AsSpan(start).IndexOfAnyExcept('\\') is >= 0 and int slashes && text[start + slashes] is '"' or '\'' ? slashes : null;

    /// <summary>The quote that closes a text: as the one before <paramref name="start"/>, with as many backslashes before it. -1 for none.</summary>
    private static int CloseOf(string text, int start, int slashes)
    {
        for (int at = text.IndexOf(text[start - 1], start); at >= 0; at = text.IndexOf(text[start - 1], at + 1))
        {
            int before = at;
            while (before > start && text[before - 1] == '\\')
            {
                before--;
            }

            if (at - before == slashes)
            {
                return at;
            }
        }

        return -1;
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
    /// <param name="isWhole">The text is this address, so a space is part of it, as it is of one in quotes.</param>
    private static (int Start, int End)? UserIn(string text, int start, string scheme, bool isWhole)
    {
        int before = start - scheme.Length - 1;
        int stop = isWhole ? -1 : text.AsSpan(start).IndexOfAny(' ', '\t', '\n');
        if (stop >= 0 && before >= 0 && text[before] is '"' or '\'')
        {
            // In quotes a space is part of it. A quote before the first space may be part of it too, so it never ends it sooner.
            stop = Math.Max(stop, text.IndexOf(text[before], start) - start);
        }

        ReadOnlySpan<char> rest = stop < 0 ? text.AsSpan(start) : text.AsSpan(start, stop);
        int end = rest.IndexOfAny('/', '?', '#');
        ReadOnlySpan<char> authority = end < 0 ? rest : rest[..end];
        int colon = authority.IndexOf(':');
        if (authority.LastIndexOf('@') is > 0 and int at)
        {
            return colon >= 0 || scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? (start, start + at) : null;
        }

        // A password with a '/' in it, written as it is: what follows the colon is no port then.
        ReadOnlySpan<char> port = authority[(colon + 1)..].TrimEnd("\"'\\;,)");
        if (colon < 0 || authority.StartsWith("[") || !port.ContainsAnyExceptInRange('0', '9') || IsPlace().IsMatch(port))
        {
            return null;
        }

        // Or with a space in it, where no quotes say how far the address goes: the last '@' before the next address is the furthest it can end.
        int reach = rest.Contains('@') ? start + rest.Length : SchemeInside().Match(text, start) is { Success: true } next ? next.Index : text.Length;
        return text.AsSpan(start, reach - start).LastIndexOf('@') is > 0 and int last ? (start, start + last) : null;
    }

    private static IEnumerable<FoundKey> OfShape(string text) => text.Length > LongestLookedAt ? [new FoundKey(0, 0, text.Length, null)] : Shape().Matches(text).Select(match => Of(match, null));

    private static FoundKey Of(Group found, string? name) => new(0, found.Index, found.Index + found.Length, name);

    /// <summary>
    /// In order, with those that lie over each other made one. It is a setting when the first of them is, or when only quotes and white space stand before the
    /// setting's value: past that there is only a quote or a space in its argument.
    /// </summary>
    private static List<FoundKey> Apart(IReadOnlyList<FoundKey> found, IReadOnlyList<string> texts)
    {
        List<FoundKey> apart = [];
        foreach (FoundKey key in found.Where(key => key.End > key.Start).OrderBy(key => key.Place).ThenBy(key => key.Start).ThenBy(key => key.Setting is null))
        {
            if (apart.Count == 0 || apart[^1] is not FoundKey last || last.Place != key.Place || last.End <= key.Start)
            {
                apart.Add(key);
                continue;
            }

            bool isSetting = last.Setting is null && key.Setting is not null && AfterQuotes(texts[key.Place], last.Start) >= key.Start;
            apart[^1] = last with { End = Math.Max(last.End, key.End), Name = isSetting ? key.Name : last.Name ?? key.Name, Setting = isSetting ? key.Setting : last.Setting };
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

    /// <summary>With no backslash, no quote but a pair around it, and no place that can hold a space: <c>$(...)</c>, <c>${X:-...}</c>, backticks, brackets and braces.</summary>
    [GeneratedRegex(
        """\G(?:(?<slashes>\\*)(?<quote>["'])(?:\$\{[A-Za-z0-9_]+\}|[^"'\\`({])*\k<slashes>\k<quote>)?(?:\$\{[A-Za-z0-9_]+\}|[^\s"'\\`({])*(?=\s|\z)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex PlainWord();

    /// <summary>As JSON has it, also where its quotes have backslashes because it stands in another text; or without quotes, after a brace or a comma.</summary>
    [GeneratedRegex(
        """(?<!\\)(?<slashes>\\*)(?<quote>["'])(?<name>[^"'\\]{1,100})\k<slashes>\k<quote>\s*:\s*|[{,]\s*(?<name>[A-Za-z_$][A-Za-z0-9_$.-]*)\s*:\s*""",
        RegexOptions.CultureInvariant)]
    private static partial Regex NameBeforeColon();

    /// <summary>A place another tool fills in, by its name and nothing else: no key, and the user is to see which.</summary>
    [GeneratedRegex("""\A\s*(?:Bearer\s+)?["']?\$\{[A-Za-z_][A-Za-z0-9_]*\}["']?\s*\z""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsPlace();

    [GeneratedRegex(@"-(?:file|env|name|limit)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsAboutKey();

    [GeneratedRegex(@"(?:tokens|limit)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IsCounts();

    [GeneratedRegex("""\A["']?[0-9]{1,7}["']?\z""", RegexOptions.CultureInvariant)]
    private static partial Regex IsCount();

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

    /// <summary>With white space before its '=' or in place of it, or with neither.</summary>
    [GeneratedRegex(@"[?&;#](?<name>[^=&;#?\s]+)(?:\s*=|\s+|(?=[&;#]))", RegexOptions.CultureInvariant)]
    private static partial Regex RefusedQueryName();

    /// <summary>What stands after a host's colon and is no number: a password, when the '@' was forgotten.</summary>
    [GeneratedRegex(@"\G(?:\[[^\]/?#]*\]|[^:/?#\[]*):(?<port>[^/?#]*[^/?#0-9][^/?#]*)", RegexOptions.CultureInvariant)]
    private static partial Regex NoPort();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9+.-]*:[/\\]*", RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    /// <summary>A word and a colon with no slash is a scheme only when it is the web's: else it may be a user, and a password after it.</summary>
    [GeneratedRegex(@"\A(?:https?:[/\\]*|(?:[A-Za-z][A-Za-z0-9+.-]*:)?[/\\]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RefusedScheme();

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
