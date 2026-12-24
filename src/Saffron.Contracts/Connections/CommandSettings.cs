namespace Saffron.Contracts.Connections;

/// <summary>
/// A setting <c>NAME=value</c> that stands in the arguments of a command (issue #86). Where it stands, and what stays there without its value. The value
/// itself is not here, and nothing of it is.
/// </summary>
public sealed class CommandSetting
{
    internal CommandSetting(int first, int place, string name, IReadOnlyList<string> withoutValue, string? optionBefore, bool isQuoted, int valueStart)
    {
        First = first;
        Place = place;
        Name = name;
        WithoutValue = withoutValue;
        OptionBefore = optionBefore;
        IsQuoted = isQuoted;
        ValueStart = valueStart;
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

    /// <summary>The value stands whole in one pair of quotes, which are not taken as part of it.</summary>
    public bool IsQuoted { get; }

    private int ValueStart { get; }

    /// <summary>Its value, of the arguments it was found in.</summary>
    public string ValueIn(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string argument = arguments[Place];
        return IsQuoted ? argument[(ValueStart + 1)..^1] : argument[ValueStart..];
    }
}

/// <summary>
/// Finds the settings among the arguments of a command (issue #86, AC-37 to AC-41). A setting is a word <c>NAME=value</c> whose name has the form of a
/// value's name. Not one: a word that begins with '-', but as docker and podman take them; and one with nothing after the '=', or only more of them, as many
/// keys end so and the "name" would be the key.
/// </summary>
public static class CommandSettings
{
    /// <summary>The program that takes settings in front of another one.</summary>
    public const string EnvironmentProgram = "env";

    private const string ShortOption = "-e";
    private const string LongOption = "--env";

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
            string? before = index == 0 ? null : arguments[index - 1];
            bool isContainers = index >= from;
            if (isContainers && before is ShortOption or LongOption && index > from && Of(argument, 0, quotes) is { } passed)
            {
                found.Add(new CommandSetting(index - 1, index, passed.Name, [before!, passed.Name], null, passed.IsQuoted, passed.ValueStart));
            }
            else if (isContainers && OptionIn(argument) is (string option, bool isOwn, int start) && Of(argument, start, quotes) is { } attached)
            {
                found.Add(new CommandSetting(index, index, attached.Name, isOwn ? [option, attached.Name] : [option + attached.Name], null, attached.IsQuoted, attached.ValueStart));
            }
            else if (Of(argument, 0, quotes) is { } plain)
            {
                found.Add(new CommandSetting(index, index, plain.Name, [], before?.StartsWith('-') == true ? before : null, plain.IsQuoted, plain.ValueStart));
            }
        }

        return found;
    }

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
        return Of(word, 0, quotes: false)?.Name;
    }

    /// <summary>The program's name without its folders.</summary>
    public static bool IsNamed(string command, string name)
    {
        ArgumentNullException.ThrowIfNull(command);
        return string.Equals(command[(command.LastIndexOf('/') + 1)..], name, StringComparison.Ordinal);
    }

    private static (string Name, int ValueStart, bool IsQuoted)? Of(string text, int start, bool quotes)
    {
        int equals = text.IndexOf('=', start);
        if (equals < 0 || !ConnectionValueNames.HasForm(text[start..equals]))
        {
            return null;
        }

        ReadOnlySpan<char> value = text.AsSpan(equals + 1);
        bool isQuoted = quotes && value.Length >= 2 && value[0] is '"' or '\'' && value.IndexOf(value[0]) >= 0 && value[1..].IndexOf(value[0]) == value.Length - 2;
        ReadOnlySpan<char> bare = isQuoted ? value[1..^1] : value;
        return bare.IsEmpty || !bare.ContainsAnyExcept('=') ? null : (text[start..equals], equals + 1, isQuoted);
    }

    /// <summary>An option of docker's that has the setting in the same argument. Its own word, when a space is between the two: the two are one argument only by mistake.</summary>
    private static (string Option, bool IsOwn, int Start)? OptionIn(string argument)
    {
        if (argument.StartsWith(LongOption + "=", StringComparison.Ordinal))
        {
            return (LongOption + "=", false, LongOption.Length + 1);
        }

        string? option = argument.StartsWith(LongOption + " ", StringComparison.Ordinal) ? LongOption : argument.StartsWith(ShortOption, StringComparison.Ordinal) ? ShortOption : null;
        if (option is null)
        {
            return null;
        }

        int start = argument.AsSpan(option.Length).IndexOfAnyExcept(' ') is >= 0 and int spaces ? option.Length + spaces : argument.Length;
        return (option, start > option.Length, start);
    }

    /// <summary>The argument from which on docker's or podman's <c>run</c> takes options; past the end when it is no such command.</summary>
    private static int ContainerOptionsFrom(string command, IReadOnlyList<string> arguments)
    {
        int at = 0;
        if (IsNamed(command, EnvironmentProgram))
        {
            while (at < arguments.Count && Of(arguments[at], 0, quotes: false) is not null)
            {
                at++;
            }

            if (at == arguments.Count)
            {
                return arguments.Count;
            }

            command = arguments[at++];
        }

        if (!IsNamed(command, "docker") && !IsNamed(command, "podman"))
        {
            return arguments.Count;
        }

        if (at < arguments.Count && arguments[at] == "container")
        {
            at++;
        }

        return at < arguments.Count && arguments[at] == "run" ? at + 1 : arguments.Count;
    }
}
