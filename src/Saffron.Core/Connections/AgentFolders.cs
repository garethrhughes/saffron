using Saffron.Core.Diagnostics;

namespace Saffron.Core.Connections;

/// <summary>
/// The folders agents write in, with an approval or without one: each registered project, wherever it was added from, and the roots of
/// Saffron's worktrees and Scratchpads. What starts a program outside the sandbox must not be there (infosec over stream A, F-1 and F-2).
/// </summary>
/// <param name="now">The folders at this moment, read again each time.</param>
public sealed class AgentFolders(Func<IReadOnlyList<string>> now)
{
    /// <summary>A project was added, after <paramref name="now"/> has it.</summary>
    public event Action? Changed;

    public void TellChanged() => Changed?.Invoke();

    /// <summary>
    /// Whether agents can write <paramref name="folder"/>, or a part of it: one of theirs is it, holds it or is inside it. True as well
    /// when its links cannot be followed.
    /// </summary>
    public bool Touch(string folder) =>
        FolderPaths.Resolved(folder) is not string real || Forms().Any(theirs => Inside(real, theirs) || Inside(theirs, real));

    /// <summary>
    /// Whether <paramref name="path"/> is in one of theirs, or a link followed on the way to it is: who can change the link chooses where it
    /// leads. True as well when its links cannot be followed.
    /// </summary>
    public bool Reach(string path)
    {
        List<string> met = [];
        if (FolderPaths.Resolved(path, met.Add) is not string real)
        {
            return true;
        }

        met.Add(real);
        List<string> folders = [.. Forms()];
        return met.Any(place => folders.Any(theirs => Inside(place, theirs)));
    }

    /// <summary>What <paramref name="text"/> says from each place on where it names one of these folders, spaces in its path included, and where that path ends.</summary>
    public IEnumerable<(string Text, int PathEnd)> NamedIn(string text)
    {
        foreach (string folder in Forms())
        {
            for (int at = text.IndexOf(folder, StringComparison.Ordinal); at >= 0; at = text.IndexOf(folder, at + 1, StringComparison.Ordinal))
            {
                yield return (text[at..], folder.Length);
            }
        }
    }

    /// <summary>
    /// The real path of <paramref name="path"/> when it is a folder that is there and in one of theirs; null when it is not, and when a link
    /// followed on the way is in one of theirs: an agent can point that anywhere, so no answer about the folder would last.
    /// </summary>
    public string? FolderWithin(string path)
    {
        List<string> met = [];
        if (FolderPaths.Resolved(path, met.Add) is not string real || !Directory.Exists(real))
        {
            return null;
        }

        List<string> folders = [.. Forms()];
        return folders.Any(theirs => Inside(real, theirs)) && !met.Any(link => folders.Any(theirs => Inside(link, theirs)))
            ? Path.TrimEndingDirectorySeparator(real)
            : null;
    }

    /// <summary>Each folder as it was added and where its links lead now: a part of the way may have become a link since.</summary>
    private IEnumerable<string> Forms() =>
        now().SelectMany(folder => new[] { folder, FolderPaths.Resolved(folder) ?? folder }).Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.Ordinal);

    private static bool Inside(string path, string folder) =>
        string.Equals(Path.TrimEndingDirectorySeparator(path), folder, StringComparison.Ordinal)
        || path.StartsWith(folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
