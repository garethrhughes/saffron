namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0046, AC-6, point 2: whether a command starts <c>curl</c> or <c>wget</c> with an option that sends data, a file or a login, that
/// reads its options from a file, or that changes the way there. The package registries are reachable without asking for the
/// network, so such a command is the user's to answer either way. A readable command is judged by the program's own arguments. In any other
/// (<c>env</c>, <c>bash -c</c>, <c>xargs</c>, a loop), so is what follows the program up to where its command ends, and the long options, and the
/// short ones no everyday option of another program looks like, count wherever they stand. It errs towards the user. What a shell puts together
/// can't be read from the text (<c>O=-u; curl $O a:b</c>, <c>echo '-u a:b' | xargs curl</c>): that is the checker's to refuse.
/// </summary>
internal static class SendForms
{
    private const string Curl = "curl";
    private const string Wget = "wget";

    /// <summary>curl 8.18.0's long options that do so. Older versions take a beginning of one, so that counts too.</summary>
    private static readonly string[] CurlLong =
    [
        "--data", "--data-ascii", "--data-binary", "--data-raw", "--data-urlencode", "--json", "--url-query", "--form", "--form-string", "--upload-file",
        "--config", "--variable", "--proxy", "--preproxy", "--proxy-user", "--socks4", "--socks4a", "--socks5", "--socks5-hostname", "--noproxy",
        "--resolve", "--connect-to", "--unix-socket", "--abstract-unix-socket", "--dns-servers", "--doh-url", "--interface", "--next",
        "--user", "--netrc", "--netrc-file", "--netrc-optional", "--oauth2-bearer", "--aws-sigv4", "--cookie", "--cert", "--key", "--quote",
        "--mail-from", "--mail-rcpt", "--telnet-option", "--ftp-port",
    ];

    /// <summary>GNU Wget 1.25.0's, which takes any beginning of a long option.</summary>
    private static readonly string[] WgetLong =
    [
        "--post-data", "--post-file", "--body-data", "--body-file", "--config", "--execute", "--input-file", "--input-metalink", "--user",
        "--password", "--ask-password", "--use-askpass", "--http-user", "--http-password", "--proxy-user", "--proxy-password", "--load-cookies",
        "--certificate", "--private-key", "--bind-address", "--dns-servers",
    ];

    /// <summary>curl's short options that do so, and those of them no everyday option of another program looks like.</summary>
    private const string CurlShort = "dFTKxubnEtQP:";
    private const string CurlShortAnywhere = "dFTK";

    /// <summary>The rest of curl's short options that take a value, which ends the word they stand in.</summary>
    private const string CurlTakesValue = "ACDehHmorUwXyYz";

    /// <summary>wget's: a list of addresses, and a line of its settings.</summary>
    private const string WgetShort = "ie";

    private const string WgetTakesValue = "aABDIlnoOPQRtTUwX";

    /// <summary>A settings file, or where one is looked for.</summary>
    private static readonly string[] SettingsFiles = ["curl_home", "curlrc", "wgetrc"];

    public static bool Matches(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string text = command.Replace("\\\n", string.Empty, StringComparison.Ordinal);
        IReadOnlyList<string> words = CommandText.Words(text);
        HashSet<string> programs = [.. words.Select(CommandText.ProgramOf).Where(IsFetcher)];
        if (programs.Count == 0)
        {
            return false;
        }

        if (SettingsFiles.Any(file => text.Contains(file, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return CommandText.PartsOf(text, IsFetcher) is { } parts
            ? parts.Where(part => IsFetcher(part.Program)).Any(part => Sends([.. part.Arguments.SelectMany(argument => Split(argument.Text))], part.Program, own: true))
            : programs.Any(program => Sends(words, program, own: false)) || CommandText.After(text, IsFetcher).Any(run => Sends(run.Words, run.Program, own: true));
    }

    private static bool IsFetcher(string program) => program is Curl or Wget;

    /// <summary>A long option and its value as two words, as <see cref="CommandText.Words"/> gives them.</summary>
    private static string[] Split(string word) => word.StartsWith("--", StringComparison.Ordinal) ? word.Split('=', 2) : [word];

    /// <param name="own">The words are the program's own arguments, or follow it, and are not every word of a text.</param>
    private static bool Sends(IReadOnlyList<string> words, string program, bool own)
    {
        bool curl = program == Curl;
        for (int index = 0; index < words.Count; index++)
        {
            string word = words[index];
            string next = index + 1 < words.Count ? words[index + 1] : string.Empty;
            if (word.StartsWith("--", StringComparison.Ordinal) ? LongSends(word, next, curl) : word.StartsWith('-') && ShortSends(word, next, curl, own))
            {
                return true;
            }
        }

        return false;
    }

    private static bool LongSends(string name, string value, bool curl)
    {
        if (name.Length > 4 && (curl ? "--request" : "--method").StartsWith(name, StringComparison.Ordinal))
        {
            return !OnlyReads(value);
        }

        return (name is "--header" or "--proxy-header" && value.StartsWith('@'))
            || (curl ? CurlLong : WgetLong).Any(option => option == name
                || (name.Length >= 4 && option.StartsWith(name, StringComparison.Ordinal) && !(curl ? Options.Curl : Options.Wget).Long.ContainsKey(name)));
    }

    /// <summary>A word of short options, read as the program reads it: up to one that takes the rest of the word as its value.</summary>
    private static bool ShortSends(string word, string next, bool curl, bool own)
    {
        for (int index = 1; index < word.Length; index++)
        {
            char option = word[index];
            string value = index + 1 < word.Length ? word[(index + 1)..] : next;
            if (curl ? (own ? CurlShort : CurlShortAnywhere).Contains(option, StringComparison.Ordinal) : own && WgetShort.Contains(option, StringComparison.Ordinal))
            {
                return true;
            }

            if (curl && option == 'X' && !OnlyReads(value))
            {
                return own || value.All(char.IsAsciiLetterUpper);
            }

            if (curl && option == 'H' && value.StartsWith('@'))
            {
                return true;
            }

            if ((curl ? CurlTakesValue + CurlShort : WgetTakesValue).Contains(option, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return false;
    }

    private static bool OnlyReads(string method) => method.ToUpperInvariant() is "GET" or "HEAD";
}
