using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Threads;

/// <summary>
/// A skill's files (feature 0011): listed with their subfolders, each text file opened and saved into its own file inside
/// the skill's folder only, never through a link, never over a change made on disk, and within the skill's limits
/// (feature 0007, section 1.4); a file added; a new skill from a template.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string NewSkillName = "new-skill";

    private const string NewSkillTemplate = """
        ---
        name: NAME
        description: When agents should reach for this skill, in one line.
        ---

        The skill's instructions, in Markdown. The files beside this one, in this folder and its subfolders, are part of the skill.
        """;

    private const string NotInTheSkill = "That isn't a file inside the skill's folder that Saffron writes: a name with a hidden character, a reserved name, or a path that leaves the folder.";

    public Task<DefinitionSaveResult> NewSkillAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        return CountRefusalAsync(Task.Run(
            async () =>
            {
                if (ImportRoot(place) is not (string root, ImportTarget target, _))
                {
                    return (DefinitionSaveResult)new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }

                using IDisposable? lease = await HoldProjectAsync(target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject, root, cancellationToken).ConfigureAwait(false);
                if (!CanWrite(root))
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }

                string name = NewSkillName;
                for (int index = 2; Directory.Exists(ImportWriter.SkillTarget(root, name)) || DefinitionStore.IsLink(ImportWriter.SkillTarget(root, name)); index++)
                {
                    name = $"{NewSkillName}-{index}";
                }

                byte[] bytes = Encoding.UTF8.GetBytes(NewSkillTemplate.Replace("name: NAME", "name: " + name, StringComparison.Ordinal) + "\n");
                try
                {
                    Directory.CreateDirectory(root);
                    await ImportWriter.WriteSkillAsync(root, name, [(SkillParser.FileName, bytes)], replacing: null, projects.RegularFileOpener, cancellationToken).ConfigureAwait(false);
                    DefinitionSavedLog(logger, DefinitionKind.Skill);
                    return new DefinitionSaved(new DefinitionRef(DefinitionKind.Skill, name, target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject), DefinitionStore.Hash(bytes));
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }
            },
            CancellationToken.None));
    }

    public Task<SkillFolder?> ReadSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        return Task.Run(
            async () =>
            {
                if (SkillFolderOf(place, skill) is not (_, string folder))
                {
                    return null;
                }

                try
                {
                    List<SkillFileRow> files = await SkillFolderFiles.ListAsync(folder, projects.RegularFileOpener, cancellationToken).ConfigureAwait(false);
                    DefinitionRootKind root = KindOf(skill.Origin);
                    IReadOnlyList<AgentListing> agents = await Definitions.ListAgentsAsync(Roots(place), cancellationToken).ConfigureAwait(false);
                    List<string> carriedBy = [.. agents
                        .Where(agent => agent.State == AgentListingState.Ready && (agent.Skills ?? []).Contains(new SkillUse(skill.Name, root)))
                        .Select(agent => agent.Name)];
                    return await WithManagerAsync(place, new SkillFolder(skill, ShownFolder(skill), files, carriedBy), folder, agents, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            },
            CancellationToken.None);
    }

    public Task<DefinitionDocument?> ReadSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(file);
        return Task.Run(
            async () =>
            {
                if (SkillFolderOf(place, skill) is not (string root, string folder) || SkillFolderFiles.Resolve(folder, file) is not string full
                    || DefinitionStore.HasLinkFrom(root, full) || !File.Exists(full) || FolderPaths.Resolved(folder) is not string real)
                {
                    return null;
                }

                try
                {
                    // Read where the skill's folder was when it was checked: a folder swapped for a link since shows nothing (infosec 3e, M-1).
                    byte[] bytes = await DefinitionStore.ReadFileAsync(full, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileOpener, inside: real).ConfigureAwait(false);
                    if (SkillFolderFiles.Text(bytes) is not string text)
                    {
                        return null;
                    }

                    DefinitionFormatException? refused = SkillFolderFiles.IsSkillFile(folder, full) ? RefusalOf(skill, text) : null;
                    return new DefinitionDocument(skill, ShownFolder(skill) + file, text, DefinitionStore.Hash(bytes), ProblemOf(skill, refused), file, refused?.Line);
                }
                catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            },
            CancellationToken.None);
    }

    public Task<DefinitionSaveResult> SaveSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, string text, string version, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(text);
        return Task.Run(
            async () =>
            {
                DefinitionSaveResult result = await SaveSkillFileCoreAsync(place, skill, file, text, version, cancellationToken).ConfigureAwait(false);
                if (result is DefinitionNotSaved refused)
                {
                    DefinitionRefused(logger, refused.Reason);
                }
                else
                {
                    DefinitionSavedLog(logger, DefinitionKind.Skill);
                }

                return result;
            },
            CancellationToken.None);
    }

    public Task<DefinitionSaveResult> AddSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(file);
        return Task.Run(
            async () =>
            {
                DefinitionSaveResult result = await AddSkillFileCoreAsync(place, skill, file, cancellationToken).ConfigureAwait(false);
                if (result is DefinitionNotSaved refused)
                {
                    DefinitionRefused(logger, refused.Reason);
                }
                else
                {
                    DefinitionSavedLog(logger, DefinitionKind.Skill);
                }

                return result;
            },
            CancellationToken.None);
    }

    /// <summary>The one save of a skill's file, <c>SKILL.md</c> included (SaveDefinitionAsync's skill path comes here too).</summary>
    private async Task<DefinitionSaveResult> SaveSkillFileCoreAsync(ThreadSource place, DefinitionRef skill, string file, string text, string version, CancellationToken cancellationToken)
    {
        if (SkillFolderOf(place, skill) is not (string root, string folder))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        if (SkillFolderFiles.Resolve(folder, file) is not string full)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, NotInTheSkill);
        }

        byte[] bytes;
        try
        {
            // Strict: a lone surrogate is refused, so the bytes written are exactly the text checked (infosec 3d, I-4).
            bytes = StrictUtf8.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The text has a character that cannot be saved as UTF-8.");
        }

        if (bytes.Length > DefinitionStore.MaxAgentBytes)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"The file is larger than {DefinitionStore.MaxAgentBytes / 1024} KiB.");
        }

        // By full path, as the file system compares names: skill.md on Windows is SKILL.md, and is parsed as it (infosec 3e, info).
        if (SkillFolderFiles.IsSkillFile(folder, full) && RefusalOf(skill, text) is DefinitionFormatException problem)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, problem.Message, problem.Line);
        }

        // No command runs in the project from the link check to the move (infosec 3e, M-1 (a)).
        using IDisposable? lease = await HoldProjectAsync(skill.Origin, root, cancellationToken).ConfigureAwait(false);
        if (!CanWrite(root) || DefinitionStore.HasLinkFrom(root, full) || FolderPaths.Resolved(folder) is not string real)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        if (!File.Exists(full))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        try
        {
            byte[] current = await DefinitionStore.ReadFileAsync(full, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileOpener, inside: real).ConfigureAwait(false);
            if (DefinitionStore.Hash(current) != version)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);
            }

            // The skill's whole budget, so a save never leaves a skill an agent cannot be given (infosec 3d, L-5).
            List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileOpener).ConfigureAwait(false);
            long total = files.Sum(entry => (long)entry.Bytes.Length) - current.Length + bytes.Length;
            if (total > DefinitionStore.MaxSkillBytes)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"The skill would be larger than {DefinitionStore.MaxSkillBytes / (1024 * 1024)} MiB.");
            }

            // Written where the folder really was when it was checked, with the file's own mode (infosec 3e, M-1 (b) and L-2).
            await SkillFileWriter.ReplaceAsync(real, Path.Combine(real, Path.GetRelativePath(folder, full)), bytes, logger, cancellationToken).ConfigureAwait(false);
            return new DefinitionSaved(skill, DefinitionStore.Hash(bytes));
        }
        catch (DefinitionFormatException refused)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, refused.Message, refused.Line);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }
    }

    private async Task<DefinitionSaveResult> AddSkillFileCoreAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        if (SkillFolderOf(place, skill) is not (string root, string folder))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        if (SkillFolderFiles.Resolve(folder, file) is not string full)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, NotInTheSkill);
        }

        // No command runs in the project from the link check to the move (infosec 3e, M-1 (a)).
        using IDisposable? lease = await HoldProjectAsync(skill.Origin, root, cancellationToken).ConfigureAwait(false);
        if (!CanWrite(root) || DefinitionStore.HasLinkFrom(root, folder) || FolderPaths.Resolved(folder) is not string real)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        try
        {
            List<string> folders = [];
            List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileOpener, folders: folders).ConfigureAwait(false);
            if (files.Count + 1 > DefinitionStore.MaxSkillFiles)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"A skill has at most {DefinitionStore.MaxSkillFiles} files.");
            }

            if (File.Exists(full) || Directory.Exists(full) || DefinitionStore.IsLink(full))
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);
            }

            if (FileOnTheWay(folder, file) is string onTheWay)
            {
                // DQ-140, as the designer answered it (review 0001, 3e n7).
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"{onTheWay} is a file, not a folder.");
            }

            if (folders.Union(DefinitionStore.FoldersOf(file), StringComparer.Ordinal).Count() > DefinitionStore.MaxSkillFolders)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"A skill has at most {DefinitionStore.MaxSkillFolders} folders.");
            }

            // Each folder on the way is made one at a time, none a link, and taken away again if the add is refused; the file
            // is written where the folder really was when it was checked (feature 0007, section 1.4; infosec 3e, M-1 (b)).
            await SkillFileWriter.AddEmptyAsync(real, file, logger, cancellationToken).ConfigureAwait(false);
            return new DefinitionSaved(skill, DefinitionStore.Hash([]));
        }
        catch (DefinitionFormatException refused)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, refused.Message);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new DefinitionNotSaved(failure is not OutsideFolderException && File.Exists(full) ? DefinitionSaveRefusal.NameTaken : DefinitionSaveRefusal.Unwritable);
        }
    }

    /// <summary>
    /// The first folder on the way to <paramref name="relative"/> (a path <see cref="SkillFolderFiles.Resolve"/> took) that is
    /// a regular file, as typed; null when there is none. A link on the way is left to the link check.
    /// </summary>
    private static string? FileOnTheWay(string folder, string relative)
    {
        string[] parts = relative.Split('/');
        for (int count = 1; count < parts.Length; count++)
        {
            string prefix = string.Join('/', parts, 0, count);
            string candidate = Path.Combine(folder, prefix.Replace('/', Path.DirectorySeparatorChar));
            if (!DefinitionStore.IsLink(candidate) && File.Exists(candidate))
            {
                return prefix;
            }
        }

        return null;
    }

    /// <summary>
    /// The project's folder held as a running command holds it, for a project's own agent or skill (infosec 3e, M-1 (a)): a
    /// project's <c>.saffron/</c> is inside a My-checkout thread's working folder, which its commands can write. Nothing is
    /// held for every project's (<c>~/.saffron/</c>), which no command can write.
    /// </summary>
    private async Task<IDisposable?> HoldProjectAsync(AgentOrigin origin, string root, CancellationToken cancellationToken) =>
        origin == AgentOrigin.Project ? await commands.HoldFolderAsync(root, cancellationToken).ConfigureAwait(false) : null;

    /// <summary>The root and the folder of a skill in a place, when it is there and no link is on its way; null otherwise.</summary>
    private (string Root, string Folder)? SkillFolderOf(ThreadSource place, DefinitionRef skill)
    {
        if (skill.Kind != DefinitionKind.Skill || !FrontMatter.NamePattern().IsMatch(skill.Name))
        {
            return null;
        }

        if (skill.Origin is not (AgentOrigin.Project or AgentOrigin.EveryProject or AgentOrigin.Saffron))
        {
            return null;
        }

        DefinitionRootKind kind = KindOf(skill.Origin);
        if (Roots(place).FirstOrDefault(root => root.Kind == kind) is not { } found)
        {
            return null;
        }

        string folder = ImportWriter.SkillTarget(found.Path, skill.Name);
        return Directory.Exists(folder) && !DefinitionStore.HasLinkFrom(found.Path, folder) ? (found.Path, folder) : null;
    }

    /// <summary>The skill's folder as the header shows it: <c>.saffron/skills/caveman/</c>, <c>~/.saffron/...</c>, or <c>Saffron/...</c> for a shipped one.</summary>
    private static string ShownFolder(DefinitionRef skill)
    {
        string root = skill.Origin switch
        {
            AgentOrigin.Project => AppIdentity.ProjectFolderName,
            AgentOrigin.Saffron => DefinitionStore.SaffronRootName,
            _ => "~/" + AppIdentity.GlobalFolderName,
        };
        return $"{root}/{DefinitionStore.SkillsFolder}/{skill.Name}/";
    }
}
