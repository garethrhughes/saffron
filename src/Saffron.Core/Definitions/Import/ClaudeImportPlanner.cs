using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Definitions.Import;

/// <summary>A file of a skill to write, as converted and with Saffron's rewrite (feature 0009, section 5).</summary>
internal sealed record PlannedFile(string Path, byte[] Plain, byte[] Rewritten);

internal sealed record PlannedAgent(string Name, string Source, string SourceHash, string Plain, string Rewritten);

internal sealed record PlannedSkill(string Name, string Source, string SourceHash, IReadOnlyList<PlannedFile> Files);

/// <summary>
/// What an import would write, before the target is looked at. <see cref="Fingerprint"/> hashes every source file read and,
/// for a folder of agents, the provider's models.
/// </summary>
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

    /// <summary>The most one held preview may carry, plain and rewritten together.</summary>
    public const long MaxHeldBytes = 32L * 1024 * 1024;

    /// <param name="openRegular">Whether a path is a regular file; a pipe or a device in the folder is then a problem, never opened (infosec 3c, L-2).</param>
    public static async Task<ImportPlan> PlanAsync(IYamlReader yaml, string folder, IReadOnlyCollection<string> models, CancellationToken cancellationToken, Func<string, string, FileOpening>? openRegular = null)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(root) || DefinitionStore.IsLink(root))
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, "The folder is gone, or is a link.");
        }

        if (IsSaffronFolder(root))
        {
            throw new ImportFolderException(ImportRefusal.AlreadySaffron, null);
        }

        string from = Path.GetFileName(root);
        string skillFile = Path.Combine(root, SkillParser.FileName);
        if (File.Exists(skillFile) || DefinitionStore.IsLink(skillFile))
        {
            // A folder with a SKILL.md in it is one skill, whatever else it holds (feature 0011).
            return await SingleSkillAsync(yaml, root, from, openRegular, cancellationToken).ConfigureAwait(false);
        }

        string source = root;
        if (!Directory.Exists(Path.Combine(root, DefinitionStore.AgentsFolder)))
        {
            // A project folder that holds the tool's own hidden folder: the one hidden folder with agents in it, whatever its name.
            // Saffron's own folders are never a source: their files are Saffron's format, where no tools: means none (infosec 3c, M-1).
            string[] hidden = [.. Directory.EnumerateDirectories(root, ".*")
                .Where(entry => !IsSaffronFolder(entry) && !DefinitionStore.IsLink(entry) && Directory.Exists(Path.Combine(entry, DefinitionStore.AgentsFolder)))];
            if (hidden.Length == 1)
            {
                source = hidden[0];
            }
        }

        List<ImportNotice> notices = [];
        List<string> fingerprint = [];
        int conflicts = 0;
        List<PlannedSkill> skills = [];

        PlannedSkill? shared = await SharedSkillAsync(source, notices, fingerprint, openRegular, cancellationToken).ConfigureAwait(false);
        if (shared is not null)
        {
            skills.Add(shared);
            conflicts += Flagged(shared.Name, SkillConflicts(shared), notices);
        }

        foreach (PlannedSkill skill in await SkillsAsync(yaml, source, shared is not null, notices, fingerprint, openRegular, cancellationToken).ConfigureAwait(false))
        {
            skills.Add(skill);
            conflicts += Flagged(skill.Name, SkillConflicts(skill), notices);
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
                byte[] bytes = await DefinitionStore.ReadFileAsync(file, DefinitionStore.MaxAgentBytes, cancellationToken, openRegular).ConfigureAwait(false);
                string hash = DefinitionStore.Hash(bytes);
                fingerprint.Add($"{shown}:{hash}");
                ConvertedAgent converted = ClaudeFormat.ConvertAgent(yaml, Path.GetFileName(file), DefinitionStore.Decode(bytes), shared is not null, models);
                agents.Add(new PlannedAgent(converted.Name, file, hash, converted.Plain, converted.Rewritten));
                notices.AddRange(converted.Notices);
                conflicts += Flagged(converted.Name, converted.ConflictLines, notices);
            }
            catch (DefinitionFormatException problem)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, new DefinitionProblem(shown, problem.Line, problem.Message).ToString()));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                notices.Add(new ImportNotice(ImportNoticeKind.Problem, name, $"{shown}: The file cannot be read."));
            }
        }

        // A preview is held for ten minutes; what one may hold is capped (infosec 3c, L-4).
        long held = agents.Sum(agent => (long)Encoding.UTF8.GetByteCount(agent.Plain) + Encoding.UTF8.GetByteCount(agent.Rewritten))
            + skills.Sum(skill => skill.Files.Sum(file => (long)file.Plain.Length + file.Rewritten.Length));
        if (held > MaxHeldBytes)
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, $"The agents and skills come to more than {MaxHeldBytes / (1024 * 1024)} MiB.");
        }

        // The provider's models decide what an agent's model: becomes (review 0001, 3c n-4): a change to them is a change to what is written.
        fingerprint.AddRange(models.Select(model => $"model:{model}"));
        fingerprint.Sort(StringComparer.Ordinal);
        return new ImportPlan(from, agents, skills, notices, conflicts, DefinitionStore.Hash(Encoding.UTF8.GetBytes(string.Join('\n', fingerprint))));
    }

    /// <summary>
    /// The plan cut to the one skill <paramref name="name"/>, for Import again (feature 0012, section 4): no agent, no other
    /// skill, only that skill's notices and conflicting lines; null when the plan has no skill of that name. The fingerprint
    /// stays the whole source's, so any change to the source since the preview still writes nothing.
    /// </summary>
    public static ImportPlan? OnlySkill(ImportPlan plan, string name)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Skills.FirstOrDefault(skill => skill.Name == name) is not PlannedSkill kept)
        {
            return null;
        }

        return plan with
        {
            Agents = [],
            Skills = [kept],
            Notices = [.. plan.Notices.Where(notice => notice.Name == name)],
            ConflictLines = SkillConflicts(kept),
        };
    }

    /// <summary>
    /// The picked folder as one skill (feature 0011): every file in it within 3a's limits, no link entered; its name is its
    /// <c>SKILL.md</c>'s <c>name:</c>, so a download named <c>caveman-main</c> is still <c>caveman</c>. A folder that cannot
    /// be one skill is refused with the reason, not listed as nothing to import.
    /// </summary>
    private static async Task<ImportPlan> SingleSkillAsync(IYamlReader yaml, string root, string from, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken)
    {
        List<SkillFile> files;
        List<string> leftOut = [];
        try
        {
            files = await DefinitionStore.ReadSkillFilesAsync(root, cancellationToken, openRegular, leftOut).ConfigureAwait(false);
        }
        catch (DefinitionFormatException problem)
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, problem.Message);
        }

        SkillFile main = files.Find(file => file.Path == SkillParser.FileName)
            ?? throw new ImportFolderException(ImportRefusal.FolderUnreadable, "The folder's SKILL.md cannot be read.");
        string name;
        string plain;
        string rewritten;
        bool flagged = files.Any(file => Conflicts(file.Bytes) > 0);
        try
        {
            string text = DefinitionStore.Decode(main.Bytes);
            name = FrontMatter.Parse(new LooseFrontMatterReader(yaml), text).RequiredText("name", 64);
            plain = ClaudeFormat.ConvertSkillFile(yaml, name, text, note: false);
            rewritten = ClaudeFormat.ConvertSkillFile(yaml, name, text, flagged);
            SkillParser.Parse(yaml, name, plain);
            SkillParser.Parse(yaml, name, rewritten);
        }
        catch (DefinitionFormatException problem)
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, new DefinitionProblem(SkillParser.FileName, problem.Line, problem.Message).ToString());
        }

        List<PlannedFile> planned =
        [
            new PlannedFile(SkillParser.FileName, Encoding.UTF8.GetBytes(plain), Encoding.UTF8.GetBytes(rewritten)),
            .. files.Where(file => file.Path != SkillParser.FileName).Select(file => new PlannedFile(file.Path, file.Bytes, RewrittenBytes(file.Bytes))),
        ];
        PlannedSkill skill = new(name, root, DefinitionStore.ManifestHash(files), planned);
        List<ImportNotice> notices = [];
        GitFolderLeftOut(name, leftOut, notices);
        int conflicts = Flagged(name, SkillConflicts(skill), notices);
        string fingerprint = DefinitionStore.Hash(Encoding.UTF8.GetBytes(string.Join('\n', files.Select(file => $"skill/{file.Path}:{file.Hash}").Order(StringComparer.Ordinal))));
        return new ImportPlan(from, [], [skill], notices, conflicts, fingerprint);
    }

    /// <summary>The shared files as the skill <c>engineering-rules</c> (section 3), or null when there are none or they cannot be read.</summary>
    private static async Task<PlannedSkill?> SharedSkillAsync(string source, List<ImportNotice> notices, List<string> fingerprint, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken)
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
            List<string> leftOut = [];
            if (File.Exists(rules))
            {
                byte[] bytes = await DefinitionStore.ReadFileAsync(rules, DefinitionStore.MaxSkillBytes, cancellationToken, openRegular).ConfigureAwait(false);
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

                foreach (SkillFile file in await DefinitionStore.ReadSkillFilesAsync(path, cancellationToken, openRegular, leftOut).ConfigureAwait(false))
                {
                    // In the skill the folder is one more level down (review 0001, 3c n-3): too deep there, the skill could not
                    // be loaded, and every later import would keep it as changed.
                    string inSkill = $"{folder}/{file.Path}";
                    if (inSkill.Count(character => character == '/') > DefinitionStore.MaxSkillDepth)
                    {
                        throw new DefinitionFormatException(null, $"The skill has folders more than {DefinitionStore.MaxSkillDepth} deep.");
                    }

                    files.Add(file with { Path = inSkill });
                }
            }

            if (files.Count + 1 > DefinitionStore.MaxSkillFiles)
            {
                throw new DefinitionFormatException(null, $"The skill has more than {DefinitionStore.MaxSkillFiles} files.");
            }

            if (files.SelectMany(file => DefinitionStore.FoldersOf(file.Path)).Distinct(StringComparer.Ordinal).Count() > DefinitionStore.MaxSkillFolders)
            {
                throw new DefinitionFormatException(null, $"The skill has more than {DefinitionStore.MaxSkillFolders} folders.");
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
            GitFolderLeftOut(ClaudeFormat.SharedSkill, leftOut, notices);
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
        IYamlReader yaml, string source, bool shared, List<ImportNotice> notices, List<string> fingerprint, Func<string, string, FileOpening>? openRegular, CancellationToken cancellationToken)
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

                List<string> leftOut = [];
                List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, openRegular, leftOut).ConfigureAwait(false);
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
                GitFolderLeftOut(name, leftOut, notices);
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

    /// <summary>A folder named as any channel's <c>.saffron</c> folder (<c>.saffron</c>, <c>.saffron-dev</c>).</summary>
    private static bool IsSaffronFolder(string folder) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { } name
        && (name == AppIdentity.ProjectFolderName || name.StartsWith(AppIdentity.ProjectFolderName + "-", StringComparison.Ordinal));

    /// <summary>The <c>.md</c> files or the folders in <paramref name="folder"/>, in order; a link is skipped and never entered.</summary>
    private static List<string> Listed(string folder, bool directories, int max, string what)
    {
        if (!Directory.Exists(folder) || DefinitionStore.IsLink(folder))
        {
            return [];
        }

        List<string> entries = directories
            ? [.. Directory.EnumerateDirectories(folder).Where(entry => !DefinitionStore.IsLink(entry) && File.Exists(Path.Combine(entry, SkillParser.FileName))).Take(max + 1)]
            : [.. Directory.EnumerateFiles(folder, "*.md").Where(entry => !DefinitionStore.IsLink(entry)).Take(max + 1)];
        if (entries.Count > max)
        {
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, $"{what} has more than {max} entries.");
        }

        entries.Sort(StringComparer.Ordinal);
        return entries;
    }

    /// <summary>
    /// Says that a skill's git folder was left out (infosec 3e, M-2): a <c>.git/config</c> can make any git run in the
    /// folder start a program, so a cloned skill comes in without it.
    /// </summary>
    private static void GitFolderLeftOut(string name, List<string> leftOut, List<ImportNotice> notices)
    {
        if (leftOut.Any(path => SkillFolderFiles.IsGitFolder(path[(path.LastIndexOf('/') + 1)..])))
        {
            notices.Add(new ImportNotice(ImportNoticeKind.GitFolderLeftOut, name));
        }
    }

    /// <summary>Names an agent or skill with conflicting lines, so the preview can list them (DQ-87); returns the count.</summary>
    private static int Flagged(string name, int lines, List<ImportNotice> notices)
    {
        if (lines > 0)
        {
            notices.Add(new ImportNotice(ImportNoticeKind.ConflictingLines, name, lines.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return lines;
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
