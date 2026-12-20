using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Projects;

/// <summary>
/// Reads a project root's marker files for <see cref="CommandDetection"/> (feature 0034, Detection; ADR 0074, point 1). It
/// looks only at the root's own entries, the regular files directly in <c>.github/workflows/</c>, and the top of
/// <c>tests/</c>. Only the named markers are kept, and only regular files that are not links: a linked file, a linked
/// <c>.github</c>, <c>.github/workflows</c> or <c>tests</c> folder, a pipe or a device counts as absent. Each file is opened
/// through <see cref="IFileIdentityReader.OpenRegularFile"/>, beneath the root, never following its last link or waiting on
/// it. A file over <see cref="MaxFileBytes"/>, or one that cannot be read, is kept by name and size with no content. A file
/// detection needs only by name (a lockfile, <c>Cargo.toml</c>, <c>go.mod</c>, <c>uv.lock</c>) is never read. Never throws
/// for a file or folder it cannot read. <paramref name="files"/> is the app's reader; <c>projectRoot</c> is a real path.
/// </summary>
public sealed class MarkerFileReader(IFileIdentityReader files)
{
    public const int MaxFileBytes = 256 * 1024;

    /// <summary>At most this many CI files, solutions or project files are read each; more are kept by name and size.</summary>
    public const int MaxFilesReadPerKind = 64;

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

    public Task<MarkerFiles> ReadAsync(string projectRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return Task.Run(() => Read(projectRoot, cancellationToken), cancellationToken);
    }

    private MarkerFiles Read(string root, CancellationToken cancellationToken)
    {
        List<MarkerFile> found = [];
        if (!IsRealFolder(root))
        {
            return MarkerFiles.Empty;
        }

        List<string> rootNames = Names(root);
        foreach (string name in rootNames.Where(ReadByContent.Contains))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddIfRegular(found, root, name, readContent: true);
        }

        foreach (string name in rootNames.Where(ReadByName.Contains))
        {
            AddIfRegular(found, root, name, readContent: false);
        }

        AddKind(found, root, string.Empty, rootNames, SolutionExtensions, cancellationToken);
        AddKind(found, root, string.Empty, rootNames, ProjectExtensions, cancellationToken);
        if (IsRealFolder(Path.Combine(root, ".github")) && IsRealFolder(Path.Combine(root, WorkflowsFolder)))
        {
            AddKind(found, root, WorkflowsFolder + "/", Names(Path.Combine(root, WorkflowsFolder)), WorkflowExtensions, cancellationToken);
        }

        return new MarkerFiles(found, HasPythonTests(root));
    }

    private void AddKind(List<MarkerFile> found, string root, string prefix, List<string> names, string[] extensions, CancellationToken cancellationToken)
    {
        int read = 0;
        foreach (string name in names.Where(name => extensions.Any(extension => name.EndsWith(extension, StringComparison.Ordinal))))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AddIfRegular(found, root, prefix + name, readContent: read < MaxFilesReadPerKind))
            {
                read++;
            }
        }
    }

    /// <summary>Adds the file when it opens as a regular file beneath the root; true when it was added.</summary>
    private bool AddIfRegular(List<MarkerFile> found, string root, string relative, bool readContent)
    {
        FileOpening opening;
        try
        {
            opening = files.OpenRegularFile(root, relative);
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
    /// pytest template, and no file under <c>tests/</c> is ever read.
    /// </summary>
    private bool HasPythonTests(string root)
    {
        string tests = Path.Combine(root, "tests");
        return IsRealFolder(tests)
            && Names(tests).Any(name => name.StartsWith("test_", StringComparison.Ordinal) && name.EndsWith(".py", StringComparison.Ordinal)
                && files.Read(Path.Combine(tests, name)) is { IsRegularFile: true, IsLink: false });
    }

    private bool IsRealFolder(string path) => files.Read(path) is { IsDirectory: true, IsLink: false };

    /// <summary>The entry names directly in a folder, in ordinal order; none when it cannot be listed.</summary>
    private static List<string> Names(string folder)
    {
        try
        {
            List<string> names = [.. Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>()];
            names.Sort(StringComparer.Ordinal);
            return names;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
