using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Definitions.Import;

/// <summary>A file of a skill to write, as converted and with Saffron's rewrite (feature 0009, section 5).</summary>
internal sealed record PlannedFile(string Path, byte[] Plain, byte[] Rewritten);

internal sealed record PlannedAgent(string Name, string Source, string SourceHash, string Plain, string Rewritten);

internal sealed record PlannedSkill(string Name, string Source, string SourceHash, IReadOnlyList<PlannedFile> Files);

/// <summary>What an import would write, before the target is looked at. <see cref="Fingerprint"/> hashes every source file read.</summary>
internal sealed record ImportPlan(
    string From, IReadOnlyList<PlannedAgent> Agents, IReadOnlyList<PlannedSkill> Skills, IReadOnlyList<ImportNotice> Notices, int ConflictLines,
    string Fingerprint);

/// <summary>The chosen folder cannot be imported from; nothing was planned.</summary>
internal sealed class ImportFolderException(ImportRefusal reason, string? detail) : Exception(detail ?? reason.ToString())
{
    public ImportRefusal Reason { get; } = reason;

    public string? Detail { get; } = detail;
}

/// <summary>
/// Reads a folder of Claude-format agents within 3a's limits (feature 0009, section 1; AC-9) and plans what Saffron would
/// write. Reads only; a file with a problem becomes a notice and the others still plan.
/// </summary>
internal static class ClaudeImportPlanner
{
    public const int MaxAgents = 100;

    public const int MaxSkills = 100;

    public static async Task<ImportPlan> PlanAsync(IYamlReader yaml, string folder, IReadOnlyCollection<string> models, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(root) || DefinitionStore.IsLink(root))
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, "The folder is gone, or is a link.");
        }

        string from = Path.GetFileName(root);
        string source = root;
        if (!Directory.Exists(Path.Combine(root, DefinitionStore.AgentsFolder)))
        {
            // A project folder that holds the tool's own hidden folder: the one hidden folder with agents in it, whatever its name.
            string[] hidden = [.. Directory.EnumerateDirectories(root, ".*")
                .Where(entry => !DefinitionStore.IsLink(entry) && Directory.Exists(Path.Combine(entry, DefinitionStore.AgentsFolder)))];
            if (hidden.Length == 1)
            {
                source = hidden[0];
            }
        }

        List<ImportNotice> notices = [];
        List<string> fingerprint = [];
        int conflicts = 0;
        List<PlannedSkill> skills = [];

        PlannedSkill? shared = await SharedSkillAsync(source, notices, fingerprint, cancellationToken).ConfigureAwait(false);
        if (shared is not null)
        {
            skills.Add(shared);
            conflicts += SkillConflicts(shared);
        }

        foreach (PlannedSkill skill in await SkillsAsync(yaml, source, shared is not null, notices, fingerprint, cancellationToken).ConfigureAwait(false))
        {
            skills.Add(skill);
            conflicts += SkillConflicts(skill);
        }

        List<PlannedAgent> agents = [];
        foreach (string file in Listed(Path.Combine(source, DefinitionStore.AgentsFolder), directories: false, MaxAgents, "agents"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string shown = $"{DefinitionStore.AgentsFolder}/{Path.GetFileName(file)}";
            if (ClaudeFormat.Orchestrators.Contains(name, StringComparer.Ordinal))
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Orchestrator, name));
                continue;
            }

            try
            {
                byte[] bytes = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken).ConfigureAwait(false);
                string hash = DefinitionStore.Hash(bytes);
                fingerprint.Add($"{shown}:{hash}");
                ConvertedAgent converted = ClaudeFormat.ConvertAgent(yaml, Path.GetFileName(file), DefinitionStore.Decode(bytes), shared is not null, models);
                agents.Add(new PlannedAgent(converted.Name, file, hash, converted.Plain, converted.Rewritten));
                notices.AddRange(converted.Notices);
                conflicts += converted.ConflictLines;
            }
            catch (DefinitionFormatException problem)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, new DefinitionProblem(shown, problem.Line, problem.Message).ToString()));
            }
            catch (IOException)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, $"{shown}: The file cannot be read."));
            }
        }

        fingerprint.Sort(StringComparer.Ordinal);
        return new ImportPlan(from, agents, skills, notices, conflicts, DefinitionStore.Hash(Encoding.UTF8.GetBytes(string.Join('\n', fingerprint))));
    }

    /// <summary>The shared files as the skill <c>engineering-rules</c> (section 3), or null when there are none or they cannot be read.</summary>
    private static async Task<PlannedSkill?> SharedSkillAsync(string source, List<ImportNotice> notices, List<string> fingerprint, CancellationToken cancellationToken)
    {
        string rules = Path.Combine(source, ClaudeFormat.RulesFile);
        bool any = File.Exists(rules) || ClaudeFormat.SharedFolders.Any(folder => Directory.Exists(Path.Combine(source, folder)));
        if (!any)
        {
            return null;
        }

        try
        {
            List<SkillFile> files = [];
            if (File.Exists(rules))
            {
                byte[] bytes = await DefinitionStore.ReadFileAsync(rules, DefinitionStore.MaxSkillBytes, cancellationToken).ConfigureAwait(false);
                files.Add(new SkillFile(ClaudeFormat.RulesFile, bytes, DefinitionStore.Hash(bytes)));
            }

            foreach (string folder in ClaudeFormat.SharedFolders)
            {
                string path = Path.Combine(source, folder);
                if (!Directory.Exists(path) && !DefinitionStore.IsLink(path))
                {
                    continue;
                }

                if (DefinitionStore.IsLink(path))
                {
                    throw new DefinitionFormatException(null, $"{folder} is a symlink.");
                }

                foreach (SkillFile file in await DefinitionStore.ReadSkillFilesAsync(path, cancellationToken).ConfigureAwait(false))
                {
                    files.Add(file with { Path = $"{folder}/{file.Path}" });
                }
            }

            if (files.Count + 1 > DefinitionStore.MaxSkillFiles)
            {
                throw new DefinitionFormatException(null, $"The skill has more than {DefinitionStore.MaxSkillFiles} files.");
            }

            if (files.Sum(file => (long)file.Bytes.Length) > DefinitionStore.MaxSkillBytes)
            {
                throw new DefinitionFormatException(null, $"The skill is larger than {DefinitionStore.MaxSkillBytes / (1024 * 1024)} MiB.");
            }

            fingerprint.AddRange(files.Select(file => $"shared/{file.Path}:{file.Hash}"));
            bool flagged = files.Any(file => Conflicts(file.Bytes) > 0);
            List<PlannedFile> planned =
            [
                new PlannedFile(SkillParser.FileName, Encoding.UTF8.GetBytes(ClaudeFormat.SharedSkillFile(note: false)), Encoding.UTF8.GetBytes(ClaudeFormat.SharedSkillFile(flagged))),
                .. files.Select(file => new PlannedFile(file.Path, file.Bytes, RewrittenBytes(file.Bytes))),
            ];
            return new PlannedSkill(ClaudeFormat.SharedSkill, source, DefinitionStore.ManifestHash(files), planned);
        }
        catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
        {
            string reason = failure is DefinitionFormatException ? failure.Message : "A file cannot be read.";
            notices.Add(new ImportNotice(ImportNoticeKind.Problem, ClaudeFormat.SharedSkill, $"{ClaudeFormat.RulesFile}, rules/, templates/: {reason}"));
            return null;
        }
    }

    /// <summary>The folder's own skills (section 1), each converted to Saffron's <c>SKILL.md</c>; one that cannot be is a notice.</summary>
    private static async Task<List<PlannedSkill>> SkillsAsync(
        IYamlReader yaml, string source, bool shared, List<ImportNotice> notices, List<string> fingerprint, CancellationToken cancellationToken)
    {
        List<PlannedSkill> skills = [];
        foreach (string folder in Listed(Path.Combine(source, DefinitionStore.SkillsFolder), directories: true, MaxSkills, "skills"))
        {
            string name = Path.GetFileName(folder);
            string shown = $"{DefinitionStore.SkillsFolder}/{name}/{SkillParser.FileName}";
            try
            {
                if (shared && name == ClaudeFormat.SharedSkill)
                {
                    throw new DefinitionFormatException(null, $"The skill has the name Saffron gives the shared files, {ClaudeFormat.SharedSkill}.");
                }

                List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken).ConfigureAwait(false);
                SkillFile skillFile = files.FirstOrDefault(file => file.Path == SkillParser.FileName)
                    ?? throw new DefinitionFormatException(null, "The skill has no SKILL.md.");
                string text = DefinitionStore.Decode(skillFile.Bytes);
                bool flagged = files.Any(file => Conflicts(file.Bytes) > 0);
                string plain = ClaudeFormat.ConvertSkillFile(yaml, name, text, note: false);
                string rewritten = ClaudeFormat.ConvertSkillFile(yaml, name, text, flagged);
                SkillParser.Parse(yaml, name, plain);
                SkillParser.Parse(yaml, name, rewritten);
                fingerprint.AddRange(files.Select(file => $"skills/{name}/{file.Path}:{file.Hash}"));
                List<PlannedFile> planned =
                [
                    new PlannedFile(SkillParser.FileName, Encoding.UTF8.GetBytes(plain), Encoding.UTF8.GetBytes(rewritten)),
                    .. files.Where(file => file.Path != SkillParser.FileName).Select(file => new PlannedFile(file.Path, file.Bytes, RewrittenBytes(file.Bytes))),
                ];
                skills.Add(new PlannedSkill(name, folder, DefinitionStore.ManifestHash(files), planned));
            }
            catch (DefinitionFormatException problem)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, new DefinitionProblem(shown, problem.Line, problem.Message).ToString()));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, $"{shown}: The skill cannot be read."));
            }
        }

        return skills;
    }

    /// <summary>The <c>.md</c> files or the folders in <paramref name="folder"/>, in order; a link is skipped and never entered.</summary>
    private static List<string> Listed(string folder, bool directories, int max, string what)
    {
        if (!Directory.Exists(folder) || DefinitionStore.IsLink(folder))
        {
            return [];
        }

        List<string> entries = directories
            ? [.. Directory.EnumerateDirectories(folder).Where(entry => !DefinitionStore.IsLink(entry) && File.Exists(Path.Combine(entry, SkillParser.FileName)))]
            : [.. Directory.EnumerateFiles(folder, "*.md").Where(entry => !DefinitionStore.IsLink(entry))];
        if (entries.Count > max)
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, $"{what} has more than {max} entries.");
        }

        entries.Sort(StringComparer.Ordinal);
        return entries;
    }

    private static int SkillConflicts(PlannedSkill skill) => skill.Files.Sum(file => Conflicts(file.Plain));

    /// <summary>The conflicting lines of a file that is UTF-8 text; none in any other.</summary>
    private static int Conflicts(byte[] bytes) => Text(bytes) is string text ? ClaudeFormat.CountConflicts(text) : 0;

    private static byte[] RewrittenBytes(byte[] bytes)
    {
        if (Text(bytes) is not string text)
        {
            return bytes;
        }

        string rewritten = ClaudeFormat.RewriteRange(text);
        return rewritten == text ? bytes : Encoding.UTF8.GetBytes(rewritten);
    }

    private static string? Text(byte[] bytes)
    {
        try
        {
            return DefinitionStore.Decode(bytes);
        }
        catch (DefinitionFormatException)
        {
            return null;
        }
    }
}
