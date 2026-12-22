namespace Saffron.Git;

/// <summary>
/// The PATH git's children find programs by. A relative entry, or an empty one, is the folder a program runs in, which for a filter or a
/// signing program is the work tree; and one in a folder an agent can write is as good as that: a <c>gpg</c> put there would run as the user.
/// </summary>
internal static class SearchPath
{
    public const string Variable = "PATH";

    /// <summary>What is left when every entry goes: an unset PATH is read by each program in its own way.</summary>
    private const string SystemFolders = "/usr/bin:/bin";

    /// <summary><paramref name="path"/> without its relative and empty entries, and without those in <paramref name="trees"/>, links followed; otherwise as it was.</summary>
    public static string Clean(string path, AgentTrees? trees)
    {
        ArgumentNullException.ThrowIfNull(path);
        string[] entries = path.Split(Path.PathSeparator);
        string[] kept = [.. entries.Where(entry => Path.IsPathFullyQualified(entry) && trees?.Contains(entry) != true)];
        return kept.Length == entries.Length ? path : kept.Length == 0 ? SystemFolders : string.Join(Path.PathSeparator, kept);
    }
}
