using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// Issue #35 (ADR 0030, amendment 1): a command with a <c>[ … ]</c> test or a <c>{ …; }</c> group, which the guard refused whatever
/// else it held. It now says nothing of one only when git is not mentioned and every part of the command is read for certain:
/// a positive check, as nothing else in the guard looks at what a command could run through a variable, a nested shell or a
/// form this lexer reads differently from bash. What fails it is unsure, as before. Commands with neither form are not checked.
/// </summary>
public static partial class GitGuard
{
    /// <summary>Words after which bash reads a command, so a group, or the command's own word, may follow.</summary>
    private static readonly HashSet<string> CommandFollows = new(StringComparer.Ordinal) { "if", "then", "elif", "else", "while", "until", "do", "!" };

    /// <summary>
    /// Commands whose arguments may expand: none runs an argument as a program or a script. Any other command may expand
    /// nothing, as Saffron cannot know that it does not (<c>env "$G" push</c>).
    /// </summary>
    private static readonly HashSet<string> RunsNoArgument = new(StringComparer.Ordinal)
    {
        "[", "test", "echo", "printf", "true", "false", ":", "exit", "return", "break", "continue", "shift", "cd", "pwd", "for", "select",
        "cat", "head", "tail", "wc", "ls", "grep", "cut", "tr", "uniq", "diff", "cmp", "basename", "dirname", "realpath", "readlink",
        "stat", "date", "sleep", "seq", "mkdir", "rmdir", "touch", "cp", "mv", "rm", "ln", "chmod", "tee", "dotnet",
    };

    /// <summary>
    /// Commands that run text or programs Saffron cannot see, or change what a later word means, whatever their arguments;
    /// and <c>case</c>, whose patterns' lone parentheses this lexer does not read.
    /// </summary>
    private static readonly HashSet<string> NeverRead = new(StringComparer.Ordinal)
    {
        "eval", "source", ".", "alias", "trap", "hash", "enable", "function", "coproc", "case", "xargs", "parallel", "su", "sudo", "ssh",
    };

    private static readonly HashSet<string> Shells = new(StringComparer.Ordinal) { "sh", "bash", "dash", "zsh", "ksh", "mksh", "ash", "fish", "csh", "tcsh", "busybox" };

    /// <summary>A test or a group is in the command, or in a substitution of it.</summary>
    private static bool HasTestOrGroup(Parsed parsed, int depth) =>
        parsed.HasTestOrGroup || (depth < DeepestNesting && parsed.Substitutions.Any(nested => HasTestOrGroup(Shell.Parse(nested), depth + 1)));

    /// <summary>Every simple command, in the substitutions too, is read for certain and runs only what it names.</summary>
    private static bool IsReadWhole(Parsed parsed, int depth) =>
        !parsed.Malformed && !parsed.Uncertain && depth < DeepestNesting
        && parsed.Commands.All(RunsOnlyWhatItNames)
        && parsed.Substitutions.All(nested => IsReadWhole(Shell.Parse(nested), depth + 1));

    private static bool RunsOnlyWhatItNames(IReadOnlyList<Word> simple)
    {
        IReadOnlyList<Word> words = [.. simple.SkipWhile(word => Shell.IsAssignment(word.Value) || (word.IsLiteral && CommandFollows.Contains(word.Value)))];
        if (words.Count == 0)
        {
            return true;
        }

        if (!words[0].IsLiteral)
        {
            return false;
        }

        string name = LastPart(words[0].Value);
        IReadOnlyList<Word> arguments = [.. words.Skip(1)];
        if (NeverRead.Contains(name))
        {
            return false;
        }

        if (Shells.Contains(name))
        {
            // Only a script by its name: no text of its own (-c), and nothing read from its input.
            Word? script = arguments.SkipWhile(word => word.IsLiteral && PlainShellOptions().IsMatch(word.Value)).FirstOrDefault();
            return script is not null && arguments.All(ReadsPlain) && !script.Value.StartsWith('-') && !IsStream().IsMatch(script.Value);
        }

        if (RunsNoArgument.Contains(name))
        {
            // -v reads its value as a variable's name, whose subscript bash evaluates.
            return !(name is "[" or "test" or "printf") || !arguments.Any(word => word.Value == "-v") || arguments.All(word => !word.Expands);
        }

        return arguments.All(word => ReadsPlain(word) && !Shells.Contains(LastPart(word.Value)));
    }

    /// <summary>The word is as written, and holds nothing a shell or a program it is given to could expand.</summary>
    private static bool ReadsPlain(Word word) => word.IsLiteral && !word.Value.Contains('$', StringComparison.Ordinal) && !word.Value.Contains('`', StringComparison.Ordinal);

    [GeneratedRegex("^-[euxv]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainShellOptions();

    [GeneratedRegex("^/(dev|proc)/", RegexOptions.CultureInvariant)]
    private static partial Regex IsStream();

    /// <summary>What <c>${…}</c> may hold: a name or its length; or a name with a plain default or a plain pattern taken off it.</summary>
    [GeneratedRegex(@"^\$\{(#?[A-Za-z0-9_@*?]+|[A-Za-z0-9_]+(:?[-+=?]|##?|%%?)[A-Za-z0-9_./*? -]*)\}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainExpansion();

    /// <summary>
    /// Text of a <c>$( … )</c> whose end this lexer may take to be elsewhere than bash does: a comment, a here-document, a
    /// <c>case</c>, or a double-quoted part with an escape or a substitution of its own.
    /// </summary>
    [GeneratedRegex("(^|[\\s;&|(){}])#|<<|(^|[^A-Za-z0-9_])case([^A-Za-z0-9_]|$)|\"[^\"]*[\\\\`][^\"]*\"|\"[^\"]*\\$\\([^\"]*\"", RegexOptions.CultureInvariant)]
    private static partial Regex HasUncertainEnd();
}
