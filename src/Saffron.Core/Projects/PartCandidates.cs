namespace Saffron.Core.Projects;

/// <summary>A folder below the top one that has project files, by its files' names alone; what they hold is not known yet.</summary>
/// <param name="Folder">Below the project's folder, '/' between names.</param>
/// <param name="Markers">The names of the marker files directly in it, in the list's order.</param>
/// <param name="HasPythonTests">Its <c>tests/</c> folder holds a <c>test_*.py</c>.</param>
internal sealed record PartCandidate(string Folder, IReadOnlyList<string> Markers, bool HasPythonTests);

/// <summary>
/// The folders that may be parts, and those too far down, taken from a project's file names (feature 0051, AC-1 to AC-3). Pure: no file is read. Saffron
/// filters the names itself, in one pass; no pattern goes to git.
/// </summary>
internal sealed record PartCandidates(IReadOnlyList<PartCandidate> Folders, IReadOnlyList<PartCandidate> TooDeep, int Skipped)
{
    /// <summary>Skipped, and what they hold is not counted: made by a tool, or somebody else's.</summary>
    private static readonly HashSet<string> NeverLookedAt = new(StringComparer.Ordinal) { "node_modules", "bin", "obj", "dist", "venv" };

    /// <summary>Skipped, and the projects the last commit holds in them are counted, so that Settings can say so.</summary>
    private static readonly HashSet<string> CountedOnly =
        new(StringComparer.Ordinal) { "build", "out", "target", "vendor", "third-party", "third_party", "fixtures", "testdata", "examples" };

    private const string TestsFolder = "tests";

    /// <summary>Whether a folder of this name is skipped, with all that is in it.</summary>
    public static bool IsSkipped(string name) => name.StartsWith('.') || NeverLookedAt.Contains(name) || CountedOnly.Contains(name);

    /// <param name="paths">Every file's path from the project's folder, '/' between names.</param>
    public static PartCandidates Of(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        SortedDictionary<string, Found> folders = new(StringComparer.Ordinal);
        SortedDictionary<string, Found> tooDeep = new(StringComparer.Ordinal);
        HashSet<string> skipped = new(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int slash = path.LastIndexOf('/');
            if (slash <= 0)
            {
                // The top folder is read as it is on the disk.
                continue;
            }

            string folder = path[..slash];
            string name = path[(slash + 1)..];
            bool pythonTest = IsPythonTest(name) && (folder == TestsFolder || folder.EndsWith("/" + TestsFolder, StringComparison.Ordinal));
            if (!pythonTest && !MarkerFileReader.IsMarkerName(name))
            {
                continue;
            }

            if (pythonTest)
            {
                folder = folder.Length == TestsFolder.Length ? string.Empty : folder[..^(TestsFolder.Length + 1)];
                if (folder.Length == 0)
                {
                    continue;
                }
            }

            switch (PlaceOf(folder))
            {
                case Place.Looked:
                    SortedDictionary<string, Found> into = folder.Count(character => character == '/') >= ProjectPartFinder.MostFoldersDeep ? tooDeep : folders;
                    if (!into.TryGetValue(folder, out Found? found))
                    {
                        into.Add(folder, found = new Found());
                    }

                    if (pythonTest)
                    {
                        found.HasPythonTests = true;
                    }
                    else
                    {
                        found.Markers.Add(name);
                    }

                    break;
                case Place.Counted when !pythonTest:
                    skipped.Add(folder);
                    break;
                default:
                    break;
            }
        }

        return new PartCandidates(Candidates(folders), Candidates(tooDeep), skipped.Count);

        static PartCandidate[] Candidates(SortedDictionary<string, Found> found) => [.. found.Select(folder => new PartCandidate(folder.Key, folder.Value.Markers, folder.Value.HasPythonTests))];
    }

    private static bool IsPythonTest(string name) => name.StartsWith("test_", StringComparison.Ordinal) && name.EndsWith(".py", StringComparison.Ordinal);

    private static Place PlaceOf(string folder)
    {
        Place place = Place.Looked;
        foreach (Range part in folder.AsSpan().Split('/'))
        {
            string name = folder[part];
            if (name.StartsWith('.') || NeverLookedAt.Contains(name))
            {
                return Place.Never;
            }

            if (CountedOnly.Contains(name))
            {
                place = Place.Counted;
            }
        }

        return place;
    }

    private enum Place
    {
        Looked,
        Counted,
        Never,
    }

    private sealed class Found
    {
        public List<string> Markers { get; } = [];

        public bool HasPythonTests { get; set; }
    }
}
