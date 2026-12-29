using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Projects;

/// <summary>
/// Reads a project root's marker files for <see cref="CommandDetection"/> (feature 0034, Detection; ADR 0074, point 1). It
/// looks only at the root's own entries, the regular files directly in <c>.github/workflows/</c>, and the top of
/// <c>tests/</c>. Only the named markers are kept, and only regular files that are not links: a linked file, a linked
/// <c>.github</c>, <c>.github/workflows</c> or <c>tests</c> folder, a pipe or a device counts as absent. Each file is opened
/// through <see cref="IFileIdentityReader.OpenWithoutLinks"/> from the project's root, so a folder on the way that is changed for a
/// link meanwhile opens nothing (feature 0051, infosec L-6), and nothing is waited on. A file over <see cref="MaxFileBytes"/>, or one that cannot be read, is kept by name and size with no content. A file
/// detection needs only by name (a lockfile, <c>Cargo.toml</c>, <c>go.mod</c>, <c>uv.lock</c>) is never read. Never throws
/// for a file or folder it cannot read. <paramref name="files"/> is the app's reader; <c>projectRoot</c> is a real path.
/// <para>
/// Listings and opens are capped too (infosec over feature 0034, L-3). A folder listing stops after
/// <see cref="MaxEntriesListed"/> entries; a root, <c>.github/workflows/</c> or <c>tests/</c> with more is not looked into at all.
/// A kind (solutions, project files, CI files) with more than <see cref="MaxFilesOpenedPerKind"/> matching names opens none of
/// them. Either way the kind is named in <see cref="MarkerFiles.Overflowed"/> and is not detected: a .NET root whose
/// solutions or project files overflow chooses no solution and detects no .NET, and overflowed CI files choose nothing. The
/// rule depends only on how many entries there are, never on the order the folder lists them, so the fingerprint is the
/// same for the same folder.
/// </para>
/// </summary>
public sealed class MarkerFileReader(IFileIdentityReader files)
{
    public const int MaxFileBytes = 256 * 1024;

    /// <summary>At most this many CI files, solutions or project files are read each; more are kept by name and size.</summary>
    public const int MaxFilesReadPerKind = 64;

    /// <summary>A kind with more matching names than this opens none of them and is not detected.</summary>
    public const int MaxFilesOpenedPerKind = 256;

    /// <summary>A folder with more entries than this is not looked into; its listing stops at the next entry.</summary>
    public const int MaxEntriesListed = 4096;

    private const string WorkflowsFolder = ".github/workflows";

    /// <summary>Markers whose content detection reads.</summary>
    private static readonly HashSet<string> ReadByContent = new(StringComparer.Ordinal)
    {
        "global.json", "package.json", "pyproject.toml", "setup.cfg", "pytest.ini", "tox.ini", "GNUmakefile", "makefile", "Makefile",
    };

    /// <summary>Markers whose name is all detection needs.</summary>
    private static readonly HashSet<string> ReadByName = new(StringComparer.Ordinal)
    {
        "package-lock.json", "pnpm-lock.yaml", "yarn.lock", "Cargo.toml", "go.mod", "uv.lock",
    };

    private static readonly string[] SolutionExtensions = [".sln", ".slnx"];
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj"];
    private static readonly string[] WorkflowExtensions = [".yml", ".yaml"];

    /// <summary>
    /// Whether a file of this name, directly in a folder, may make the folder a part (feature 0051, AC-1). A lockfile and
    /// <c>global.json</c> only choose a line. A Makefile and a Python project's file make one only by what they hold.
    /// </summary>
    internal static bool IsMarkerName(string name) => name switch
    {
        "package.json" or "Cargo.toml" or "go.mod" or "pyproject.toml" or "setup.cfg" or "pytest.ini" or "tox.ini" or "GNUmakefile" or "makefile" or "Makefile" => true,
        _ => SolutionExtensions.Any(extension => name.EndsWith(extension, StringComparison.Ordinal)) || ProjectExtensions.Any(extension => name.EndsWith(extension, StringComparison.Ordinal)),
    };

    public Task<MarkerFiles> ReadAsync(string projectRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return Task.Run(() => Read(projectRoot, cancellationToken), cancellationToken);
    }

    /// <summary>One small file below <paramref name="root"/>, by the marker files' rules; null when it isn't there or can't be read so.</summary>
    internal string? ReadText(string root, string name, ReadBudget budget)
    {
        List<MarkerFile> found = [];
        return AddIfRegular(found, (root, string.Empty), name, readContent: true, budget) ? MarkerFiles.TextOf(found[0]) : null;
    }

    internal bool IsRealFolder(string path) => files.Read(path) is { IsDirectory: true, IsLink: false };

    /// <param name="budget">How many files may still be read (feature 0051, AC-3); null for the top folder alone, which has its own caps.</param>
    /// <param name="part">The folder below <paramref name="projectRoot"/> to read, '/' between names; empty for the root itself. A file's <see cref="MarkerFile.Path"/> is below it.</param>
    internal MarkerFiles Read(string projectRoot, CancellationToken cancellationToken, ReadBudget? budget = null, string part = "")
    {
        List<MarkerFile> found = [];
        string root = part.Length == 0 ? projectRoot : Path.Combine(projectRoot, part);
        (string, string) opened = (projectRoot, part.Length == 0 ? string.Empty : part + "/");
        if (!IsRealFolder(root))
        {
            return MarkerFiles.Empty;
        }

        if (Names(root, cancellationToken) is not { } rootNames)
        {
            return new MarkerFiles([], hasPythonTests: false, [MarkerKind.Root]);
        }

        HashSet<MarkerKind> overflowed = [];
        foreach (string name in rootNames.Where(ReadByContent.Contains))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddIfRegular(found, opened, name, readContent: true, budget);
        }

        foreach (string name in rootNames.Where(ReadByName.Contains))
        {
            AddIfRegular(found, opened, name, readContent: false, budget);
        }

        AddKind(found, overflowed, MarkerKind.Solutions, (opened, string.Empty), rootNames, SolutionExtensions, budget, cancellationToken);
        AddKind(found, overflowed, MarkerKind.Projects, (opened, string.Empty), rootNames, ProjectExtensions, budget, cancellationToken);
        AddWorkflows(found, overflowed, opened, budget, cancellationToken);
        bool hasPythonTests = HasPythonTests(root, overflowed, cancellationToken);
        return new MarkerFiles(found, hasPythonTests, overflowed);
    }

    /// <summary>The CI files alone, by the same rules (feature 0051, AC-27); none past their caps.</summary>
    internal IReadOnlyList<MarkerFile> WorkflowFiles(string root, ReadBudget budget, CancellationToken cancellationToken)
    {
        List<MarkerFile> found = [];
        AddWorkflows(found, [], (root, string.Empty), budget, cancellationToken);
        return found;
    }

    private void AddWorkflows(List<MarkerFile> found, HashSet<MarkerKind> overflowed, (string Root, string Prefix) opened, ReadBudget? budget, CancellationToken cancellationToken)
    {
        string root = Path.Combine(opened.Root, opened.Prefix);
        if (!IsRealFolder(Path.Combine(root, ".github")) || !IsRealFolder(Path.Combine(root, WorkflowsFolder)))
        {
            return;
        }

        if (Names(Path.Combine(root, WorkflowsFolder), cancellationToken) is { } names)
        {
            AddKind(found, overflowed, MarkerKind.Workflows, (opened, WorkflowsFolder + "/"), names, WorkflowExtensions, budget, cancellationToken);
        }
        else
        {
            overflowed.Add(MarkerKind.Workflows);
        }
    }

    /// <summary>Adds the kind's files, or, when more than <see cref="MaxFilesOpenedPerKind"/> names match, none and names it overflowed.</summary>
    private void AddKind(
        List<MarkerFile> found, HashSet<MarkerKind> overflowed, MarkerKind kind, ((string Root, string Prefix) Opened, string Prefix) folder, List<string> names, string[] extensions,
        ReadBudget? budget, CancellationToken cancellationToken)
    {
        List<string> matching = [.. names.Where(name => extensions.Any(extension => name.EndsWith(extension, StringComparison.Ordinal)))];
        if (matching.Count > MaxFilesOpenedPerKind)
        {
            overflowed.Add(kind);
            return;
        }

        int read = 0;
        foreach (string name in matching)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AddIfRegular(found, folder.Opened, folder.Prefix + name, readContent: read < MaxFilesReadPerKind, budget))
            {
                read++;
            }
        }
    }

    /// <summary>Adds the file when it opens as a regular file with no link on its way from the project's root; true when it was added.</summary>
    /// <param name="opened">The project's root, and the path from it to the folder being read, with its last '/'.</param>
    private bool AddIfRegular(List<MarkerFile> found, (string Root, string Prefix) opened, string relative, bool readContent, ReadBudget? budget)
    {
        FileOpening opening;
        try
        {
            opening = files.OpenWithoutLinks(opened.Root, opened.Prefix + relative);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (opening.Handle is not { } handle)
        {
            return false;
        }

        using (handle)
        {
            try
            {
                long size = RandomAccess.GetLength(handle);
                if (readContent && size <= MaxFileBytes && budget?.TryTake() == false)
                {
                    return false;
                }

                found.Add(new MarkerFile(relative, size, readContent && size <= MaxFileBytes ? ReadBounded(handle, size) : null));
                return true;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>The file's bytes, or null when it grew since its length was read.</summary>
    private static byte[]? ReadBounded(SafeFileHandle handle, long size)
    {
        // One byte more than its length: a file that grew after its length was read is not returned cut short, nor read.
        byte[] content = new byte[(int)Math.Min(size, MaxFileBytes) + 1];
        int total = 0;
        int read;
        while (total < content.Length && (read = RandomAccess.Read(handle, content.AsSpan(total), total)) > 0)
        {
            total += read;
        }

        return total < content.Length ? content[..total] : null;
    }

    /// <summary>
    /// Whether the top of <c>tests/</c>, a real folder, holds a regular <c>test_*.py</c> that is not a link. The listing and
    /// the look at each name are not one step, so a folder swapped meanwhile can change the answer; it can only choose the
    /// pytest template, and no file under <c>tests/</c> is ever read. A <c>tests/</c> over <see cref="MaxEntriesListed"/>
    /// entries is named overflowed and holds none.
    /// </summary>
    private bool HasPythonTests(string root, HashSet<MarkerKind> overflowed, CancellationToken cancellationToken)
    {
        string tests = Path.Combine(root, "tests");
        if (!IsRealFolder(tests))
        {
            return false;
        }

        if (Names(tests, cancellationToken) is not { } names)
        {
            overflowed.Add(MarkerKind.PythonTests);
            return false;
        }

        foreach (string name in names.Where(name => name.StartsWith("test_", StringComparison.Ordinal) && name.EndsWith(".py", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Read(Path.Combine(tests, name)) is { IsRegularFile: true, IsLink: false })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The entry names directly in a folder, in ordinal order; none when it cannot be listed; null when it holds more than
    /// <see cref="MaxEntriesListed"/> entries, found by stopping at the next one.
    /// </summary>
    private static List<string>? Names(string folder, CancellationToken cancellationToken)
    {
        List<string> names = [];
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (names.Count == MaxEntriesListed)
                {
                    return null;
                }

                if (Path.GetFileName(entry) is { Length: > 0 } name)
                {
                    names.Add(name);
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }
}

/// <summary>How many marker files the look for a project's parts may still read, all parts together (feature 0051, AC-3). One thread uses it.</summary>
internal sealed class ReadBudget(int most)
{
    private int _left = most;

    /// <summary>A file was not read for it: what was being read is not whole.</summary>
    public bool RanOut { get; private set; }

    public bool TryTake()
    {
        RanOut |= _left == 0;
        return !RanOut && _left-- > 0;
    }
}
