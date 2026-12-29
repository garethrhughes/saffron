using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Core.Projects;

/// <summary>One part as it was found: its folder and kind, and what was detected in it, under its own marker files' fingerprint.</summary>
internal sealed record FoundPart(string Folder, string Kind, CommandDetectionResult Detected, string Fingerprint)
{
    public bool PastCap { get; init; }

    public override string ToString() => $"{nameof(FoundPart)} {{ {nameof(Kind)} = {Kind} }}";
}

/// <param name="Top">The top folder's marker files, whether they make it a part or not.</param>
/// <param name="Parts">The parts in the order of their folders, the top folder first when it is one.</param>
internal sealed record FoundParts(MarkerFiles Top, IReadOnlyList<FoundPart> Parts, ProjectPartsLook Look);

/// <summary>
/// Finds the parts of a project (feature 0051, AC-1 to AC-5; ADR 0089, points 1, 3 and 4): the folders of the last commit's files that
/// have project files of their own, or of the files on the disk when there is no commit to list. The top folder is read as it always was. Nothing
/// is written, no line holds a folder's name, and no name is logged.
/// </summary>
internal sealed class ProjectPartFinder(IFileIdentityReader files, IGitTool git)
{
    public const int MostFoldersDeep = 4;

    public const int MostParts = 16;

    public const int MostFilesRead = 512;

    public const int MostListBytes = 16 * 1024 * 1024;

    public const int MostEntriesWalked = 50_000;

    /// <summary>Of the folders "not known to be covered", how many are kept by name.</summary>
    public const int MostMembersKept = 64;

    /// <summary>Of the folders past a cap, how many are kept by name.</summary>
    public const int MostPastCapKept = 32;

    /// <summary>More folders with project files than this are counted and not looked into.</summary>
    public const int MostCandidates = 4096;

    public static readonly TimeSpan ListLimit = TimeSpan.FromSeconds(5);

    private readonly MarkerFileReader _reader = new(files);

    /// <summary>The test's own caps for a listing and a walk.</summary>
    internal int ListBytes { get; init; } = MostListBytes;

    internal int EntriesWalked { get; init; } = MostEntriesWalked;

    public async Task<FoundParts> FindAsync(string projectRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        CommittedPaths listed = await git.ProbeAsync(projectRoot, cancellationToken).ConfigureAwait(false) is Repository { Facts: { } facts }
            ? await git.ListCommittedPathsAsync(facts, ListBytes, ListLimit, cancellationToken).ConfigureAwait(false)
            : CommittedPaths.None(CommittedPathsState.NoCommit);
        return await Task.Run(() => Find(projectRoot, listed.State == CommittedPathsState.NoCommit ? Walk(projectRoot, cancellationToken) : listed, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private FoundParts Find(string root, CommittedPaths listed, CancellationToken cancellationToken)
    {
        ReadBudget budget = new(MostFilesRead);
        MarkerFiles top = _reader.Read(root, cancellationToken, budget);
        CommandDetectionResult topDetected = CommandDetection.Detect(top);
        List<FoundPart> parts = [];
        Dictionary<string, PartWorkspace> workspaces = new(StringComparer.Ordinal);
        string topKind = CommandDetection.KindOf(top);
        if (topKind.Length > 0)
        {
            parts.Add(new FoundPart(ProjectPart.Top, topKind, topDetected, CommandDetection.Fingerprint(top)));
        }

        if (listed.State != CommittedPathsState.Listed)
        {
            return new FoundParts(top, parts, new ProjectPartsLook(StateOf(listed.State)));
        }

        PartCandidates candidates = PartCandidates.Of(listed.Paths, cancellationToken);
        workspaces.Add(ProjectPart.Top, new PartWorkspace(ProjectPart.Top, top, topDetected, WorkspaceFilesOf(root, string.Empty, budget)));
        List<PartMember> members = [];
        int over = 0;
        int looked = 0;
        int more = 0;
        int notThere = 0;
        foreach (PartCandidate candidate in candidates.Folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++looked > MostCandidates)
            {
                over++;
                continue;
            }

            (Naming naming, string of) = NamedAbove(candidate, workspaces, PythonAbove(candidate.Folder, parts));
            if (naming != Naming.None)
            {
                AddMember(candidate, naming, of);
                continue;
            }

            if (candidate.Markers.Count == 0 && PythonAbove(candidate.Folder, parts))
            {
                // Only a tests folder, and a Python project above it whose pytest looks below its own folder.
                continue;
            }

            if (over > 0 || parts.Count == MostParts)
            {
                AddPastCap(candidate);
                continue;
            }

            if (!IsBelowRealFolders(root, candidate.Folder))
            {
                notThere++;
                continue;
            }

            MarkerFiles markers = _reader.Read(root, cancellationToken, budget, candidate.Folder).WithoutWorkflows();
            WorkspaceFiles own = WorkspaceFilesOf(root, candidate.Folder + "/", budget);
            if (budget.RanOut)
            {
                AddPastCap(candidate);
                continue;
            }

            (naming, of) = NamedAbove(candidate, workspaces, PythonAbove(candidate.Folder, parts), CommandDetection.GivingNoCommand(markers));
            if (naming != Naming.None)
            {
                // Named by a marker, and the markers nobody names give no command.
                AddMember(candidate, naming, of);
                continue;
            }

            string kind = CommandDetection.KindOf(markers);
            if (kind.Length == 0)
            {
                // A Makefile with no check, say, is no project. One whose files aren't there as files is one that was dropped.
                notThere += AreItsFilesThere(root, candidate) ? 0 : 1;
                continue;
            }

            CommandDetectionResult detected = CommandDetection.Detect(markers);
            parts.Add(new FoundPart(candidate.Folder, kind, detected, CommandDetection.Fingerprint(markers)));
            workspaces.Add(candidate.Folder, new PartWorkspace(candidate.Folder, markers, detected, own));
        }

        int tooDeep = 0;
        foreach (PartCandidate candidate in candidates.TooDeep)
        {
            // One that a part above builds and tests isn't left out. Past the cap they are only counted.
            cancellationToken.ThrowIfCancellationRequested();
            bool pythonAbove = PythonAbove(candidate.Folder, parts);
            bool isTested = ++looked <= MostCandidates && (candidate.Markers.Count == 0 ? pythonAbove : NamedAbove(candidate, workspaces, pythonAbove).Naming == Naming.Known);
            tooDeep += isTested ? 0 : 1;
        }

        return new FoundParts(top, parts, new ProjectPartsLook(PartsLookState.Whole, over, tooDeep, candidates.Skipped, listed.NotText) { Members = members, MoreMembers = more, NotThere = notThere });

        void AddMember(PartCandidate candidate, Naming naming, string of)
        {
            if (naming == Naming.NotKnown && members.Count < MostMembersKept)
            {
                members.Add(new PartMember(candidate.Folder, of));
            }
            else if (naming == Naming.NotKnown)
            {
                more++;
            }
        }

        void AddPastCap(PartCandidate candidate)
        {
            over++;
            if (over <= MostPastCapKept)
            {
                parts.Add(new FoundPart(candidate.Folder, KindByName(candidate), CommandDetectionResult.None, string.Empty) { PastCap = true });
            }
        }
    }

    /// <summary>What the nearest part above that names the folder says of it: the most any says, since one that runs its tests is enough.</summary>
    private static (Naming Naming, string Of) NamedAbove(PartCandidate candidate, Dictionary<string, PartWorkspace> workspaces, bool pythonAbove, HashSet<string>? noCommand = null)
    {
        (Naming Naming, string Of) best = (Naming.None, string.Empty);
        for (string? above = Above(candidate.Folder); above is not null; above = Above(above))
        {
            if (workspaces.TryGetValue(above, out PartWorkspace? workspace) && workspace.Names(candidate, pythonAbove, noCommand) is Naming naming && naming > best.Naming)
            {
                best = (naming, above);
            }
        }

        return best;
    }

    private static string? Above(string folder) => folder.Length == 0 ? null : folder.LastIndexOf('/') is int slash && slash > 0 ? folder[..slash] : string.Empty;

    /// <summary>Whether a part above runs its tests with pytest, which looks below its own folder: a Python project whose check tests with something else doesn't.</summary>
    private static bool PythonAbove(string folder, List<FoundPart> parts) =>
        parts.Exists(part => CommandDetection.TestsWithPytest(part.Detected) && (part.Folder.Length == 0 || folder.StartsWith(part.Folder + "/", StringComparison.Ordinal)));

    /// <summary>What a folder that is not looked into is likely to be, by its files' names.</summary>
    private static string KindByName(PartCandidate candidate)
    {
        SortedSet<int> kinds = [];
        string[] order = [PartKinds.Dotnet, PartKinds.Node, PartKinds.Rust, PartKinds.Go, PartKinds.Python, PartKinds.Make];
        foreach (string marker in candidate.Markers)
        {
            kinds.Add(marker switch
            {
                "package.json" => 1,
                "Cargo.toml" => 2,
                "go.mod" => 3,
                "pyproject.toml" or "setup.cfg" or "pytest.ini" or "tox.ini" => 4,
                "GNUmakefile" or "makefile" or "Makefile" => 5,
                _ => 0,
            });
        }

        if (candidate.HasPythonTests)
        {
            kinds.Add(4);
        }

        return string.Join(PartKinds.Separator, kinds.Select(kind => order[kind]));
    }

    private WorkspaceFiles WorkspaceFilesOf(string root, string prefix, ReadBudget budget) =>
        new(_reader.ReadText(root, prefix + "pnpm-workspace.yaml", budget), _reader.ReadText(root, prefix + "Cargo.toml", budget), _reader.ReadText(root, prefix + "go.work", budget));

    /// <summary>Whether the marker files the last commit has in the folder are on the disk as files, and its <c>tests/</c> as a folder; no link is one.</summary>
    private bool AreItsFilesThere(string root, PartCandidate candidate) =>
        IsBelowRealFolders(root, candidate.Folder)
        && candidate.Markers.All(marker => files.Read(Path.Combine(root, candidate.Folder, marker)) is { IsRegularFile: true, IsLink: false })
        && (!candidate.HasPythonTests || _reader.IsRealFolder(Path.Combine(root, candidate.Folder, "tests")));

    /// <summary>AC-3: each step on the way is a folder, and no link.</summary>
    private bool IsBelowRealFolders(string root, string folder)
    {
        string at = root;
        foreach (string name in folder.Split('/'))
        {
            at = Path.Combine(at, name);
            if (!_reader.IsRealFolder(at))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The files on the disk when there is no commit to list: no link is followed, no folder that is skipped is entered, and nothing is
    /// given when there are more entries than the cap.
    /// </summary>
    private CommittedPaths Walk(string root, CancellationToken cancellationToken)
    {
        List<string> found = [];
        int notText = 0;
        int entries = 0;
        Stack<string> folders = new([string.Empty]);
        while (folders.TryPop(out string? folder))
        {
            DirectoryInfo at = new(Path.Combine(root, folder));
            try
            {
                foreach (FileSystemInfo entry in at.EnumerateFileSystemInfos("*", WalkOptions))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++entries > EntriesWalked)
                    {
                        return CommittedPaths.None(CommittedPathsState.Cut);
                    }

                    string path = folder.Length == 0 ? entry.Name : folder + "/" + entry.Name;
                    if (entry.Name.Contains('\uFFFD', StringComparison.Ordinal))
                    {
                        notText++;
                    }
                    else if (entry.LinkTarget is not null)
                    {
                        // Neither a folder to enter nor a file to read.
                    }
                    else if (entry is DirectoryInfo)
                    {
                        if (!PartCandidates.IsSkipped(entry.Name))
                        {
                            folders.Push(path);
                        }
                    }
                    else
                    {
                        found.Add(path);
                    }
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // A folder that can't be listed holds no part; the top folder's own look says the rest.
                continue;
            }
        }

        return new CommittedPaths(CommittedPathsState.Listed, found, notText);
    }

    private static readonly EnumerationOptions WalkOptions = new() { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false };

    private static PartsLookState StateOf(CommittedPathsState state) => state switch
    {
        CommittedPathsState.Cut => PartsLookState.Cut,
        CommittedPathsState.Late => PartsLookState.Late,
        _ => PartsLookState.Failed,
    };
}
