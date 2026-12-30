using System.Text;

namespace Saffron.Core.Projects;

/// <summary>
/// One marker file at a project's root, or under its <c>.github/workflows/</c> (feature 0034, Detection; ADR 0074, point 1).
/// <paramref name="Path"/> is relative to the root with <c>/</c> between parts. <paramref name="Content"/> is null when the
/// file was not read: detection needs only its name (a lockfile, <c>Cargo.toml</c>, <c>go.mod</c>), it is larger than
/// <see cref="MarkerFileReader.MaxFileBytes"/>, or it could not be read. Its content is the repository's text: never logged.
/// </summary>
public sealed record MarkerFile(string Path, long Size, byte[]? Content);

/// <summary>
/// A listing or a kind of marker file that <see cref="MarkerFileReader"/> gave up on because it held more than its cap
/// (infosec over feature 0034, L-3). A kind that overflows is not detected: none of its files is opened or kept.
/// </summary>
public enum MarkerKind
{
    /// <summary>The root held more than <see cref="MarkerFileReader.MaxEntriesListed"/> entries: no marker file is kept.</summary>
    Root = 1,

    /// <summary>More than <see cref="MarkerFileReader.MaxFilesOpenedPerKind"/> <c>*.sln</c> and <c>*.slnx</c> at the root.</summary>
    Solutions = 2,

    /// <summary>More than <see cref="MarkerFileReader.MaxFilesOpenedPerKind"/> <c>*.csproj</c> and <c>*.fsproj</c> at the root.</summary>
    Projects = 3,

    /// <summary><c>.github/workflows/</c> held too many entries, or too many CI files.</summary>
    Workflows = 4,

    /// <summary><c>tests/</c> held more than <see cref="MarkerFileReader.MaxEntriesListed"/> entries.</summary>
    PythonTests = 5,
}

/// <summary>
/// A read-only view of a project root's marker files, built by <see cref="MarkerFileReader"/> from disk or by a test in
/// memory. Only regular files that are not links are in it. <see cref="HasPythonTests"/> says whether the root's
/// <c>tests/</c> folder holds a <c>test_*.py</c>; nothing else below the root but <c>.github/workflows/</c> is looked at.
/// </summary>
public sealed class MarkerFiles
{
    private const string WorkflowsFolder = ".github/workflows/";

    private readonly SortedDictionary<string, MarkerFile> _files = new(StringComparer.Ordinal);

    public MarkerFiles(IEnumerable<MarkerFile> files, bool hasPythonTests, IEnumerable<MarkerKind>? overflowed = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (MarkerFile file in files)
        {
            if (!_files.TryAdd(file.Path, file))
            {
                throw new ArgumentException("A marker file appears twice.", nameof(files));
            }
        }

        HasPythonTests = hasPythonTests;
        Overflowed = new SortedSet<MarkerKind>(overflowed ?? []);
    }

    public static MarkerFiles Empty { get; } = new([], hasPythonTests: false);

    /// <summary>Every marker file, in ordinal order of its path.</summary>
    public IReadOnlyCollection<MarkerFile> Files => _files.Values;

    /// <summary>Whether <c>tests/</c> at the root holds a <c>test_*.py</c> file.</summary>
    public bool HasPythonTests { get; }

    /// <summary>The listings and kinds that held more than their cap, in order; none of their files is here.</summary>
    public IReadOnlySet<MarkerKind> Overflowed { get; }

    /// <summary>The files directly at the root, in ordinal order of their names.</summary>
    public IEnumerable<MarkerFile> AtRoot => _files.Values.Where(file => !file.Path.Contains('/', StringComparison.Ordinal));

    /// <summary>The CI files under <c>.github/workflows/</c>, in ordinal order of their names.</summary>
    public IEnumerable<MarkerFile> Workflows => _files.Values.Where(file => file.Path.StartsWith(WorkflowsFolder, StringComparison.Ordinal));

    /// <summary>The same without its CI files: they only choose for the top folder (feature 0051, AC-7).</summary>
    internal MarkerFiles WithoutWorkflows() =>
        new(_files.Values.Where(file => !file.Path.StartsWith(WorkflowsFolder, StringComparison.Ordinal)), HasPythonTests, Overflowed.Where(kind => kind != MarkerKind.Workflows));

    public bool Has(string path) => _files.ContainsKey(path);

    /// <summary>The file's text as UTF-8, or null when it is not here or was not read.</summary>
    public string? Text(string path) => _files.TryGetValue(path, out MarkerFile? file) ? TextOf(file) : null;

    /// <summary>The file's text as UTF-8, without a leading byte order mark; null when it was not read.</summary>
    internal static string? TextOf(MarkerFile file) =>
        file.Content is { } content ? Encoding.UTF8.GetString(content.AsSpan().StartsWith(Utf8ByteOrderMark) ? content.AsSpan(Utf8ByteOrderMark.Length) : content) : null;

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];
}
