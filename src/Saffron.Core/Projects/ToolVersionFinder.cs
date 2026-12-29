using System.Text.Json;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Projects;

/// <param name="HasToolVersions">The folder or the project's top folder has a <c>.tool-versions</c>, whatever it holds.</param>
internal sealed record NamedVersions(IReadOnlyList<NamedVersion> Versions, bool HasToolVersions);

/// <summary>
/// The version a repository names for a program's tool (feature 0051, AC-27): one plain version of digits and points from its version files, <c>package.json</c>'s
/// <c>engines.node</c> or <c>setup-node</c> in CI. Read by the marker reader's rules, at most <see cref="MostFilesRead"/> files, each by one forward pass. No other
/// text of a file leaves here. Nothing outside the project is read, and nothing is written (AC-29).
/// </summary>
internal sealed class ToolVersionFinder(IFileIdentityReader files)
{
    public const int MostFilesRead = 64;

    private const string ToolVersions = ".tool-versions";
    private const string PackageJson = "package.json";
    private const string Node = "Node";
    private const int MostNumbers = 3;
    private const int LongestNumber = 4;
    private const int LongestCiName = 100;

    private readonly MarkerFileReader _reader = new(files);

    /// <param name="root">The folder the thread works in: a real path.</param>
    /// <param name="folder">Where the command started, below it; empty for that one itself. A version it names is the one a version manager would use there, so the top folder's files aren't read then.</param>
    public NamedVersions Find(string root, string folder, string program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(folder);
        if (VersionedTool.Of(program) is not { } tool)
        {
            return new NamedVersions([], HasToolVersions: true);
        }

        ReadBudget budget = new(MostFilesRead);
        List<NamedVersion> found = [];
        bool hasFile = false;
        foreach (string prefix in folder.Length == 0 ? (string[])[string.Empty] : [folder + "/", string.Empty])
        {
            hasFile |= ReadFolder(found, root, prefix, tool, budget);
            if (found.Count > 0)
            {
                break;
            }
        }

        if (tool.Name == Node)
        {
            foreach (MarkerFile file in _reader.WorkflowFiles(root, budget, cancellationToken))
            {
                Add(found, tool, MarkerFiles.TextOf(file) is { } text ? SetupNodeVersions(text) : [], CiName(file.Path));
            }
        }

        return new NamedVersions(found, hasFile);
    }

    private bool ReadFolder(List<NamedVersion> found, string root, string prefix, VersionedTool tool, ReadBudget budget)
    {
        string? listed = _reader.ReadText(root, prefix + ToolVersions, budget);
        Add(found, tool, [listed is null ? null : FromToolVersions(listed, tool)], ToolVersions);
        string[] own = tool.Name switch { Node => [".nvmrc", ".node-version"], "Python" => [".python-version"], _ => [] };
        foreach (string name in own)
        {
            Add(found, tool, [_reader.ReadText(root, prefix + name, budget) is { } text ? OnlyLine(text) : null], name);
        }

        if (tool.Name == Node)
        {
            Add(found, tool, [_reader.ReadText(root, prefix + PackageJson, budget) is { } package ? EnginesNode(package) : null], PackageJson);
        }

        return listed is not null;
    }

    /// <summary>Adds each that is one plain version and isn't there yet.</summary>
    private static void Add(List<NamedVersion> found, VersionedTool tool, IEnumerable<string?> written, string file)
    {
        foreach (string version in written.Select(Plain).OfType<string>())
        {
            if (!found.Exists(named => named.Version == version))
            {
                found.Add(new NamedVersion(tool.Name, version, file));
            }
        }
    }

    /// <summary>One to three numbers of one to four digits, after a leading <c>v</c>; null for anything else.</summary>
    private static string? Plain(string? written)
    {
        string? version = written is ['v', ..] ? written[1..] : written;
        return version is not null && version.Length <= (MostNumbers * LongestNumber) + MostNumbers - 1
            && version.Split('.') is { Length: <= MostNumbers } numbers && Array.TrueForAll(numbers, number => number.Length is > 0 and <= LongestNumber && number.All(char.IsAsciiDigit))
            ? version : null;
    }

    private static string? FromToolVersions(string text, VersionedTool tool)
    {
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> kept = WithoutComment(line);
            int end = kept.IndexOfAny(' ', '\t');
            if (end > 0 && tool.Aliases.Contains(kept[..end].ToString(), StringComparer.Ordinal))
            {
                ReadOnlySpan<char> rest = kept[end..].TrimStart();
                int next = rest.IndexOfAny(' ', '\t');
                return (next < 0 ? rest : rest[..next]).ToString();
            }
        }

        return null;
    }

    /// <summary>The one line of a version file that says anything; null when more than one does.</summary>
    private static string? OnlyLine(string text)
    {
        string? only = null;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> kept = WithoutComment(line);
            if (kept.IsEmpty)
            {
                continue;
            }

            if (only is not null)
            {
                return null;
            }

            only = kept.ToString();
        }

        return only;
    }

    private static string? EnginesNode(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("engines", out JsonElement engines) && engines.ValueKind == JsonValueKind.Object
                && engines.TryGetProperty("node", out JsonElement node) && node.ValueKind == JsonValueKind.String
                ? node.GetString() : null;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // The second is what a text with half of a surrogate pair throws as it is read.
            return null;
        }
    }

    /// <summary>Each <c>node-version:</c> between a <c>uses: actions/setup-node@…</c> and the next step.</summary>
    private static List<string?> SetupNodeVersions(string text)
    {
        List<string?> found = [];
        bool inStep = false;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> kept = WithoutComment(line);
            if (kept.StartsWith("- "))
            {
                inStep = false;
                kept = kept[2..].TrimStart();
            }

            if (kept.StartsWith("uses:"))
            {
                inStep = Unquoted(kept["uses:".Length..]).StartsWith("actions/setup-node@");
            }
            else if (inStep && kept.StartsWith("node-version:"))
            {
                found.Add(Unquoted(kept["node-version:".Length..]).ToString());
            }
        }

        return found;
    }

    private static ReadOnlySpan<char> WithoutComment(ReadOnlySpan<char> line)
    {
        int comment = line.IndexOf('#');
        return (comment < 0 ? line : line[..comment]).Trim();
    }

    private static ReadOnlySpan<char> Unquoted(ReadOnlySpan<char> value)
    {
        value = value.Trim();
        if (value.Length >= 2 && (value[0] is '\'' or '"') && value[^1] == value[0])
        {
            return value[1..^1];
        }

        return value;
    }

    /// <summary>A CI file's own name when it is plain; otherwise only what it is.</summary>
    private static string CiName(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        return name.Length <= LongestCiName && (char.IsAsciiLetterOrDigit(name[0]) || name[0] == '_')
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')
            ? name : "a CI file";
    }
}
