using System.Buffers;
using Saffron.Core.Commands.Registry;

namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0046, AC-6 (ADR 0086, point 7): the hosts a command that asks for the network names, when Saffron can read the whole of it:
/// each part is <c>curl</c> or <c>wget</c> with listed options only, or a reading program in a listed form, and each address is
/// written out. Null for anything else, and for a command that names no address: it fails closed, and the user is asked.
/// </summary>
/// <remarks>
/// A file read by default could change what a listed form does, so the option that turns it off is required: curl's <c>-q</c> or
/// <c>--disable</c> as its first argument, the only place curl looks for it (<c>~/.curlrc</c>); wget's <c>--no-config</c>
/// (<c>/etc/wgetrc</c>, <c>~/.wgetrc</c>) and <c>--no-netrc</c>, whose logins it would send.
/// </remarks>
internal static class NetworkCommand
{
    /// <summary>What a command can carry out in its queries, headers and user agents, all of them together.</summary>
    public const int MostSentCharacters = 200;

    /// <summary>The same with the paths and the host names, which carry as much: a limit on the queries alone is worth nothing.</summary>
    public const int MostCarriedCharacters = 500;

    /// <summary>The most addresses in a command, the same one twice as two.</summary>
    public const int MostAddresses = 3;

    /// <summary>The most percent escapes in a row: text a person can still read.</summary>
    private const int MostEscapesInARow = 3;

    private const string Scheme = "https://";
    private const string Port = ":443";

    /// <summary>The characters an address may have after its host, but <c>%</c>. No brackets or braces: curl reads them as many addresses.</summary>
    private static readonly SearchValues<char> AddressCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~/?:@!$&'()*+,;=");

    /// <summary>What an escape may stand for: a space, or punctuation an address must escape. Never a letter, a digit, a control or <c>%</c> itself.</summary>
    private static readonly SearchValues<char> Escapable = SearchValues.Create(" !\"#$&'()*+,/:;<=>?@[\\]^`{|}");

    /// <summary>
    /// Headers that ask for a form of the answer. Not <c>Host</c>, which would reach another site behind the same address, nor any that
    /// carries a login.
    /// </summary>
    private static readonly HashSet<string> Headers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Encoding", "Accept-Language", "Cache-Control", "If-Modified-Since", "If-None-Match", "User-Agent",
    };

    /// <summary>Names that mean the local network. <see cref="RegistryHosts"/> refuses this computer's own.</summary>
    private static readonly string[] LocalSuffixes = [".local", ".localdomain", ".internal", ".intranet", ".corp", ".lan", ".home", ".home.arpa", ".test"];

    /// <param name="systemProgram">Whether a program is found in the system's own folders (<see cref="SystemPrograms"/>).</param>
    /// <returns>The hosts in their canonical ASCII form, each once, in order; never empty.</returns>
    public static IReadOnlyList<string>? Hosts(string command, Func<string, bool> systemProgram)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(systemProgram);
        if (ShellWords.Parts(command) is not { } parts)
        {
            return null;
        }

        List<string> hosts = [];
        int sent = 0;
        int named = 0;
        int addresses = 0;
        foreach (IReadOnlyList<ShellWord> words in parts)
        {
            if (CommandAllowances.PartOf(words, systemProgram) is not { } part)
            {
                return null;
            }

            if (part.Program is not ("curl" or "wget"))
            {
                if (!CommandAllowances.IsReading(part, systemProgram))
                {
                    return null;
                }

                continue;
            }

            if (!systemProgram(part.Program) || Fetches(part) is not { } fetch)
            {
                return null;
            }

            sent += fetch.Sent;
            named += fetch.Named;
            addresses += fetch.Hosts.Count;
            foreach (string host in fetch.Hosts.Where(host => !hosts.Contains(host)))
            {
                hosts.Add(host);
            }
        }

        return addresses is > 0 and <= MostAddresses && sent <= MostSentCharacters && sent + named <= MostCarriedCharacters ? hosts : null;
    }

    /// <summary>
    /// What one <c>curl</c> or <c>wget</c> names and sends, or null when a word of it isn't listed: the host of each address, the characters of its
    /// queries, header values and user agents, and those of its paths and host names.
    /// </summary>
    private static (IReadOnlyList<string> Hosts, int Sent, int Named)? Fetches(CommandAllowances.CommandPart part)
    {
        bool curl = part.Program == "curl";
        List<(string Name, string? Value)> given = [];
        if ((curl ? Options.Curl : Options.Wget).Operands(part.Arguments, given: (name, value) => given.Add((name, value?.Text))) is not { } operands
            || !IgnoresDefaultFiles(curl, part.Arguments, given))
        {
            return null;
        }

        int sent = 0;
        List<string> addresses = [.. operands.Select(operand => operand.Text)];
        foreach ((string name, string? value) in given)
        {
            if (value is null)
            {
                continue;
            }

            if (name == "--url")
            {
                addresses.Add(value);
            }
            else if (!IsListedValue(curl, name, value))
            {
                return null;
            }
            else if (name is "-H" or "--header" or "-A" or "-U" or "--user-agent")
            {
                sent += SentBy(value);
            }
        }

        List<string> hosts = [];
        int length = 0;
        foreach (string address in addresses)
        {
            if (HostOf(address) is not { } named)
            {
                return null;
            }

            hosts.Add(named.Host);
            sent += named.Query;
            length += named.Host.Length + named.Path;
        }

        return (hosts, sent, length);
    }

    /// <summary>curl's first argument is its <c>-q</c>, alone or leading a cluster, or <c>--disable</c>; wget has both of its own.</summary>
    private static bool IgnoresDefaultFiles(bool curl, IReadOnlyList<ShellWord> arguments, List<(string Name, string? Value)> given) =>
        curl
            ? arguments.Count > 0 && (arguments[0].Text == "--disable" || arguments[0].Text.StartsWith("-q", StringComparison.Ordinal))
            : given.Any(option => option.Name == "--no-config") && given.Any(option => option.Name == "--no-netrc");

    /// <summary>Whether an option may have this value. An option with a value that isn't named here is refused, whatever <see cref="Options"/> lists.</summary>
    internal static bool IsListedValue(bool curl, string name, string value) => name switch
    {
        "-H" or "--header" => IsListedHeader(value),
        "-A" or "-U" or "--user-agent" => IsPrintable(value),
        "-X" or "--request" => value == "GET",
        "--proto" or "--proto-redir" => value == "=https",

        // "@file" reads one; "%output{file}" writes one.
        "-w" or "--write-out" => !value.StartsWith('@') && !value.Contains("%output", StringComparison.OrdinalIgnoreCase),
        "-o" or "--output" or "--output-dir" when curl => IsInFolder(value),
        "-O" or "--output-document" or "-P" or "--directory-prefix" when !curl => IsInFolder(value),
        "-n" when !curl => value is "v" or "c",

        // Times, counts and how progress is drawn: nothing they hold is sent.
        "-m" or "--max-time" or "--retry" or "--retry-delay" or "--retry-max-time" or "--max-redirs" or "--max-filesize" when curl => true,
        "-t" or "--tries" or "-T" or "--timeout" or "--read-timeout" or "--max-redirect" or "--progress" when !curl => true,
        "--connect-timeout" => true,
        _ => false,
    };

    /// <summary>A path that stays in the folder the command runs in as it is written, <c>-</c>, or <c>/dev/null</c>, which keeps nothing.</summary>
    private static bool IsInFolder(string path) =>
        path == "/dev/null" || (path.Length > 0 && path[0] is not ('/' or '~') && !path.Split('/').Contains(".."));

    /// <summary>A header by its listed name with a value after a colon: never curl's <c>@file</c>, nor its <c>Name;</c>.</summary>
    private static bool IsListedHeader(string header)
    {
        int colon = header.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && Headers.Contains(header[..colon]) && IsPrintable(header);
    }

    /// <summary>A header's value, without its listed name; a user agent whole.</summary>
    private static int SentBy(string value)
    {
        int colon = value.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && Headers.Contains(value[..colon]) ? value[(colon + 1)..].Trim().Length : value.Length;
    }

    private static bool IsPrintable(string value) => value.All(character => character is >= ' ' and <= '~');

    /// <summary>The host of a literal <c>https</c> address on port 443, canonical, how long its query is, and its path; null for any other word.</summary>
    private static (string Host, int Query, int Path)? HostOf(string address)
    {
        if (!address.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = address[Scheme.Length..];
        int end = rest.IndexOfAny(['/', '?']);
        string authority = end < 0 ? rest : rest[..end];
        string after = end < 0 ? string.Empty : rest[end..];
        string host = authority.EndsWith(Port, StringComparison.Ordinal) ? authority[..^Port.Length] : authority;
        if (!host.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.')
            || RegistryHosts.Check(host).Entry is not string canonical
            || LocalSuffixes.Any(suffix => canonical.EndsWith(suffix, StringComparison.Ordinal))
            || !IsReadable(after))
        {
            return null;
        }

        int question = after.IndexOf('?', StringComparison.Ordinal);
        int path = question < 0 ? after.Length : question;
        return (canonical, question < 0 ? 0 : after.Length - question - 1, path);
    }

    /// <summary>Only listed characters and escapes, and never a long run of escapes.</summary>
    private static bool IsReadable(string after)
    {
        int run = 0;
        for (int index = 0; index < after.Length; index++)
        {
            if (after[index] != '%')
            {
                if (!AddressCharacters.Contains(after[index]))
                {
                    return false;
                }

                run = 0;
                continue;
            }

            if (index + 2 >= after.Length || !char.IsAsciiHexDigit(after[index + 1]) || !char.IsAsciiHexDigit(after[index + 2])
                || !Escapable.Contains((char)Convert.ToByte(after.Substring(index + 1, 2), 16)) || ++run > MostEscapesInARow)
            {
                return false;
            }

            index += 2;
        }

        return true;
    }
}
