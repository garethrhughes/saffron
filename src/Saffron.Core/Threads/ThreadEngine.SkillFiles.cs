using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;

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
        return Task.Run(
            async () =>
            {
                if (ImportRoot(place) is not (string root, ImportTarget target, _) || !ImportWriter.IsWritable(root))
                {
                    return (DefinitionSaveResult)new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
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
                    await ImportWriter.WriteSkillAsync(root, name, [(SkillParser.FileName, bytes)], replacing: null, cancellationToken).ConfigureAwait(false);
                    DefinitionSavedLog(logger, DefinitionKind.Skill);
                    return new DefinitionSaved(new DefinitionRef(DefinitionKind.Skill, name, target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject), DefinitionStore.Hash(bytes));
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }
            },
            CancellationToken.None);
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
                    List<SkillFileRow> files = await SkillFolderFiles.ListAsync(folder, projects.RegularFileCheck, cancellationToken).ConfigureAwait(false);
                    DefinitionRootKind root = skill.Origin == AgentOrigin.Project ? DefinitionRootKind.Project : DefinitionRootKind.Home;
                    IReadOnlyList<AgentListing> agents = await Definitions.ListAgentsAsync(Roots(place), cancellationToken).ConfigureAwait(false);
                    List<string> carriedBy = [.. agents
                        .Where(agent => agent.State == AgentListingState.Ready && (agent.Skills ?? []).Contains(new SkillUse(skill.Name, root)))
                        .Select(agent => agent.Name)];
                    return new SkillFolder(skill, ShownFolder(skill), files, carriedBy);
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
                if (SkillFileOf(place, skill, file) is not (string root, string full) || DefinitionStore.HasLinkFrom(root, full) || !File.Exists(full))
                {
                    return null;
                }

                try
                {
                    byte[] bytes = await DefinitionStore.ReadFileAsync(full, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
                    if (SkillFolderFiles.Text(bytes) is not string text)
                    {
                        return null;
                    }

                    DefinitionFormatException? refused = file == SkillParser.FileName ? RefusalOf(skill, text) : null;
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

        if (file == SkillParser.FileName && RefusalOf(skill, text) is DefinitionFormatException problem)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, problem.Message, problem.Line);
        }

        if (!ImportWriter.IsWritable(root) || DefinitionStore.HasLinkFrom(root, full))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        if (!File.Exists(full))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        string temporary = Path.Combine(Path.GetDirectoryName(full)!, $".save-{Guid.NewGuid():N}");
        try
        {
            byte[] current = await DefinitionStore.ReadFileAsync(full, DefinitionStore.MaxAgentBytes, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
            if (DefinitionStore.Hash(current) != version)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);
            }

            // The skill's whole budget, so a save never leaves a skill an agent cannot be given (infosec 3d, L-5).
            List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
            long total = files.Sum(entry => (long)entry.Bytes.Length) - current.Length + bytes.Length;
            if (total > DefinitionStore.MaxSkillBytes)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"The skill would be larger than {DefinitionStore.MaxSkillBytes / (1024 * 1024)} MiB.");
            }

            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, full, overwrite: true);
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
        finally
        {
            // A failed save leaves nothing in the skill, which an agent would otherwise be given (infosec 3d, L-1).
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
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

        if (!ImportWriter.IsWritable(root))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        string temporary = string.Empty;
        try
        {
            List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
            if (files.Count + 1 > DefinitionStore.MaxSkillFiles)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"A skill has at most {DefinitionStore.MaxSkillFiles} files.");
            }

            // Each folder on the way is made one at a time, and none may be a link (feature 0007, section 1.4).
            string current = folder;
            string[] parts = file.Split('/');
            foreach (string part in parts[..^1])
            {
                current = Path.Combine(current, part);
                if (DefinitionStore.IsLink(current) || File.Exists(current))
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
                }

                Directory.CreateDirectory(current);
            }

            if (DefinitionStore.HasLinkFrom(root, full))
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
            }

            if (File.Exists(full) || Directory.Exists(full) || DefinitionStore.IsLink(full))
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);
            }

            temporary = Path.Combine(current, $".save-{Guid.NewGuid():N}");
            await File.WriteAllBytesAsync(temporary, [], cancellationToken).ConfigureAwait(false);

            // Never over a file that appeared since it was looked at (infosec 3c, L-3).
            File.Move(temporary, full, overwrite: false);
            return new DefinitionSaved(skill, DefinitionStore.Hash([]));
        }
        catch (DefinitionFormatException refused)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, refused.Message);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new DefinitionNotSaved(File.Exists(full) ? DefinitionSaveRefusal.NameTaken : DefinitionSaveRefusal.Unwritable);
        }
        finally
        {
            if (temporary.Length > 0 && File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>The root and the folder of a skill in a place, when it is there and no link is on its way; null otherwise.</summary>
    private (string Root, string Folder)? SkillFolderOf(ThreadSource place, DefinitionRef skill)
    {
        if (skill.Kind != DefinitionKind.Skill || !FrontMatter.NamePattern().IsMatch(skill.Name))
        {
            return null;
        }

        DefinitionRootKind kind = skill.Origin == AgentOrigin.Project ? DefinitionRootKind.Project : DefinitionRootKind.Home;
        if (Roots(place).FirstOrDefault(root => root.Kind == kind) is not { } found)
        {
            return null;
        }

        string folder = ImportWriter.SkillTarget(found.Path, skill.Name);
        return Directory.Exists(folder) && !DefinitionStore.HasLinkFrom(found.Path, folder) ? (found.Path, folder) : null;
    }

    /// <summary>The root and the full path of a skill's file, when the path stays inside the skill's folder; null otherwise.</summary>
    private (string Root, string File)? SkillFileOf(ThreadSource place, DefinitionRef skill, string file) =>
        SkillFolderOf(place, skill) is (string root, string folder) && SkillFolderFiles.Resolve(folder, file) is string full ? (root, full) : null;

    /// <summary>The skill's folder as the header shows it: <c>.saffron/skills/caveman/</c>, or <c>~/.saffron/...</c>.</summary>
    private static string ShownFolder(DefinitionRef skill)
    {
        string root = skill.Origin == AgentOrigin.Project ? AppIdentity.ProjectFolderName : "~/" + AppIdentity.GlobalFolderName;
        return $"{root}/{DefinitionStore.SkillsFolder}/{skill.Name}/";
    }
}
