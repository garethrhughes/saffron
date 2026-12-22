using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a command takes code from the folder it runs in, which for a program git runs is the work tree's top, though it names no path
/// there: an agent need only write the file it looks for. <c>python -m</c> and <c>-c</c> put that folder first on the import path; node
/// finds a bare module in its <c>node_modules</c>; <c>-I</c> with a relative folder does it for perl and ruby; <c>npx</c>, <c>make</c> and
/// their like run what the folder's own files say. Read from the words of the command: a script that does this inside is not seen, nor is
/// a program whose settings file in the folder is code (risk R-086).
/// </summary>
internal static partial class FolderSearch
{
    /// <summary>What ends one command of a shell line and starts another.</summary>
    private static readonly char[] CommandBreaks = [';', '&', '|', '(', ')', '`', '\n'];

    /// <summary>Programs that run what a file of the folder they start in names.</summary>
    private static readonly HashSet<string> Runners = new(StringComparer.Ordinal)
    {
        "npx", "npm", "pnpm", "pnpx", "yarn", "yarnpkg", "bun", "bunx", "deno", "bundle", "bundler", "rake", "make", "gmake", "just", "task",
        "uv", "poetry", "pipenv", "pdm", "hatch", "cargo", "go", "dotnet", "composer",
    };

    /// <summary>Words that only start the command after them, with their options and any number (<c>timeout 5</c>).</summary>
    private static readonly HashSet<string> Prefixes = new(StringComparer.Ordinal)
    {
        "env", "exec", "command", "nohup", "nice", "time", "timeout", "setsid", "xargs", "stdbuf", "sh", "bash", "dash", "zsh", "ksh", "if", "then", "do", "else", "!", "{",
    };

    private static readonly string[] NodeModuleOptions = ["-r", "--require", "--import", "--loader", "--experimental-loader"];
    private static readonly string[] NodeCodeOptions = ["-e", "--eval", "-p", "--print", "-pe"];

    public static bool TakesCode(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        foreach (string one in command.TrimStart().TrimStart('!').Split(CommandBreaks))
        {
            string[] words = [.. one.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(word => word.Replace("\"", string.Empty, StringComparison.Ordinal).Replace("'", string.Empty, StringComparison.Ordinal))
                .Where(word => word.Length > 0)];
            if (words.Any(SearchesByVariable) || RunsFromFolder(words))
            {
                return true;
            }

            for (int index = 0; index < words.Length; index++)
            {
                string program = Path.GetFileName(words[index]);
                ReadOnlySpan<string> rest = words.AsSpan(index + 1);
                if ((Python().IsMatch(program) && PythonTakes(rest)) || (program is "node" or "nodejs" && NodeTakes(rest, one))
                    || (program is "perl" or "ruby" && IncludesFolder(rest)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary><c>PYTHONPATH=.</c>, <c>PATH=bin:$PATH</c>: a search list set for the command with a folder that is not a full path. Another variable in it is not looked into.</summary>
    private static bool SearchesByVariable(string word)
    {
        Match set = SearchList().Match(word);
        return set.Success && set.Groups["folders"].Value.Split(':').Any(folder => !folder.StartsWith('/') && !folder.StartsWith('$') && !folder.StartsWith('~'));
    }

    private static bool RunsFromFolder(string[] words)
    {
        foreach (string word in words)
        {
            string program = Path.GetFileName(word);
            if (Runners.Contains(program))
            {
                return true;
            }

            if (!Prefixes.Contains(program) && !Assignment().IsMatch(word) && !word.StartsWith('-') && !char.IsAsciiDigit(word[0]))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// The interpreter's own options, up to its script: <c>-m</c>, <c>-c</c> or <c>-</c> with neither <c>-I</c> nor <c>-P</c> before it.
    /// <c>PYTHONSAFEPATH</c>, which git's children are given, is not enough by itself: an older Python does not know it, and <c>-E</c> drops it.
    /// </summary>
    private static bool PythonTakes(ReadOnlySpan<string> words)
    {
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (word == "-")
            {
                return true;
            }

            if (!word.StartsWith('-'))
            {
                return false;
            }

            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            for (int letter = 1; letter < word.Length; letter++)
            {
                switch (word[letter])
                {
                    case 'I' or 'P':
                        return false;
                    case 'm' or 'c':
                        return true;
                    case 'W' or 'X':
                        // Its value is the rest of the word, or the next one.
                        index += letter == word.Length - 1 ? 1 : 0;
                        letter = word.Length;
                        break;
                }
            }
        }

        return false;
    }

    /// <summary>A module by a name or a relative path (<c>-r x</c>), or code on the command line that loads one.</summary>
    private static bool NodeTakes(ReadOnlySpan<string> words, string whole)
    {
        for (int index = 0; index < words.Length && words[index].StartsWith('-'); index++)
        {
            int equals = words[index].IndexOf('=', StringComparison.Ordinal);
            string option = equals < 0 ? words[index] : words[index][..equals];
            if (NodeCodeOptions.Contains(option, StringComparer.Ordinal))
            {
                return whole.Contains("require", StringComparison.Ordinal) || whole.Contains("import", StringComparison.Ordinal);
            }

            if (NodeModuleOptions.Contains(option, StringComparer.Ordinal))
            {
                string module = equals >= 0 ? words[index][(equals + 1)..] : index + 1 < words.Length ? words[++index] : string.Empty;
                if (!module.StartsWith('/') && !module.StartsWith("file:///", StringComparison.Ordinal) && !module.StartsWith("node:", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Perl's and ruby's <c>-I</c> with a folder that is not a full path, and perl's <c>-Mlib=</c>.</summary>
    private static bool IncludesFolder(ReadOnlySpan<string> words)
    {
        const string Include = "-I";
        const string Library = "-Mlib=";
        for (int index = 0; index < words.Length && words[index].StartsWith('-'); index++)
        {
            string word = words[index];
            string? folder = word == Include ? (index + 1 < words.Length ? words[++index] : string.Empty)
                : word.StartsWith(Include, StringComparison.Ordinal) ? word[Include.Length..]
                : word.StartsWith(Library, StringComparison.Ordinal) ? word[Library.Length..]
                : null;
            if (folder is not null && !folder.StartsWith('/') && !folder.StartsWith('~'))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^(?:python|pypy)[0-9.]*[a-z]?$", RegexOptions.CultureInvariant)]
    private static partial Regex Python();

    [GeneratedRegex(@"^(?:PATH|PYTHONPATH|NODE_PATH|PERL5LIB|RUBYLIB)=(?<folders>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SearchList();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();
}
