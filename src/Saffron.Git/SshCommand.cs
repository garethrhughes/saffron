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
        if (ShellLine.Read(command) is not { Commands: [ShellWord[] line] } || line.Any(word => !word.IsPlain))
        {
            return null;
        }

        string[] words = [.. line.Select(word => word.Text)];

        int index = words.TakeWhile(word => Assignment().IsMatch(word)).Count();
        if (index == words.Length || Path.GetFileName(words[index]) is not ("ssh" or "ssh.exe"))
        {
            return null;
        }

        if ((index > 0 && commandReaches(string.Join(' ', words[..index]))) || FileReaches(words[index], trees))
        {
            return true;
        }

        // Ssh reads options after the host too; from the second word that is none, all is for the other computer.
        bool host = false;
        for (index++; index < words.Length; index++)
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

            string value = letter + 1 < word.Length ? word[(letter + 1)..] : ++index < words.Length ? words[index] : string.Empty;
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
