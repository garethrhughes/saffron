namespace Saffron.Git;

/// <summary>
/// The environment every git Saffron runs gets (feature 0004, section 3.2; D-8): built from nothing, with the override
/// pairs that make a repository's own configuration unable to name a program. Nothing is inherited: never
/// <c>GIT_DIR</c>, <c>GIT_WORK_TREE</c> or any other variable of the app's own process.
/// </summary>
public static class GitEnvironment
{
    public const string PathVariable = "PATH";
    public const string HomeVariable = "HOME";
    public const string ConfigHomeVariable = "XDG_CONFIG_HOME";

    /// <summary>The variables the head captures at start-up and passes on, by name. Nothing else reaches git.</summary>
    public static IReadOnlyList<string> PassThroughNames { get; } = [PathVariable, HomeVariable, ConfigHomeVariable];

    /// <summary>
    /// Pairs every call carries, as <c>GIT_CONFIG_KEY_n</c>/<c>GIT_CONFIG_VALUE_n</c>: they override every
    /// configuration file (section 3.2's table). The order is fixed.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> FixedPairs { get; } =
    [
        new("core.hooksPath", "/dev/null"),
        new("core.fsmonitor", "false"),
        new("submodule.recurse", "false"),
        new("diff.ignoreSubmodules", "all"),
        new("gc.auto", "0"),
        new("maintenance.auto", "false"),
        new("protocol.allow", "never"),
        new("credential.helper", string.Empty),
    ];

    private static readonly string[] FilterCommands = ["smudge", "clean", "process"];

    /// <summary>
    /// The pairs that neutralise one filter driver defined in the repository's own configuration: its commands
    /// emptied, and not required (an emptied required driver makes git fail, V2c-7).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> FilterPairs(string driver)
    {
        foreach (string command in FilterCommands)
        {
            yield return new KeyValuePair<string, string>("filter." + driver + "." + command, string.Empty);
        }

        yield return new KeyValuePair<string, string>("filter." + driver + ".required", "false");
    }

    /// <summary>The whole environment of one git call.</summary>
    /// <param name="passThrough">What the head captured; only <see cref="PassThroughNames"/> are read from it.</param>
    /// <param name="readOnly">True for a command that only reads: git takes no optional lock (no index refresh).</param>
    /// <param name="localFilterDrivers">Drivers found in the repository's local or worktree configuration.</param>
    public static Dictionary<string, string> Build(IReadOnlyDictionary<string, string> passThrough, bool readOnly, IReadOnlyList<string> localFilterDrivers)
    {
        ArgumentNullException.ThrowIfNull(passThrough);
        ArgumentNullException.ThrowIfNull(localFilterDrivers);
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        foreach (string name in PassThroughNames)
        {
            if (passThrough.TryGetValue(name, out string? value) && value.Length > 0)
            {
                environment[name] = value;
            }
        }

        environment["LC_ALL"] = "C";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        environment["GIT_EDITOR"] = "true";
        if (readOnly)
        {
            environment["GIT_OPTIONAL_LOCKS"] = "0";
        }

        List<KeyValuePair<string, string>> pairs = [.. FixedPairs];
        foreach (string driver in localFilterDrivers)
        {
            pairs.AddRange(FilterPairs(driver));
        }

        environment["GIT_CONFIG_COUNT"] = pairs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (int index = 0; index < pairs.Count; index++)
        {
            string number = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + number] = pairs[index].Key;
            environment["GIT_CONFIG_VALUE_" + number] = pairs[index].Value;
        }

        return environment;
    }
}
