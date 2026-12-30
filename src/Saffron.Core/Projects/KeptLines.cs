namespace Saffron.Core.Projects;

/// <summary>
/// The checks a thread kept at its start, for a look at its folder later (feature 0051, AC-20): what runs is these lines, so what they build and test is worked out from them. A file
/// added since can make Saffron detect another line, which nobody runs.
/// </summary>
internal sealed class KeptLines
{
    private readonly Dictionary<string, string?> _checks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _folders;

    public KeptLines(ProjectCommandSet kept)
    {
        _folders = [.. kept.Parts.Parts.Select(part => part.Folder)];
        foreach (ProjectCommand check in kept.All.Where(command => command.Name == CommandDetection.Check))
        {
            _checks.TryAdd(check.Folder, check.Source == ProjectCommandSource.Detected ? check.Line : null);
        }
    }

    /// <summary>The folder has a check of its own, whoever wrote it, so it is no member of another's.</summary>
    public bool HasCheck(string folder) => _checks.ContainsKey(folder);

    /// <summary>
    /// What is run in <paramref name="folder"/>: the thread's own line; nothing, in a project of the thread's that has no check; else <paramref name="now"/>, for a folder that is new, or whose
    /// check isn't Saffron's own, where it tells which folders go with it and never that one is covered.
    /// </summary>
    /// <param name="isAnother">The thread's line isn't the one that would be detected now.</param>
    public CommandDetectionResult InPlaceOf(CommandDetectionResult now, string folder, out bool isAnother)
    {
        isAnother = false;
        if (!_checks.TryGetValue(folder, out string? line))
        {
            return _folders.Contains(folder) ? CommandDetectionResult.None : now;
        }

        if (line is null)
        {
            return now;
        }

        isAnother = !string.Equals(line, now.Line(CommandDetection.Check), StringComparison.Ordinal);
        return isAnother ? CommandDetection.OfCheck(line) : now;
    }
}
