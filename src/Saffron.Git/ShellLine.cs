using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Saffron.Git;

/// <param name="Text">Without its quotes and backslashes; <c>~/</c> at its start and <c>$HOME</c> are the user's home folder.</param>
/// <param name="IsPlain">False when the shell would still act on something in it (<c>$X</c>, <c>`x`</c>, <c>*</c>), or it is <c>&lt;</c> or <c>&gt;</c>, or has a brace.</param>
internal sealed record ShellWord(string Text, bool IsPlain);

/// <summary>A line of configuration that git hands to a shell, as the shell splits it: its commands, each as its words.</summary>
/// <param name="QuotesFileName">A <c>%f</c> is inside quotes or after a backslash, where the quotes git writes around the name close them.</param>
/// <param name="Substitutes">It has a command substitution, <c>$(x)</c> or <c>`x`</c>.</param>
internal sealed partial record ShellLine(IReadOnlyList<ShellWord[]> Commands, bool QuotesFileName, bool Substitutes)
{
    private static readonly SearchValues<char> LineCharacters = SearchValues.Create(" \t\r\n;&|()`<>");
    private static readonly SearchValues<char> Breaks = SearchValues.Create("\n;&|()`<>");

    /// <summary>Null for a line that ends inside quotes or in a backslash, or that a backslash joins to the next: a caller refuses it.</summary>
    public static ShellLine? Read(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<ShellWord[]> commands = [];
        List<ShellWord> words = [];
        StringBuilder? word = null;
        bool isPlain = true;
        bool quotesName = false;
        bool substitutes = false;
        char quote = '\0';
        for (int index = 0; index < line.Length; index++)
        {
            char one = line[index];
            ReadOnlySpan<char> rest = line.AsSpan(index + 1);
            substitutes |= quote != '\'' && (one == '`' || (one == '$' && rest.StartsWith("(")));
            if (one == '%' && rest.StartsWith("%"))
            {
                Add("%%");
                index++;
            }
            else if (one is '\'' or '"' && (quote == '\0' || quote == one))
            {
                quote = quote == '\0' ? one : '\0';
                Add(string.Empty);
            }
            else if (one == '\\' && quote != '\'')
            {
                if (rest.IsEmpty || rest[0] == '\n')
                {
                    return null;
                }

                quotesName |= rest.StartsWith("%f");
                Add((quote == '"' && rest[0] is not ('"' or '\\' or '$' or '`') ? "\\" : string.Empty) + rest[0]);
                index++;
            }
            else if (one == '$' && quote != '\'' && HomeVariable().Match(line, index) is { Success: true } variable)
            {
                Add(home);
                index += variable.Length - 1;
            }
            else if (quote != '\0')
            {
                quotesName |= one == '%' && rest.StartsWith("f");
                isPlain &= quote == '\'' || one is not ('$' or '`');
                Add(one.ToString());
            }
            else if (one is ' ' or '\t' or '\r')
            {
                End();
            }
            else if (one is '<' or '>' || (one is '{' or '}' && word is null && (rest.IsEmpty || LineCharacters.Contains(rest[0]))))
            {
                End();
                words.Add(new ShellWord(one.ToString(), IsPlain: false));
            }
            else if (one == '&' && word is null && index > 0 && line[index - 1] is '<' or '>')
            {
                // `2>&1`: the command goes on.
            }
            else if (Breaks.Contains(one))
            {
                End();
                commands.Add([.. words]);
                words.Clear();
            }
            else
            {
                isPlain &= one is not ('$' or '*' or '?' or '[' or '{' or '}') && (one != '#' || word is not null);
                Add(one == '~' && word is null && (rest.IsEmpty || rest[0] is '/' or ' ' or '\t') ? home : one.ToString());
            }
        }

        End();
        commands.Add([.. words]);
        return quote == '\0' ? new ShellLine(commands, quotesName, substitutes) : null;

        void Add(string text) => (word ??= new StringBuilder()).Append(text);

        void End()
        {
            if (word is not null)
            {
                words.Add(new ShellWord(word.ToString(), isPlain));
            }

            word = null;
            isPlain = true;
        }
    }

    /// <summary>
    /// A quoted word may be a command line of its own (<c>sh -c 'cat x'</c>), and is then read again, unless it is a full path with a space in it
    /// that no word before it, such as <c>-c</c>, takes for a command.
    /// </summary>
    public static bool IsLine(ShellWord[] words, int index)
    {
        string text = words[index].Text;
        return text.Length > 1 && text.AsSpan().ContainsAny(LineCharacters)
            && (text[0] is not ('/' or '~') || text.AsSpan().ContainsAny(Breaks) || words[..index].Any(TakesLine));
    }

    /// <summary>The word after it is a command line, whatever the program: <c>su -lc x</c>, <c>eval x</c>.</summary>
    public static bool TakesLine(ShellWord word) => LineOption().IsMatch(word.Text);

    [GeneratedRegex(@"\A(?:-[A-Za-z]*[cS]|--command|--split-string|eval|trap)\z", RegexOptions.CultureInvariant)]
    private static partial Regex LineOption();

    [GeneratedRegex(@"\G\$(?:HOME(?![A-Za-z0-9_])|\{HOME\})", RegexOptions.CultureInvariant)]
    private static partial Regex HomeVariable();
}
