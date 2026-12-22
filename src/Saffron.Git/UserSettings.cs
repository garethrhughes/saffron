namespace Saffron.Git;

/// <summary>
/// The two places git reads the user's own settings from, there or not: <c>$XDG_CONFIG_HOME/git/config</c> (or <c>~/.config/git/config</c>) and
/// <c>~/.gitconfig</c>. A configuration listing names a file only when it holds something, so an empty one, or one an agent could make in a
/// moment, has to be looked for by its place.
/// </summary>
internal static class UserSettings
{
    private const string NoFile = "/dev/null";

    /// <summary>One of them is there, empty or not, and in <paramref name="trees"/>.</summary>
    public static bool AnyIn(IReadOnlyDictionary<string, string> environment, AgentTrees trees) => Places(environment).Any(place => File.Exists(Saffron.Core.Diagnostics.FolderPaths.Resolved(place) ?? place) && IsIn(place, trees));

    /// <summary>
    /// For <c>GIT_CONFIG_GLOBAL</c>, on a call that may run a program of the user's: the one place that is not in <paramref name="trees"/>, or no file at
    /// all, so git does not read a file that comes to be there after Saffron looked. Null when neither is: git then reads both, as always.
    /// </summary>
    public static string? Outside(IReadOnlyDictionary<string, string> environment, AgentTrees trees)
    {
        string[] places = [.. Places(environment)];
        string[] outside = [.. places.Where(place => !IsIn(place, trees))];
        return outside.Length == places.Length ? null : outside.Length == 0 ? NoFile : outside[0];
    }

    private static bool IsIn(string place, AgentTrees trees) => !Path.IsPathFullyQualified(place) || trees.Contains(place);

    private static IEnumerable<string> Places(IReadOnlyDictionary<string, string> environment)
    {
        string? home = environment.GetValueOrDefault(GitEnvironment.HomeVariable) is { Length: > 0 } set ? set : null;
        string? configHome = environment.GetValueOrDefault(GitEnvironment.ConfigHomeVariable) is { Length: > 0 } named ? named : home is null ? null : Path.Combine(home, ".config");
        if (configHome is not null)
        {
            yield return Path.Combine(configHome, "git", "config");
        }

        if (home is not null)
        {
            yield return Path.Combine(home, ".gitconfig");
        }
    }
}
