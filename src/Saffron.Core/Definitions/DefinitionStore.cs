using System.Security.Cryptography;
using System.Text;

namespace Saffron.Core.Definitions;

/// <summary>
/// Reads agents and skills from a list of roots, project first (feature 0007, section 2). Files are read when needed;
/// nothing is watched (D-7). A symlink is never followed (section 1.4). Never logs a file's content.
/// </summary>
public sealed class DefinitionStore(IYamlReader yaml) : IDefinitionStore
{
    public const string AgentsFolder = "agents";
    public const string SkillsFolder = "skills";
    public const int MaxAgentBytes = 256 * 1024;
    public const int MaxSkillFiles = 200;
    public const int MaxSkillBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AgentListing>> ListAgentsAsync(IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        List<AgentListing> listings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (DefinitionRoot root in roots)
        {
            foreach (string file in AgentFiles(root))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!seen.Add(name))
                {
                    listings.Add(new AgentListing(name, root.Kind, null, AgentListingState.Hidden, null));
                    continue;
                }

                AgentLoad load = await LoadFileAsync(roots, root, file, cancellationToken).ConfigureAwait(false);
                listings.Add(load.Agent is { } agent
                    ? new AgentListing(name, root.Kind, agent.Agent.Description, AgentListingState.Ready, null, agent.Agent.Model)
                    : new AgentListing(name, root.Kind, load.Description, AgentListingState.Problem, load.Problem));
            }
        }

        return listings;
    }

    /// <inheritdoc/>
    public async Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        foreach (DefinitionRoot root in roots)
        {
            string file = Path.Combine(root.Path, AgentsFolder, name + ".md");
            if (File.Exists(file) || IsLink(file))
            {
                return await LoadFileAsync(roots, root, file, cancellationToken).ConfigureAwait(false);
            }
        }

        return new AgentLoad(null, null, new DefinitionProblem(name, null, "No agent of this name."));
    }

    /// <summary>The lower-case hex SHA-256 of <paramref name="bytes"/>.</summary>
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A skill's manifest hash: over each file's path and hash, in ordinal order of path.</summary>
    public static string ManifestHash(IEnumerable<SkillFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        StringBuilder manifest = new();
        foreach (SkillFile file in files.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            manifest.Append(file.Path).Append('\0').Append(file.Hash).Append('\n');
        }

        return Hash(Encoding.UTF8.GetBytes(manifest.ToString()));
    }

    private static List<string> AgentFiles(DefinitionRoot root)
    {
        string folder = Path.Combine(root.Path, AgentsFolder);
        if (!Directory.Exists(folder) || IsLink(folder))
        {
            return [];
        }

        return Directory.EnumerateFileSystemEntries(folder, "*.md", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private async Task<AgentLoad> LoadFileAsync(IReadOnlyList<DefinitionRoot> roots, DefinitionRoot root, string file, CancellationToken cancellationToken)
    {
        string shown = Shown(root, file);
        string? description = null;
        try
        {
            byte[] bytes = await ReadFileAsync(file, MaxAgentBytes, cancellationToken).ConfigureAwait(false);
            AgentDefinition agent = AgentParser.Parse(yaml, Path.GetFileName(file), Decode(bytes));
            description = agent.Description;
            List<LoadedSkill> skills = [];
            foreach (string skill in agent.Skills)
            {
                LoadedSkill? loaded = await LoadSkillAsync(roots, skill, cancellationToken).ConfigureAwait(false);
                skills.Add(loaded ?? throw new DefinitionFormatException(null, $"The skill {skill} is not in this project's or every project's skills."));
            }

            return new AgentLoad(new LoadedAgent(agent, root.Kind, bytes, Hash(bytes), skills), description, null);
        }
        catch (DefinitionFormatException exception)
        {
            return new AgentLoad(null, description, new DefinitionProblem(exception.Data["file"] as string ?? shown, exception.Line, exception.Message));
        }
        catch (IOException)
        {
            return new AgentLoad(null, description, new DefinitionProblem(shown, null, "The file could not be read."));
        }
        catch (UnauthorizedAccessException)
        {
            return new AgentLoad(null, description, new DefinitionProblem(shown, null, "The file could not be read."));
        }
    }

    private async Task<LoadedSkill?> LoadSkillAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken)
    {
        foreach (DefinitionRoot root in roots)
        {
            string folder = Path.Combine(root.Path, SkillsFolder, name);
            if (!Directory.Exists(folder) && !IsLink(folder))
            {
                continue;
            }

            string shown = Shown(root, Path.Combine(folder, SkillParser.FileName));
            try
            {
                if (IsLink(folder))
                {
                    throw new DefinitionFormatException(null, "The skill's folder is a symlink.");
                }

                List<SkillFile> files = await ReadSkillFilesAsync(folder, cancellationToken).ConfigureAwait(false);
                SkillFile skillFile = files.Find(file => file.Path == SkillParser.FileName)
                    ?? throw new DefinitionFormatException(null, "The skill's folder has no SKILL.md.");
                SkillDefinition skill = SkillParser.Parse(yaml, name, Decode(skillFile.Bytes));
                return new LoadedSkill(skill, root.Kind, files, ManifestHash(files));
            }
            catch (DefinitionFormatException exception)
            {
                exception.Data["file"] = shown;
                throw;
            }
        }

        return null;
    }

    private static async Task<List<SkillFile>> ReadSkillFilesAsync(string folder, CancellationToken cancellationToken)
    {
        List<SkillFile> files = [];
        long total = 0;
        foreach (string entry in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(folder, entry).Replace(Path.DirectorySeparatorChar, '/');
            if (IsLink(entry))
            {
                throw new DefinitionFormatException(null, $"The skill has a symlink, {relative}.");
            }

            if (Directory.Exists(entry))
            {
                continue;
            }

            if (files.Count == MaxSkillFiles)
            {
                throw new DefinitionFormatException(null, $"The skill has more than {MaxSkillFiles} files.");
            }

            byte[] bytes = await ReadFileAsync(entry, MaxSkillBytes, cancellationToken).ConfigureAwait(false);
            total += bytes.Length;
            if (total > MaxSkillBytes)
            {
                throw new DefinitionFormatException(null, $"The skill is larger than {MaxSkillBytes / (1024 * 1024)} MiB.");
            }

            files.Add(new SkillFile(relative, bytes, Hash(bytes)));
        }

        return files;
    }

    private static async Task<byte[]> ReadFileAsync(string file, int maxBytes, CancellationToken cancellationToken)
    {
        if (IsLink(file))
        {
            throw new DefinitionFormatException(null, "The file is a symlink.");
        }

        FileInfo info = new(file);
        if (info.Length > maxBytes)
        {
            throw new DefinitionFormatException(null, $"The file is larger than {maxBytes / 1024} KiB.");
        }

        return await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
    }

    private static string Decode(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new DefinitionFormatException("The file is not UTF-8.", exception);
        }
    }

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    /// <summary>The file as a problem names it: relative to its root, with the root's own name in front.</summary>
    private static string Shown(DefinitionRoot root, string file) =>
        Path.Combine(Path.GetFileName(Path.TrimEndingDirectorySeparator(root.Path)), Path.GetRelativePath(root.Path, file)).Replace(Path.DirectorySeparatorChar, '/');
}

/// <summary>Agents and skills as files (proposal 0001, section 7: one store with a list of roots, project first).</summary>
public interface IDefinitionStore
{
    /// <summary>Every agent in the roots: ready, hidden by the project's, or with its problem (AC-1, AC-7, AC-8).</summary>
    Task<IReadOnlyList<AgentListing>> ListAgentsAsync(IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken);

    /// <summary>The agent <paramref name="name"/> from the first root that has it, with its skills, or its problem.</summary>
    Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken);
}

/// <summary>An agent loaded, or why it could not be. <see cref="Description"/> is set when the file was read that far.</summary>
public sealed record AgentLoad(LoadedAgent? Agent, string? Description, DefinitionProblem? Problem);
