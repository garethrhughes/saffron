using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Core.Projects;

/// <summary>One part as it was found: its folder and kind, and what was detected in it, under its own marker files' fingerprint.</summary>
internal sealed record FoundPart(string Folder, string Kind, CommandDetectionResult Detected, string Fingerprint)
{
    public bool PastCap { get; init; }

    /// <summary>The kinds whose tests its check leaves out; null for none.</summary>
    public UntestedKinds? Untested { get; init; }

    /// <summary><see cref="Detected"/> is a thread's own line, and isn't what would be detected now.</summary>
    public bool IsAnother { get; init; }

    public override string ToString() => $"{nameof(FoundPart)} {{ {nameof(Kind)} = {Kind} }}";
}

/// <param name="Top">The top folder's marker files, whether they make it a part or not.</param>
/// <param name="Parts">The parts in the order of their folders, the top folder first when it is one.</param>
internal sealed record FoundParts(MarkerFiles Top, IReadOnlyList<FoundPart> Parts, ProjectPartsLook Look)
{
    /// <summary>The folders that a part above builds and tests: nothing keeps them, so all there are.</summary>
    public IReadOnlyList<PartMember> Known { get; init; } = [];

    /// <summary>From a walk: folders that couldn't be listed, so that nothing is known of what is in them.</summary>
    public int Unlisted { get; init; }

    /// <summary>From a walk: folders whose names aren't text.</summary>
    public int FoldersNotText { get; init; }
}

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

    /// <summary>What is in a thread's folder at a check (AC-20): the same look over the files on the disk. Git isn't asked, so what is ignored or not committed is seen too.</summary>
    public Task<ProjectLook> LookAsync(string folder, ProjectCommandSet kept, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(kept);
        return Task.Run(() => LookOf(Find(folder, Walk(folder, cancellationToken), cancellationToken, new KeptLines(kept))), cancellationToken);
    }

    private static ProjectLook LookOf(FoundParts found) => new(found.Look.State)
    {
        Parts = [.. found.Parts.Select(part => new ProjectPart(part.Folder, part.Kind) { PastCap = part.PastCap })],
        Known = found.Known,
        NotKnown = found.Look.Members,
        MoreNotKnown = found.Look.MoreMembers,
        Over = found.Look.Over,
        TooDeep = found.Look.TooDeep,

        // One that went, or was changed for a link, between the walk and the read is one that wasn't read.
        Unread = found.Look.Unread + found.Look.NotThere + found.Unlisted,
        NotText = found.FoldersNotText,
        Untested = [.. found.Parts.Select(part => part.Untested).OfType<UntestedKinds>()],
        Changed = [.. found.Parts.Where(part => part.IsAnother).Select(part => part.Folder)],
    };

    /// <inheritdoc cref="IProjectCommandDetector.IsThereAsync"/>
    public Task<bool> IsThereAsync(string folder, ProjectCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(command);
        return Task.Run(() => IsThere(folder, command, cancellationToken), cancellationToken);
    }

    private bool IsThere(string root, ProjectCommand command, CancellationToken cancellationToken)
    {
        if (command.Folder.Length > 0 && _reader.FilesOf(root, command.Folder, [], hasPythonTests: false, read: null) != FolderFiles.There)
        {
            return false;
        }

        if (command.Source != ProjectCommandSource.Detected)
        {
            return true;
        }

        ReadBudget budget = new(MostFilesRead);
        MarkerFiles markers = command.Folder.Length == 0 ? _reader.Read(root, cancellationToken, budget) : _reader.Read(root, cancellationToken, budget, command.Folder);
        return CommandDetection.KindsOf(command.Line).IsSubsetOf(CommandDetection.KindOf(markers).Split(PartKinds.Separator));
    }

    /// <param name="kept">For a look at a thread's folder: what its checks run there. Null to detect them.</param>
    private FoundParts Find(string root, CommittedPaths listed, CancellationToken cancellationToken, KeptLines? kept = null)
    {
        ReadBudget budget = new(MostFilesRead);
        MarkerFiles top = _reader.Read(root, cancellationToken, budget);
        (CommandDetectionResult topDetected, bool isTopAnother) = RunIn(ProjectPart.Top, top);
        List<FoundPart> parts = [];
        Dictionary<string, PartWorkspace> workspaces = new(StringComparer.Ordinal);
        string topKind = CommandDetection.KindOf(top);
        if (topKind.Length > 0)
        {
            parts.Add(new FoundPart(ProjectPart.Top, topKind, topDetected, CommandDetection.Fingerprint(top)) { Untested = CommandDetection.UntestedOf(ProjectPart.Top, top, topDetected, isTopAnother), IsAnother = isTopAnother });
        }

        if (listed.State != CommittedPathsState.Listed)
        {
            return new FoundParts(top, parts, new ProjectPartsLook(StateOf(listed.State)));
        }

        PartCandidates candidates = PartCandidates.Of(listed.Paths, cancellationToken);
        workspaces.Add(ProjectPart.Top, new PartWorkspace(ProjectPart.Top, top, topDetected, WorkspaceFilesOf(root, string.Empty, budget), isTopAnother));
        List<PartMember> members = [];
        List<PartMember> known = [];
        int over = 0;
        int looked = 0;
        int more = 0;
        int notThere = 0;
        int unread = 0;

        // A thread's own projects come first, so that no number of folders made since keeps them from being looked at.
        foreach (PartCandidate candidate in candidates.Folders.OrderBy(folder => kept?.HasCheck(folder.Folder) != true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++looked > MostCandidates)
            {
                over++;
                continue;
            }

            // One with a check of its own that the thread runs stays a project, whatever was added above it.
            bool isOwn = kept?.HasCheck(candidate.Folder) == true;
            string? pytestAbove = PytestAbove(candidate.Folder, parts);
            (Naming naming, string of) = isOwn ? (Naming.None, string.Empty) : NamedAbove(candidate, workspaces, pytestAbove is not null);
            if (naming != Naming.None)
            {
                AddMember(candidate, naming, of);
                continue;
            }

            if (!isOwn && candidate.Markers.Count == 0 && pytestAbove is not null)
            {
                // Only a tests folder, and a part above whose pytest looks below its own folder, unless its settings keep it out: they aren't worked out.
                AddMember(candidate, Naming.NotKnown, string.Empty);
                continue;
            }

            if (!isOwn && (over > 0 || parts.Count >= MostParts))
            {
                AddPastCap(candidate);
                continue;
            }

            if (!AreThere(candidate, read: null))
            {
                continue;
            }

            MarkerFiles markers = _reader.Read(root, cancellationToken, budget, candidate.Folder).WithoutWorkflows();
            WorkspaceFiles own = WorkspaceFilesOf(root, candidate.Folder + "/", budget);
            if (budget.RanOut)
            {
                AddPastCap(candidate);
                continue;
            }

            (naming, of) = isOwn ? (Naming.None, string.Empty) : NamedAbove(candidate, workspaces, pytestAbove is not null, CommandDetection.GivingNoCommand(markers));
            if (naming != Naming.None)
            {
                // Named by a marker, and the markers nobody names give no command.
                AddMember(candidate, naming, of);
                continue;
            }

            string kind = CommandDetection.KindOf(markers);
            if (kind.Length == 0)
            {
                // A Makefile with no check, say, is no project. One whose files are gone or weren't read is one that was dropped.
                AreThere(candidate, markers);
                continue;
            }

            (CommandDetectionResult detected, bool isAnother) = RunIn(candidate.Folder, markers);
            parts.Add(new FoundPart(candidate.Folder, kind, detected, CommandDetection.Fingerprint(markers)) { Untested = CommandDetection.UntestedOf(candidate.Folder, markers, detected, isAnother), IsAnother = isAnother });
            workspaces.Add(candidate.Folder, new PartWorkspace(candidate.Folder, markers, detected, own, isAnother));
        }

        if (kept is not null)
        {
            parts.Sort((one, other) => string.CompareOrdinal(one.Folder, other.Folder));
        }

        int tooDeep = 0;
        foreach (PartCandidate candidate in candidates.TooDeep)
        {
            // One that a part above builds and tests isn't left out. Past the cap they are only counted.
            cancellationToken.ThrowIfCancellationRequested();
            bool isTested = ++looked <= MostCandidates && NamedAbove(candidate, workspaces, PytestAbove(candidate.Folder, parts) is not null).Naming == Naming.Known;
            tooDeep += isTested ? 0 : 1;
        }

        return new FoundParts(top, parts, new ProjectPartsLook(PartsLookState.Whole, over, tooDeep, candidates.Skipped, listed.NotText) { Members = members, MoreMembers = more, NotThere = notThere, Unread = unread }) { Known = known, Unlisted = listed.Unlisted, FoldersNotText = listed.FoldersNotText };

        (CommandDetectionResult Check, bool IsAnother) RunIn(string folder, MarkerFiles markers)
        {
            CommandDetectionResult now = CommandDetection.Detect(markers);
            bool isAnother = false;
            return (kept?.InPlaceOf(now, folder, out isAnother) ?? now, isAnother);
        }

        bool AreThere(PartCandidate candidate, MarkerFiles? read)
        {
            FolderFiles found = _reader.FilesOf(root, candidate.Folder, candidate.Markers, candidate.HasPythonTests, read);
            notThere += found == FolderFiles.Gone ? 1 : 0;
            unread += found == FolderFiles.Unread ? 1 : 0;
            return found == FolderFiles.There;
        }

        void AddMember(PartCandidate candidate, Naming naming, string of)
        {
            if (naming == Naming.NotKnown && members.Count < MostMembersKept)
            {
                // Its Python tests alone are enough not to know, whoever names the folder.
                members.Add(candidate.HasPythonTests && PytestAbove(candidate.Folder, parts) is { } pytest
                    ? new PartMember(candidate.Folder, pytest) { IsBelowPytest = true }
                    : new PartMember(candidate.Folder, of));
            }
            else if (naming == Naming.NotKnown)
            {
                more++;
            }
            else
            {
                known.Add(new PartMember(candidate.Folder, of));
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

    /// <summary>The nearest part above that runs its tests with pytest, which looks below its own folder; null for none. A Python project whose check tests with something else is none.</summary>
    private static string? PytestAbove(string folder, List<FoundPart> parts) =>
        parts.Where(part => CommandDetection.TestsWithPytest(part.Detected) && (part.Folder.Length == 0 || folder.StartsWith(part.Folder + "/", StringComparison.Ordinal))).MaxBy(part => part.Folder.Length)?.Folder;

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

    /// <summary>
    /// The files on the disk when there is no commit to list: no link is followed, no folder that is skipped is entered, and nothing is
    /// given when there are more entries than the cap.
    /// </summary>
    private CommittedPaths Walk(string root, CancellationToken cancellationToken)
    {
        List<string> found = [];
        int notText = 0;
        int foldersNotText = 0;
        int unlisted = 0;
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
                        foldersNotText += entry is DirectoryInfo && entry.LinkTarget is null ? 1 : 0;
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
                // A folder that can't be listed holds no part that is known.
                unlisted++;
            }
        }

        return new CommittedPaths(CommittedPathsState.Listed, found, notText) { Unlisted = unlisted, FoldersNotText = foldersNotText };
    }

    private static readonly EnumerationOptions WalkOptions = new() { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false };

    private static PartsLookState StateOf(CommittedPathsState state) => state switch
    {
        CommittedPathsState.Cut => PartsLookState.Cut,
        CommittedPathsState.Late => PartsLookState.Late,
        _ => PartsLookState.Failed,
    };
}
