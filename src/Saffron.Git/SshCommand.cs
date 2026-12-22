using System.Text;
using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether an <c>ssh</c> command line reaches into a folder an agent can write, read as ssh reads its options (ssh(1), ssh_config(5)):
/// <c>-i~/.ssh/work</c> and the value of <c>-o IdentityFile=...</c> are paths, <c>ProxyCommand</c> and its like are commands, and a
/// file that holds code or options (<c>-F</c>, <c>PKCS11Provider</c>) is one ssh loads. What ssh reads from the user's own files is not seen.
/// </summary>
internal static partial class SshCommand
{
    /// <summary>The one-letter options that take a value, and of those the ones that name a file; the last expand no <c>~</c> of their own.</summary>
    private const string Valued = "BbcDEeFIiJLlmOoPpQRSWw";
    private const string Paths = "iS";
    private const string LoadedPaths = "EFI";

    private static readonly HashSet<string> CommandOptions = new(StringComparer.OrdinalIgnoreCase) { "ProxyCommand", "LocalCommand", "RemoteCommand", "KnownHostsCommand", "XAuthLocation", "Match" };

    private static readonly HashSet<string> LoadedOptions = new(StringComparer.OrdinalIgnoreCase) { "PKCS11Provider", "SecurityKeyProvider", "Include" };

    /// <summary>Null when it is not one plain <c>ssh</c> command: it is then read as any other.</summary>
    /// <param name="commandReaches">How a command an option names is judged.</param>
    public static bool? Reaches(string command, AgentTrees trees, Func<string, bool> commandReaches)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(commandReaches);
        if (Words(command) is not { } words)
        {
            return null;
        }

        int index = words.TakeWhile(word => Assignment().IsMatch(word)).Count();
        if (index == words.Count || Path.GetFileName(words[index]) is not ("ssh" or "ssh.exe"))
        {
            return null;
        }

        if ((index > 0 && commandReaches(string.Join(' ', words[..index]))) || FileReaches(words[index], trees))
        {
            return true;
        }

        // Ssh reads options after the host too; from the second word that is none, all is for the other computer.
        bool host = false;
        for (index++; index < words.Count; index++)
        {
            string word = words[index];
            if (word.Length < 2 || word[0] != '-')
            {
                if (host)
                {
                    return false;
                }

                host = true;
                continue;
            }

            int letter = 1;
            while (letter < word.Length && !Valued.Contains(word[letter], StringComparison.Ordinal))
            {
                letter++;
            }

            if (letter == word.Length)
            {
                continue;
            }

            string value = letter + 1 < word.Length ? word[(letter + 1)..] : ++index < words.Count ? words[index] : string.Empty;
            char option = word[letter];
            if (option == 'o' ? OptionReaches(value, trees, commandReaches)
                : Paths.Contains(option, StringComparison.Ordinal) ? PathReaches(value, trees)
                : LoadedPaths.Contains(option, StringComparison.Ordinal) && FileReaches(value, trees))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary><c>NAME=value</c> or <c>NAME value</c>. One that cannot be read reaches, and so does a file ssh loads whose name it works out itself.</summary>
    private static bool OptionReaches(string option, AgentTrees trees, Func<string, bool> commandReaches)
    {
        Match read = NameAndValue().Match(option);
        if (!read.Success)
        {
            return true;
        }

        string name = read.Groups["name"].Value;
        string value = read.Groups["value"].Value;
        return CommandOptions.Contains(name)
            ? commandReaches(name.Equals("Match", StringComparison.OrdinalIgnoreCase) ? value.Replace("exec", ";", StringComparison.OrdinalIgnoreCase) : value)
            : (LoadedOptions.Contains(name) && value.AsSpan().ContainsAny("%$*?["))
                || ValueWord().Matches(value).Select(word => word.Groups["one"].Value).Any(word => LoadedOptions.Contains(name) ? FileReaches(word, trees) : PathReaches(word, trees));
    }

    /// <summary>A path ssh expands itself: <c>~</c>, <c>%d</c> and <c>${HOME}</c> are the user's home folder.</summary>
    private static bool PathReaches(string path, AgentTrees trees) => WorkTreeReach.PathReaches(Home().Replace(path, "~"), trees.RunsIn, trees);

    /// <summary>A path taken as it stands: a <c>~</c> the shell did not expand is a folder of that name.</summary>
    private static bool FileReaches(string path, AgentTrees trees) => WorkTreeReach.PathReaches(path.StartsWith('~') ? "./" + path : path, trees.RunsIn, trees);

    /// <summary>The words as a shell passes them, with <c>~/</c> and <c>$HOME</c> expanded; null when the line holds anything else a shell acts on.</summary>
    private static List<string>? Words(string command)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> words = [];
        StringBuilder word = new();
        bool started = false;
        char quote = '\0';
        for (int index = 0; index < command.Length; index++)
        {
            char one = command[index];
            if (quote == '\'' ? one == '\'' : quote == '"' ? one == '"' : one is '\'' or '"')
            {
                quote = quote == '\0' ? one : '\0';
                started = true;
            }
            else if (quote == '\'')
            {
                word.Append(one);
            }
            else if (one == '$' && HomeVariable().Match(command, index) is { Success: true } variable)
            {
                word.Append(home);
                started = true;
                index += variable.Length - 1;
            }
            else if (one is '$' or '`')
            {
                return null;
            }
            else if (one == '\\')
            {
                if (++index == command.Length || command[index] == '\n')
                {
                    return null;
                }

                word.Append(quote == '"' && command[index] is not ('"' or '\\' or '$' or '`') ? "\\" : string.Empty).Append(command[index]);
                started = true;
            }
            else if (quote == '"')
            {
                word.Append(one);
            }
            else if (one is ' ' or '\t')
            {
                End();
            }
            else if (one is '\n' or '\r' or ';' or '&' or '|' or '(' or ')' or '<' or '>' or '{' or '}' or '*' or '?' or '[' or '#')
            {
                return null;
            }
            else
            {
                bool isHome = one == '~' && !started && (index + 1 == command.Length || command[index + 1] is '/' or ' ' or '\t');
                word.Append(isHome ? home : one.ToString());
                started = true;
            }
        }

        End();
        return quote == '\0' ? words : null;

        void End()
        {
            if (started)
            {
                words.Add(word.ToString());
            }

            word.Clear();
            started = false;
        }
    }

    [GeneratedRegex(@"\G\$(?:HOME(?![A-Za-z0-9_])|\{HOME\})", RegexOptions.CultureInvariant)]
    private static partial Regex HomeVariable();

    [GeneratedRegex(@"\A(?:%d|\$\{HOME\})(?=/|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex Home();

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\A\s*(?<name>[A-Za-z0-9]+)(?:\s*=\s*|\s+)(?<value>.+)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NameAndValue();

    [GeneratedRegex("""
        "(?<one>[^"]*)"|(?<one>[^\s"]+)
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex ValueWord();
}
