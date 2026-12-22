using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <summary>
/// Whether a filter's <c>%f</c>, the name of a file an agent makes, could be run (ADR 0075, amendment 5). Git writes it in single quotes of its
/// own and hands the line to a shell, so a plain one is one word, and most programs take it for a file. A shell or an interpreter may
/// read it as code, an option, or (perl) a command to open: it gets one only after a script named in full right after it, and <c>sed</c>
/// only after <c>-e script --</c>. A line whose program or words the shell makes as it runs gets none. What any other program does with a name is not seen (risk R-086).
/// </summary>
internal static partial class FileNameAsCode
{
    public static bool Reads(string command) => ShellLine.Read(command) is not { } line || line.QuotesFileName
        || (line.Commands.Any(command => command.Any(word => HasName(word.Text))) && (line.Substitutes || line.Commands.Any(MayRunName)));

    public static bool IsQuoted(string command) => ShellLine.Read(command)?.QuotesFileName == true;

    private static bool MayRunName(ShellWord[] command)
    {
        string[] words = [.. command.Select(word => word.Text)];
        int first = 0;
        while (first < words.Length && (words[first] is "<" or ">" || Assignment().IsMatch(words[first]) || (words[first] == "env" && first + 1 < words.Length && !words[first + 1].StartsWith('-'))))
        {
            first += words[first] is "<" or ">" ? 2 : 1;
        }

        if (first < words.Length && !command[first].IsPlain)
        {
            return true;
        }

        // Their -c writes to the output, and takes no command.
        bool isCompressor = first < words.Length && Path.GetFileName(words[first]) is "gzip" or "bzip2" or "xz" or "zstd";
        return Enumerable.Range(first, Math.Max(0, words.Length - first)).Where(at => HasName(words[at])).Any(at =>
            at == first || (!isCompressor && (CommandOption().IsMatch(words[at - 1]) || CommandOption().IsMatch(words[at]))) || Enumerable.Range(first, at - first).Any(by => Path.GetFileName(words[by]) switch
            {
                "eval" or "trap" => true,
                "sed" => !Enumerable.Range(by, at - by).Any(end => end > by + 2 && words[end] == "--" && words[end - 2] == "-e"),
                "." or "source" when by != first => false,
                string program => RunsAnother().IsMatch(program) && (by + 1 == at || !words[by + 1].StartsWith('/')),
            }));
    }

    /// <summary><c>%f</c>, and not <c>%%f</c>, which git writes as a plain <c>%f</c>.</summary>
    private static bool HasName(string text) => text.Replace("%%", string.Empty, StringComparison.Ordinal).Contains("%f", StringComparison.Ordinal);

    /// <summary>A shell, an interpreter with or without a version, or a word that only starts the command after it.</summary>
    [GeneratedRegex(
        @"\A(?:(?:(?:ba|da|z|k|a|mk|fi|c|tc)?sh|perl|python|pypy|ruby|node|nodejs|php|lua|luajit|[gmn]?awk)[0-9.]*[a-z]?"
        + @"|env|exec|command|nohup|nice|ionice|time|timeout|setsid|xargs|stdbuf|sudo|doas|busybox|if|then|elif|else|while|until|do|!|\{|\.|source)\z", RegexOptions.CultureInvariant)]
    private static partial Regex RunsAnother();

    /// <summary>An option whose value is a command, and the name as that value: <c>-lc</c>, <c>--command=%f</c>.</summary>
    [GeneratedRegex(@"\A(?:-[A-Za-z]*c|--command)(?:\z|=?%f)", RegexOptions.CultureInvariant)]
    private static partial Regex CommandOption();

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*=", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();
}
