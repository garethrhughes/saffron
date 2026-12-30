using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;

namespace Saffron.Core.Commands;

/// <summary>
/// Where an agent's next command starts, and what the result of one says of it (feature 0022, AC-11; feature 0054, AC-4). A command can forge the line that says where it ended, so
/// what is said is read from the folder on disk that Saffron starts in, never from the line.
/// </summary>
internal static class NextFolder
{
    public const string Top = "The next command you ask for in this turn starts in the project's top folder.";

    /// <summary>The longest name that is said.</summary>
    private const int MostNameCharacters = 200;

    private const string Lead = "The next command you ask for in this turn starts in ";
    private const string NotTheTop = ", not in the project's top folder.";
    private const string Another = "another folder";

    /// <summary>The folder a command asked to start in <paramref name="folder"/> starts in: that one, or <paramref name="top"/>, the working folder resolved, when it is outside it.</summary>
    public static (string Folder, bool StartedOver) StartOf(string top, string folder)
    {
        string start = FolderPaths.Resolved(folder) ?? top;
        return FolderPaths.IsInside(start, top) ? (start, false) : (top, true);
    }

    /// <summary>
    /// What is kept of where a command ended: null, the working folder, when that is in it and isn't a folder any more, as the shell would go there in its place. One outside stays, so
    /// that the next command says it.
    /// </summary>
    public static string? Kept(string workingDirectory, string? ended) =>
        ended is not null && FolderPaths.IsInside(ended, workingDirectory) && !Directory.Exists(ended) ? null : ended;

    /// <summary>
    /// The sentence for a command that has ended; null when the next one starts where this one did and where the agent was last told.
    /// </summary>
    /// <param name="began">The folder it was started in.</param>
    /// <param name="before">The folder the next one would have started in just before it ended: another that ran meanwhile can have changed it. Null for the working folder.</param>
    /// <param name="ended">The folder it ended in, as it is <see cref="Kept"/>.</param>
    public static string? Note(string workingDirectory, string began, string? before, string? ended)
    {
        string top = FolderPaths.Resolved(workingDirectory) ?? workingDirectory;
        string next = StartFor(ended);
        if (next == StartFor(began) && next == StartFor(before))
        {
            return null;
        }

        return next == top ? Top : Lead + NameOf(Path.GetRelativePath(top, next)) + NotTheTop;

        string StartFor(string? folder) => folder is null ? top : StartOf(top, folder).Folder;
    }

    private static string NameOf(string relative) =>
        relative.Length <= MostNameCharacters && relative.IndexOfAny(['`', '"', '\'']) < 0 && CommandRules.ShowsWhole(relative) ? "`" + relative + "/`" : Another;
}
