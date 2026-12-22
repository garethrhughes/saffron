using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a command the user's configuration names reaches into a folder an agent can write (<see cref="AgentTrees"/>; infosec over
/// feature 0035, M-1 and M-2). A commit or push that would run such a thing, as the user and with their SSH agent, is refused.
/// The git folders are not the tree: Saffron's sandbox keeps agents out of them. A path counts as inside when it is so as written or
/// once every link on the way is followed; one that cannot be resolved counts as inside. Nothing here is logged.
/// </summary>
internal static partial class WorkTreeReach
{
    /// <summary>What a shell splits a command's words at, besides white space.</summary>
    private static readonly char[] ShellBreaks = [';', '&', '|', '(', ')', '<', '>', '{', '}', '`'];

    /// <summary>What parts a list of paths in one word: <c>--path=/opt/a:/opt/b</c>.</summary>
    private static readonly char[] ListBreaks = [':', ',', ';'];

    /// <summary>The ways a command names its working folder, which is the work tree's top for every program git runs for a commit or a push.</summary>
    private static readonly string[] WorkingFolderWords = ["${PWD}", "$PWD", "$(pwd)", "`pwd`"];

    /// <summary>
    /// A command (a configuration hook's, a credential helper, <c>core.sshCommand</c>, ...) names a path inside one of the folders: a word of it
    /// with a <c>/</c> (or <c>~/</c>, or the working folder by <c>$PWD</c> or <c>$(pwd)</c>) that resolves there from the top of the tree git runs in, or a
    /// bare word that is a file at the top, which a shell would open as an argument. A credential helper's leading <c>!</c>, quotes and
    /// <c>name=</c> before a value are looked through. A path a command builds some other way at run time is not seen (risk R-086).
    /// </summary>
    public static bool CommandReaches(string command, AgentTrees trees)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(trees);
        string top = trees.RunsIn;
        string text = command.TrimStart().TrimStart('!');
        foreach (string word in WorkingFolderWords)
        {
            text = text.Replace(word, top, StringComparison.Ordinal);
        }

        // Its list is parted by what also ends a command, so it is read whole, in its quotes.
        if (QuotedLuaPath().Matches(text).SelectMany(set => set.Groups["value"].Value.Split(';')).Any(entry => entry.Length > 0 && !entry.StartsWith('$') && !IsFullPath(entry)))
        {
            return true;
        }

        foreach (string one in text.Split(ShellBreaks))
        {
            string[] words = [.. one.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(word => word.Replace("\"", string.Empty, StringComparison.Ordinal).Replace("'", string.Empty, StringComparison.Ordinal))];
            bool leading = true;
            for (int index = 0; index < words.Length; index++)
            {
                string word = words[index];
                leading &= Assignment().IsMatch(word);
                if (LoadsFrom(words.AsSpan(index), top, trees) || WordNames(word, leading, top, trees))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// A word names a path in a tree: as a whole, or after its last <c>=</c>. Of an option (<c>--root=/etc</c>) or a variable set before the
    /// program (<c>ROOT=/etc hook</c>), whose name has no <c>/</c>, only the value is a path.
    /// </summary>
    private static bool WordNames(string word, bool leading, string top, AgentTrees trees)
    {
        int first = word.IndexOf('=', StringComparison.Ordinal);
        bool valueOnly = first > 0 && (leading || word[0] == '-') && !word[..first].Contains('/', StringComparison.Ordinal);
        int last = word.LastIndexOf('=');
        bool options = LoadingVariable().Match(word).Groups["options"].Success; // Read by LoadsFrom: `-I/opt/lib` is no path as a whole.
        return (!options && WordReaches(valueOnly ? word[(first + 1)..] : word, top, trees)) || (last >= (options ? first + 1 : 0) && WordReaches(word[(last + 1)..], top, trees));
    }

    /// <summary>
    /// The first of <paramref name="words"/> sets a variable that decides what is run or loaded, to a folder or file that is in a tree or is
    /// no full path: <c>PATH=bin:$PATH</c>, <c>LD_PRELOAD=x.so</c>, <c>NODE_OPTIONS=--require=x</c>. Another variable in it is not looked into.
    /// </summary>
    private static bool LoadsFrom(ReadOnlySpan<string> words, string top, AgentTrees trees)
    {
        Match set = LoadingVariable().Match(words[0]);
        if (!set.Success)
        {
            return false;
        }

        string value = set.Groups["value"].Value;
        if (set.Groups["program"].Success)
        {
            // A command of its own, by a bare name or a path (which WordNames reads): only whether it takes its code from the folder is left.
            return FolderSearch.TakesCode(value + " " + string.Join(' ', words[1..].ToArray()));
        }

        if (set.Groups["options"].Success)
        {
            // A quoted value may go on over the next words, where nothing but such an option looks like one.
            string rest = value + " " + string.Join(' ', words[1..].ToArray());
            return LoadingOption().Matches(rest).Select(option => option.Groups["what"].Value).SelectMany(what => what.Split(ListBreaks)).Any(what => !IsFullPath(what) || WordReaches(what, top, trees));
        }

        // An empty entry of PATH is the folder the program runs in; an empty value of the others is as good as unset.
        return value.Length == 0
            ? set.Groups["name"].Value == "PATH"
            : value.Split([.. ListBreaks, ' ']).Any(entry => !entry.StartsWith('$') && (!IsFullPath(entry) || WordReaches(entry, top, trees)));
    }

    private static bool IsFullPath(string path) => path.StartsWith('/') || path.StartsWith('~') || path.StartsWith("file:///", StringComparison.Ordinal) || path.StartsWith("node:", StringComparison.Ordinal);

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\A(?:(?<options>NODE_OPTIONS|PERL5OPT|RUBYOPT|JAVA_TOOL_OPTIONS|JDK_JAVA_OPTIONS)|(?<program>GIT_SSH|GIT_SSH_COMMAND)|(?<name>PATH|PYTHONPATH|PYTHONHOME|PYTHONSTARTUP|NODE_PATH|PERL5LIB|PERLLIB|RUBYLIB|GEM_PATH|GEM_HOME|CLASSPATH|LD_PRELOAD|LD_LIBRARY_PATH|LD_AUDIT|DYLD_INSERT_LIBRARIES|DYLD_LIBRARY_PATH|BASH_ENV|GIT_EXEC_PATH|GIT_CONFIG_GLOBAL|GIT_CONFIG_SYSTEM|HOME|XDG_CONFIG_HOME|GNUPGHOME|ENV|LUA_PATH|LUA_CPATH|DOTNET_STARTUP_HOOKS))=(?<value>.*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoadingVariable();

    [GeneratedRegex(@"(?:\A|\s)(?:(?:--require|--import|--loader|--experimental-loader)[=\s]\s*|-r\s*|-Mlib=|-I\s*|-javaagent:|(?:-cp|-classpath|--class-path)[=\s]\s*|@)(?<what>\S*)", RegexOptions.CultureInvariant)]
    private static partial Regex LoadingOption();

    [GeneratedRegex("""(?<![A-Za-z0-9_])LUA_C?PATH=(?:'(?<value>[^']*)'|"(?<value>[^"]*)")""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedLuaPath();

    /// <summary>
    /// As <see cref="CommandReaches"/>, for a filter's command (issue #47), except that the plain arguments of git-lfs and git-crypt
    /// (<c>git-lfs clean -- %f</c>, <c>"git-crypt" smudge</c>) are not taken for files: they are subcommands, and a project may well have a
    /// file named <c>clean</c>. Only for a command that is that one program and such words, with nothing else a shell would read. The same for
    /// one <c>sed</c> substitution, whose slashes are no path. Any other also reaches when it takes its code from there (<see cref="FolderSearch"/>).
    /// </summary>
    public static bool FilterReaches(string command, AgentTrees trees)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (ReadsPathAsCode(command))
        {
            return true;
        }

        Match known = KnownFilter().Match(command);
        if (!known.Success && Sed().Match(command) is { Success: true } sed && !HasPath(sed.Groups["script"].Value) && Substitution().IsMatch(sed.Groups["script"].Value))
        {
            known = sed;
        }

        return known.Success ? CommandReaches(known.Groups["program"].Value, trees) : CommandReaches(command, trees) || FolderSearch.TakesCode(command);
    }

    /// <summary>
    /// Git writes <c>%f</c>, the file's path, in single quotes of its own and hands the line to a shell. Where the user's quotes are already
    /// open, or after a backslash, git's close them, and a file's name is read as shell code; the same when a shell is given the path as its
    /// script (<c>sh -c %f</c>, <c>eval</c>). An agent chooses the name.
    /// </summary>
    private static bool ReadsPathAsCode(string command)
    {
        char quote = '\0';
        for (int index = 0; index < command.Length; index++)
        {
            char one = command[index];
            if (one == '%' && index + 1 < command.Length)
            {
                if (command[index + 1] == 'f' && quote != '\0')
                {
                    return true;
                }

                index++; // `%%` is one plain percent sign.
            }
            else if (one == '\\' && quote != '\'')
            {
                if (HasPath(command[(index + 1)..Math.Min(index + 3, command.Length)]))
                {
                    return true;
                }

                index++;
            }
            else if (quote == '\0' && one is '\'' or '"')
            {
                quote = one;
            }
            else if (one == quote)
            {
                quote = '\0';
            }
        }

        return ShellReadsPath().IsMatch(command);
    }

    private static bool HasPath(string text) => text.Replace("%%", string.Empty, StringComparison.Ordinal).Contains("%f", StringComparison.Ordinal);

    [GeneratedRegex(@"(?<![\w./-])eval\s.*%f|\s-[A-Za-z]*c\s+%f", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ShellReadsPath();

    [GeneratedRegex("""\A"?(?<program>(?:[A-Za-z0-9._/~-]*/)?git-(?:lfs|crypt))"?(?: +[A-Za-z0-9%=_-]+)*\z""", RegexOptions.CultureInvariant)]
    private static partial Regex KnownFilter();

    /// <summary>
    /// <c>sed</c> with one substitution and nothing else: it reads its input and writes its output, whatever is in the folder. The script is
    /// bare, with nothing a shell reads in it (a <c>*</c> could match a name an agent made), or quoted; its flags are <c>g</c>, <c>I</c> and
    /// numbers, never <c>w</c> or <c>e</c>, which write a file and run a command.
    /// </summary>
    [GeneratedRegex("""\As(?<mark>[^\\\sA-Za-z0-9])(?:(?!\k<mark>)[^\\]|\\.)*\k<mark>(?:(?!\k<mark>)[^\\]|\\.)*\k<mark>[gI0-9]*\z""", RegexOptions.CultureInvariant)]
    private static partial Regex Substitution();

    /// <summary>The words of such a command: <c>sed</c>, its harmless options, and the one script <see cref="Substitution"/> reads.</summary>
    [GeneratedRegex(
        """
        \A(?<program>(?:[A-Za-z0-9._/~-]*/)?sed)(?:\ +-[Eru]+)*(?:\ +-[Eru]*e)?\ +
        (?:'(?<script>[^'\n]*)'
          |"(?<script>(?:[^"$`\\\n]|\\[^"$`\\\n])*)"
          |(?<script>[A-Za-z0-9/,:@%+_=.^-]+))\z
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Sed();

    /// <summary>A path a configuration value names, <c>~/</c> taken from the user's home and a relative one from <paramref name="from"/>.</summary>
    public static string FullPath(string written, string from)
    {
        ArgumentNullException.ThrowIfNull(written);
        string expanded = written == "~" || written.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), written[1..].TrimStart('/'))
            : written;
        return Path.GetFullPath(expanded, from);
    }

    /// <summary>The word, or one part of a list of paths in it, names a path in a tree.</summary>
    private static bool WordReaches(string word, string top, AgentTrees trees) =>
        PathReaches(word, top, trees) || (word.IndexOfAny(ListBreaks) >= 0 && word.Split(ListBreaks).Any(part => PathReaches(part, top, trees)));

    private static bool PathReaches(string word, string top, AgentTrees trees)
    {
        if (word.Length == 0)
        {
            return false;
        }

        if (word.Contains('/', StringComparison.Ordinal) || word == "~")
        {
            return trees.Contains(FullPath(word, top));
        }

        // A bare word is looked for at the top only as a file: a program a shell finds by PATH, never there.
        string atTop = Path.Combine(top, word);
        return (File.Exists(atTop) || new FileInfo(atTop).LinkTarget is not null) && trees.Contains(atTop);
    }
}
