using System.Globalization;
using System.Text.RegularExpressions;

namespace Saffron.Contracts.Connections;

/// <summary>
/// A setting <c>NAME=value</c> that stands in the arguments of a command (issue #86). Where it stands, and what stays there without its value. The value
/// itself is not here, and nothing of it is.
/// </summary>
public sealed class CommandSetting
{
    private readonly int _valueStart;
    private readonly int _valueEnd;

    internal CommandSetting(int first, int place, CommandSettings.Found found, IReadOnlyList<string> withoutValue, string? optionBefore)
    {
        First = first;
        Place = place;
        Name = found.Name;
        WithoutValue = withoutValue;
        OptionBefore = optionBefore;
        IsQuoted = found.IsQuoted;
        _valueStart = found.ValueStart;
        _valueEnd = found.ValueEnd;
    }

    /// <summary>The first argument that goes with it: its own, or the <c>-e</c> before it that docker takes it by.</summary>
    public int First { get; }

    /// <summary>The argument that has its value.</summary>
    public int Place { get; }

    public string Name { get; }

    /// <summary>Saffron gives a server no value of this name (<see cref="ConnectionValueNames.IsRefused"/>).</summary>
    public bool IsRefused => ConnectionValueNames.IsRefused(Name);

    /// <summary>What is in place of <see cref="First"/> to <see cref="Place"/> once the server is given the value by its name: docker's option with the name alone; elsewhere nothing.</summary>
    public IReadOnlyList<string> WithoutValue { get; }

    /// <summary>The option just before it, which stays when it goes; null when there is none, or it goes along.</summary>
    public string? OptionBefore { get; }

    /// <summary>The value, or the whole setting, stands in quotes, which are not taken as part of it.</summary>
    public bool IsQuoted { get; }

    /// <summary>Where its value begins in its argument: another one is looked for only from there on.</summary>
    internal int ValueStart => _valueStart;

    /// <summary>Its value, of the arguments it was found in.</summary>
    public string ValueIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments[Place][_valueStart.._valueEnd];
    }
}

/// <summary>An argument with a setting further on in it, which can't be told from what stands around it (issue #86).</summary>
/// <param name="Place">The argument.</param>
/// <param name="Names">All that are in it, each once; first the one <see cref="CommandSettings.In"/> finds there, if any.</param>
public sealed record CommandMention(int Place, IReadOnlyList<string> Names);

/// <summary>
/// Finds the settings among the arguments of a command (issue #86, AC-37 to AC-41). A setting is a word <c>NAME=value</c> whose name has the form of a
/// value's name, however it is indented or quoted. Not one: a word that begins with '-', but as docker and podman take them; and one with nothing after the '=', or only more of them, as many
/// keys end so and the "name" would be the key.
/// </summary>
public static partial class CommandSettings
{
    /// <summary>The program that takes settings in front of another one.</summary>
    public const string EnvironmentProgram = "env";

    private const string ShortOption = "-e";
    private const string LongOption = "--env";

    private static readonly char[] NameSigns = ['"', '\'', '\\'];

    /// <param name="quotes">Whether a pair of quotes around a value is taken off: not for words that were read with their quotes already.</param>
    public static IReadOnlyList<CommandSetting> In(string command, IReadOnlyList<string> arguments, bool quotes = true)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(arguments);
        int from = ContainerOptionsFrom(command, arguments);
        List<CommandSetting> found = [];
        for (int index = 0; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            Bare bare = Bare.Of(argument);
            string? before = index == 0 ? null : arguments[index - 1];
            string option = before is null ? string.Empty : Bare.Of(before).In(before);
            bool isContainers = index >= from;
            if (isContainers && option is ShortOption or LongOption && index > from && Of(argument, bare, quotes) is { } passed)
            {
                found.Add(new CommandSetting(index - 1, index, passed, [before!, passed.Name], null));
            }
            else if (isContainers && OptionIn(bare.In(argument)) is (string own, bool isOwn, int start) && Of(argument, bare.After(start, argument), quotes) is { } attached)
            {
                found.Add(new CommandSetting(index, index, attached, isOwn ? [own, attached.Name] : [own + attached.Name], null));
            }
            else if (Of(argument, bare, quotes) is { } plain)
            {
                found.Add(new CommandSetting(index, index, plain, [], option.StartsWith('-') ? option : null));
            }
        }

        return found;
    }

    /// <summary>
    /// The arguments that have a setting further on, also behind one that <see cref="In"/> finds: <c>NAME=value</c> after white space, or
    /// <c>"NAME": "value"</c>. Where the first one's value ends isn't clear then, so it is neither kept nor moved by itself. Only with a name in capitals, as the names of an environment are: so <c>--filter name=x</c> and <c>where id=5</c> are none.
    /// Nor is one with only more '=' after it, as many keys end so.
    /// </summary>
    public static IReadOnlyList<CommandMention> FurtherOn(string command, IReadOnlyList<string> arguments)
    {
        Dictionary<int, CommandSetting> found = In(command, arguments).ToDictionary(setting => setting.Place);
        List<CommandMention> mentions = [];
        for (int place = 0; place < arguments.Count; place++)
        {
            CommandSetting? first = found.GetValueOrDefault(place);
            string[] names = [.. NameFurtherOn().Matches(arguments[place], first?.ValueStart ?? 0).Select(match => match.Groups["name"].Value).Where(ConnectionValueNames.HasForm)];
            if (names.Length > 0)
            {
                mentions.Add(new CommandMention(place, [.. (first is null ? names : [first.Name, .. names]).Distinct(StringComparer.Ordinal)]));
            }
        }

        return mentions;
    }

    /// <summary>Where the first such one begins in a text; the text's length when there is none.</summary>
    public static int StartFurtherOn(string text) => NameFurtherOn().Match(text) is { Success: true } match ? match.Index : text.Length;

    [GeneratedRegex("""\s["']?(?<name>[A-Z][A-Z0-9_]*)=(?=\S*[^\s="',;])|"(?<name>[A-Z][A-Z0-9_]*)"\s*:\s*"[^"]""", RegexOptions.CultureInvariant)]
    private static partial Regex NameFurtherOn();

    /// <summary><paramref name="arguments"/> once the server is given these by their names (<see cref="CommandSetting.WithoutValue"/>).</summary>
    /// <param name="settings">As <see cref="In"/> found them in the same arguments, in their order.</param>
    public static IReadOnlyList<string> Without(IReadOnlyList<string> arguments, IReadOnlyList<CommandSetting> settings)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(settings);
        List<string> left = [.. arguments];
        foreach (CommandSetting setting in settings.Reverse())
        {
            left.RemoveRange(setting.First, setting.Place - setting.First + 1);
            left.InsertRange(setting.First, setting.WithoutValue);
        }

        return left;
    }

    /// <summary>The name of the setting that <paramref name="word"/> is; null when it is none.</summary>
    public static string? NameOf(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return Of(word, Bare.Of(word), quotes: false)?.Name;
    }

    /// <summary>The program's name without its folders.</summary>
    public static bool IsNamed(string command, string name)
    {
        ArgumentNullException.ThrowIfNull(command);
        return string.Equals(command[(command.LastIndexOf('/') + 1)..], name, StringComparison.Ordinal);
    }

    /// <summary>
    /// An argument without what stands around it: white space, characters that can't be seen, and quotes around the whole, with the comma of a list after them.
    /// A quote that isn't closed is looked past too, so that what follows is recognised all the same.
    /// </summary>
    /// <param name="IsQuoted">Quotes stood around the whole of it.</param>
    private readonly record struct Bare(int Start, int End, bool IsQuoted)
    {
        public string In(string argument) => argument[Start..End].TrimEnd();

        /// <summary>What follows an option of <paramref name="length"/> characters, which can have quotes of its own.</summary>
        public Bare After(int length, string argument)
        {
            Bare rest = Of(argument, Start + length, End);
            return rest with { IsQuoted = rest.IsQuoted || IsQuoted };
        }

        public static Bare Of(string argument) => Of(argument, 0, argument.Length);

        private static Bare Of(string argument, int start, int end)
        {
            bool isQuoted = false;
            while (start < end)
            {
                char first = argument[start];
                if (first is '"' or '\'')
                {
                    ReadOnlySpan<char> rest = argument.AsSpan(start + 1, end - start - 1).TrimEnd();
                    rest = WithoutComma(rest);
                    if (rest.IndexOf(first) is >= 0 and int close && close == rest.Length - 1)
                    {
                        end = start + 1 + close;
                        isQuoted = true;
                    }
                }
                else if (!char.IsWhiteSpace(first) && !char.IsControl(first) && char.GetUnicodeCategory(first) != UnicodeCategory.Format)
                {
                    break;
                }

                start++;
            }

            return new Bare(start, end, isQuoted);
        }
    }

    /// <summary>What was one of a list's strings has the list's comma after its closing quote.</summary>
    private static ReadOnlySpan<char> WithoutComma(ReadOnlySpan<char> text) => text.EndsWith(",") ? text[..^1].TrimEnd() : text;

    internal readonly record struct Found(string Name, int ValueStart, int ValueEnd, bool IsQuoted);

    private static Found? Of(string argument, Bare bare, bool quotes)
    {
        int start = bare.Start;
        int equals = start >= bare.End ? -1 : argument.IndexOf('=', start, bare.End - start);
        if (equals < 0)
        {
            return null;
        }

        // A shell looks past quotes and backslashes in a name too.
        string name = string.Concat(argument[start..equals].Split(NameSigns));
        if (!ConnectionValueNames.HasForm(name))
        {
            return null;
        }

        int from = equals + 1;
        int end = bare.End;
        bool isQuoted = bare.IsQuoted;
        ReadOnlySpan<char> value = WithoutComma(argument.AsSpan(from, end - from).TrimEnd());
        if (quotes && !isQuoted && value.Length >= 2 && value[0] is '"' or '\'' && value[1..].IndexOf(value[0]) == value.Length - 2)
        {
            isQuoted = true;
            (from, end) = (from + 1, from + value.Length - 1);
        }

        return argument.AsSpan(from, end - from).ContainsAnyExcept('=') ? new Found(name, from, end, isQuoted) : null;
    }

    /// <summary>An option of docker's that has the setting in the same argument. Its own word, when a space is between the two: the two are one argument only by mistake.</summary>
    private static (string Option, bool IsOwn, int Start)? OptionIn(string argument)
    {
        if (argument.StartsWith(LongOption + "=", StringComparison.Ordinal))
        {
            return (LongOption + "=", false, LongOption.Length + 1);
        }

        if (argument.StartsWith(ShortOption + "=", StringComparison.Ordinal))
        {
            return (ShortOption + "=", false, ShortOption.Length + 1);
        }

        string? option = argument.StartsWith(LongOption + " ", StringComparison.Ordinal) || argument.StartsWith(LongOption + "\t", StringComparison.Ordinal) ? LongOption : argument.StartsWith(ShortOption, StringComparison.Ordinal) ? ShortOption : null;
        if (option is null)
        {
            return null;
        }

        int start = argument.AsSpan(option.Length).IndexOfAnyExcept(' ', '\t') is >= 0 and int spaces ? option.Length + spaces : argument.Length;
        return (option, start > option.Length, start);
    }

    /// <summary>The argument from which on docker's or podman's <c>run</c> takes options; past the end when it is no such command.</summary>
    private static int ContainerOptionsFrom(string command, IReadOnlyList<string> arguments)
    {
        int at = 0;
        if (IsNamed(command, EnvironmentProgram))
        {
            while (at < arguments.Count && NameOf(arguments[at]) is not null)
            {
                at++;
            }

            if (at == arguments.Count)
            {
                return arguments.Count;
            }

            command = Word(at++);
        }

        if (!IsNamed(command, "docker") && !IsNamed(command, "podman"))
        {
            return arguments.Count;
        }

        if (at < arguments.Count && Word(at) == "container")
        {
            at++;
        }

        return at < arguments.Count && Word(at) == "run" ? at + 1 : arguments.Count;

        string Word(int index) => Bare.Of(arguments[index]).In(arguments[index]);
    }
}
