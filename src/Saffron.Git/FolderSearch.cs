using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a command takes code from the folder it runs in, which for a program git runs is the work tree's top, though it names no path
/// there: an agent need only write the file it looks for. <c>python -m</c> and <c>-c</c> put that folder first on the import path; node
/// finds a bare module in its <c>node_modules</c>; <c>-I</c> with a relative folder does it for perl and ruby; <c>npx</c>, <c>make</c> and
/// their like run what the folder's own files say. (A variable such as <c>PYTHONPATH</c> is <see cref="WorkTreeReach"/>'s.) Read from the words of the command: a script that does this inside is not seen, nor is
/// a program whose settings file in the folder is code (risk R-086).
/// </summary>
internal static partial class FolderSearch
{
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

    public static bool TakesCode(string command) => Find(command) != CodeFrom.Nowhere;

    /// <summary>It does so by Python's import path alone, which <c>-P</c> or <c>-I</c> closes.</summary>
    public static bool TakesPythonModule(string command) => Find(command) == CodeFrom.PythonPath;

    private enum CodeFrom
    {
        Nowhere,
        PythonPath,
        Folder,
    }

    /// <param name="starts">False for a line that is an argument of some other program: only an interpreter in it counts.</param>
    private static CodeFrom Find(string command, bool starts = true)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (ShellLine.Read(command.TrimStart().TrimStart('!')) is not { } line)
        {
            return CodeFrom.Folder;
        }

        foreach (ShellWord[] words in line.Commands)
        {
            string[] texts = [.. words.Select(word => word.Text)];
            for (int index = 0; index < words.Length; index++)
            {
                string program = Path.GetFileName(texts[index]);
                ReadOnlySpan<string> rest = texts.AsSpan(index + 1);
                CodeFrom found = ShellLine.IsLine(words, index) ? Find(texts[index], starts: index > 0 && ShellLine.TakesLine(words[index - 1])) : CodeFrom.Nowhere;
                if (found != CodeFrom.Nowhere || (Python().IsMatch(program) && PythonTakes(rest)))
                {
                    return found != CodeFrom.Nowhere ? found : CodeFrom.PythonPath;
                }

                if ((program is "node" or "nodejs" && NodeTakes(rest)) || (program is "perl" or "ruby" && IncludesFolder(rest)))
                {
                    return CodeFrom.Folder;
                }
            }

            if (starts && RunsFromFolder(words))
            {
                return CodeFrom.Folder;
            }
        }

        return CodeFrom.Nowhere;
    }

    private static bool RunsFromFolder(ShellWord[] words)
    {
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index].Text;
            if (ShellLine.IsLine(words, index) && !Assignment().IsMatch(word))
            {
                return Find(word) != CodeFrom.Nowhere;
            }

            string program = Path.GetFileName(word);
            if (Runners.Contains(program))
            {
                return true;
            }

            if (!Prefixes.Contains(program) && !Assignment().IsMatch(word) && !word.StartsWith('-') && !char.IsAsciiDigit(word.FirstOrDefault()))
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
    private static bool NodeTakes(ReadOnlySpan<string> words)
    {
        for (int index = 0; index < words.Length && words[index].StartsWith('-'); index++)
        {
            int equals = words[index].IndexOf('=', StringComparison.Ordinal);
            string option = equals < 0 ? words[index] : words[index][..equals];
            if (NodeCodeOptions.Contains(option, StringComparer.Ordinal))
            {
                string code = string.Join(' ', words[index..].ToArray());
                return code.Contains("require", StringComparison.Ordinal) || code.Contains("import", StringComparison.Ordinal);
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

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();
}
