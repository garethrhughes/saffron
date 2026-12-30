using System.Text;
using Saffron.Core.Git;
using Saffron.Core.Projects;

namespace Saffron.Core.Workflows;

/// <summary>
/// Which of a repository's projects a thread changed (feature 0051, AC-14 and AC-20), from the difference between two of Saffron's snapshots and never from what an agent says. A file
/// belongs to the deepest project that holds it, and to none in a folder Saffron skips. Its paths are the user's: never logged.
/// </summary>
public sealed class CheckChanges
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly List<string> _paths = [];

    private CheckChanges()
    {
    }

    /// <summary>The folders of the projects with a changed file.</summary>
    public IReadOnlySet<string> Parts { get; private init; } = new HashSet<string>();

    /// <summary>The folders Saffron skips with a changed file in them, up to the first name that is skipped, in the ordinal order.</summary>
    public IReadOnlyList<string> Skipped { get; private init; } = [];

    /// <summary>How many other changed files belong to no project.</summary>
    public int OfNoProject { get; private init; }

    /// <param name="scope">The project's folder below the work tree's top, '/' between names; empty when it is the top.</param>
    /// <param name="parts">Every project's folder: the thread's, and those there are now.</param>
    public static CheckChanges Of(IReadOnlyList<ChangedEntry> entries, string scope, IEnumerable<string> parts)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(scope);
        HashSet<string> projects = new(parts, StringComparer.Ordinal);
        HashSet<string> changed = new(StringComparer.Ordinal);
        SortedSet<string> skipped = new(StringComparer.Ordinal);
        List<string> paths = [];
        int none = 0;
        foreach (ChangedEntry entry in entries)
        {
            // Both sides of a rename: the file has left one place, and is in another.
            bool belongs = true;
            foreach (ReadOnlyMemory<byte> side in (ReadOnlySpan<ReadOnlyMemory<byte>>)[entry.Path, .. entry.OldPath.IsEmpty ? Array.Empty<ReadOnlyMemory<byte>>() : [entry.OldPath]])
            {
                if (Below(side.Span, scope) is not string path)
                {
                    belongs = false;
                    continue;
                }

                paths.Add(path);
                if (SkippedFolder(path) is string folder)
                {
                    skipped.Add(folder);
                }
                else if (Deepest(path, projects) is string project)
                {
                    changed.Add(project);
                }
                else
                {
                    belongs = false;
                }
            }

            none += belongs ? 0 : 1;
        }

        CheckChanges changes = new() { Parts = changed, Skipped = [.. skipped], OfNoProject = none };
        changes._paths.AddRange(paths);
        return changes;
    }

    /// <summary>Whether a changed file is in <paramref name="folder"/>, at any depth.</summary>
    public bool IsIn(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return _paths.Exists(path => folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>
    /// AC-14: those of <paramref name="folders"/> a loop's round checks: the changed ones, and those that didn't pass last. All of them when what changed can't be told (null), when a
    /// changed file belongs to no project, which any of them may use, and when nothing would be left to run.
    /// </summary>
    public static IReadOnlyList<string> ToRun(IReadOnlyList<string> folders, CheckChanges? changes, CheckHistory history)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(history);
        if (changes is null or { OfNoProject: > 0 } or { Skipped.Count: > 0 } or { Parts.Count: 0 })
        {
            return folders;
        }

        string[] chosen = [.. folders.Where(folder => changes.Parts.Contains(folder) || !history.HasPassed(folder))];
        return chosen.Length == 0 ? folders : chosen;
    }

    /// <summary>A path below the project's folder; null for one that isn't text, or isn't below it.</summary>
    private static string? Below(ReadOnlySpan<byte> bytes, string scope)
    {
        string path;
        try
        {
            path = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        return scope.Length == 0 ? path : path.StartsWith(scope + "/", StringComparison.Ordinal) ? path[(scope.Length + 1)..] : null;
    }

    private static string? SkippedFolder(string path)
    {
        int from = 0;
        for (int slash = path.IndexOf('/', StringComparison.Ordinal); slash >= 0; slash = path.IndexOf('/', from))
        {
            if (PartCandidates.IsSkipped(path[from..slash]))
            {
                return path[..slash];
            }

            from = slash + 1;
        }

        return null;
    }

    private static string? Deepest(string path, HashSet<string> projects)
    {
        if (projects.Contains(path))
        {
            // Its folder is a link or a file now, or was one.
            return path;
        }

        for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            if (projects.Contains(path[..slash]))
            {
                return path[..slash];
            }
        }

        return projects.Contains(ProjectPart.Top) ? ProjectPart.Top : null;
    }
}
