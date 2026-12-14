using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Diagnostics;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// The skills manager's actions on one skill (feature 0012, sections 4 to 8): what its page shows beyond its files (where it
/// came from, its code, whether it asks before its scripts run, the agents that could carry it), Export, Duplicate, adding it
/// to an agent, and Safety's switch. Every write goes through the save paths of 3d and 3e, with the parser and the lease.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string CopySuffix = "-copy";
    private const string ZipExtension = ".zip";
    private const string SkillsKey = "skills";
    private const string NameKey = "name";
    private const int MostNameLength = 64;

    /// <summary>What <see cref="ReadSkillAsync"/> adds for the skills manager: the origin, Safety and the Add chip.</summary>
    private async Task<SkillFolder> WithManagerAsync(ThreadSource place, SkillFolder page, string folder, IReadOnlyList<AgentListing> agents, CancellationToken cancellationToken)
    {
        ImportOriginRecord? origin = await OriginOfAsync(place, page.Ref, cancellationToken).ConfigureAwait(false);
        bool asks = true;
        List<string>? scripts = null;
        List<SkillFile>? files = null;
        try
        {
            files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
            scripts = [.. files.Where(file => SkillScripts.IsCode(file.Path, file.Bytes)).Select(file => Shown(file.Path))];
            if (files.Find(file => file.Path == SkillParser.FileName) is SkillFile main)
            {
                asks = SkillParser.Parse(yaml, page.Ref.Name, DefinitionStore.Decode(main.Bytes)).AsksBeforeScripts;
            }
        }
        catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
        {
            // A skill Saffron cannot load asks. When its files could not all be read, whether it has code is not known, and
            // Safety says so rather than "none" (review 0001, 3e step 2 m-3); the page says what its files are.
        }

        bool projectHasIt = ProjectHasSkill(place, page.Ref.Name);
        return page with
        {
            Origin = origin is null ? null : OriginShown(origin),
            AsksBeforeScripts = asks,
            Scripts = scripts is { Count: > 0 } ? scripts : null,
            ScriptsUnknown = files is null,
            CanCarry = CanCarry(page.Ref, agents, projectHasIt) is { Count: > 0 } offered ? offered : null,
            NoRead = CanCarry(page.Ref, agents, projectHasIt, readsSkills: false) is { Count: > 0 } noRead ? noRead : null,
        };
    }

    /// <summary>
    /// Whether the place's project has a skill of that name in its own folder, whether or not any agent carries it, or the
    /// project's folder of that name is a link (review 0001, 3e step 2 M-2): its agents would load that one, not the home one.
    /// </summary>
    private bool ProjectHasSkill(ThreadSource place, string name)
    {
        if (Roots(place).FirstOrDefault(root => root.Kind == DefinitionRootKind.Project) is not { } project)
        {
            return false;
        }

        string folder = ImportWriter.SkillTarget(project.Path, name);
        return Directory.Exists(folder) || DefinitionStore.IsLink(folder);
    }

    /// <summary>
    /// The place's agents that load, list Read (review 0001, 3a m-1) and could carry the skill but do not (section 7): a project's skill, the project's agents;
    /// a home skill, the home agents, and the project's when the project has no skill of that name (its own would win). With
    /// <paramref name="readsSkills"/> false, the agents left out of that list only for having no Read (DQ-118).
    /// </summary>
    private static List<string> CanCarry(DefinitionRef skill, IReadOnlyList<AgentListing> agents, bool projectHasIt, bool readsSkills = true)
    {
        if (skill.Origin == AgentOrigin.Saffron)
        {
            // A shipped skill is viewed and exported only (feature 0019, AC-8): the user adds it to an agent in its file.
            return [];
        }

        return [.. agents
            .Where(agent => agent.State == AgentListingState.Ready && agent.ReadsSkills == readsSkills && !(agent.Skills ?? []).Any(use => use.Name == skill.Name))

            // Saffron's own agents are read-only (feature 0016, section 9): none is offered a skill to carry.
            .Where(agent => agent.Root != DefinitionRootKind.Saffron)
            .Where(agent => skill.Origin == AgentOrigin.Project
                ? agent.Root == DefinitionRootKind.Project
                : agent.Root == DefinitionRootKind.Home || !projectHasIt)
            .Select(agent => agent.Name)];
    }

    public Task<SkillExportResult> ExportSkillAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        return Task.Run(
            async () =>
            {
                SkillExportResult result = await ExportCoreAsync(place, skill, file, cancellationToken).ConfigureAwait(false);
                SkillExported(logger, result.Exported);
                return result;
            },
            CancellationToken.None);
    }

    private async Task<SkillExportResult> ExportCoreAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        if (SkillFolderOf(place, skill) is not (string root, string folder))
        {
            return new SkillExportResult(false, null, "The skill is no longer there.");
        }

        string target = Path.GetFullPath(file);
        if (Path.GetExtension(target).Length == 0)
        {
            target += ZipExtension;

            // The chooser asked about the name as typed, not this one (infosec 3e step 2, L-4 (a)).
            if (File.Exists(target) || Directory.Exists(target) || DefinitionStore.IsLink(target))
            {
                return new SkillExportResult(false, null, $"There's already a {Shown(Path.GetFileName(target))} there. Choose it by its full name to replace it, or choose another name.");
            }
        }

        if (DefinitionStore.IsLink(target) || Directory.Exists(target) || Path.GetDirectoryName(target) is not string directory || !Directory.Exists(directory))
        {
            return new SkillExportResult(false, null, "Saffron doesn't write over a link or a folder. Choose another file.");
        }

        // Feature 0012, section 5 (infosec 3e step 2, L-4 (b)): a target whose folder is a link is refused.
        if (DefinitionStore.IsLink(directory))
        {
            return new SkillExportResult(false, null, "Saffron doesn't write into a folder that's a link. Choose another folder.");
        }

        List<SkillFile> files;
        try
        {
            // No command runs in the project while its skill is read (infosec 3e step 2, M-2), as for Duplicate; and the
            // skill as an agent is given it: no link, no reserved name, no git folder, each file opened inside its folder.
            using IDisposable? lease = await HoldProjectAsync(skill.Origin, root, cancellationToken).ConfigureAwait(false);

            // Looked at again once the project is held: a command may have swapped the folder for a link while Export waited
            // (infosec re-check of 3e step 2, M-1).
            if (DefinitionStore.HasLinkFrom(root, folder) || !Directory.Exists(folder))
            {
                return new SkillExportResult(false, null, "The skill is no longer there.");
            }

            files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
        }
        catch (DefinitionFormatException problem)
        {
            return new SkillExportResult(false, null, Shown(problem.Message));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new SkillExportResult(false, null, "The skill's files cannot be read.");
        }

        string temporary = Path.Combine(directory, $".{skill.Name}.{Guid.CreateVersion7(time.GetUtcNow()):N}.tmp");
        bool moved = false;
        try
        {
            await using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (SkillFile entry in files.OrderBy(entry => entry.Path, StringComparer.Ordinal))
                {
                    ZipArchiveEntry zipped = archive.CreateEntry($"{skill.Name}/{entry.Path}", CompressionLevel.Optimal);
                    await using Stream into = await zipped.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await into.WriteAsync(entry.Bytes, cancellationToken).ConfigureAwait(false);
                }
            }

            File.Move(temporary, target, overwrite: true);
            moved = true;
            return new SkillExportResult(true, Shown(PickedPath(target)), null);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new SkillExportResult(false, null, "The file could not be written.");
        }
        finally
        {
            // Whatever stopped the write, cancellation included (infosec 3e step 2, L-4 (c)).
            if (!moved)
            {
                DeleteTemporary(temporary);
            }
        }
    }

    private static void DeleteTemporary(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Left beside the target; it is named as Saffron's own and holds only the skill's files.
        }
    }

    public Task<DefinitionSaveResult> DuplicateSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        return Task.Run(
            async () =>
            {
                DefinitionSaveResult result = await DuplicateCoreAsync(place, skill, cancellationToken).ConfigureAwait(false);
                LogSave(result);
                return result;
            },
            CancellationToken.None);
    }

    private async Task<DefinitionSaveResult> DuplicateCoreAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        if (SkillFolderOf(place, skill) is not (string root, string folder))
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
        }

        // No command runs in the project from the name's check to the move (infosec 3e, M-1 (a)).
        using IDisposable? lease = await HoldProjectAsync(skill.Origin, root, cancellationToken).ConfigureAwait(false);
        if (!CanWrite(root) || DefinitionStore.HasLinkFrom(root, folder))
        {
            // The link looked for again once the project is held (infosec re-check of 3e step 2, M-1), as a save does.
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }

        string name = skill.Name + CopySuffix;
        for (int index = 2; Directory.Exists(ImportWriter.SkillTarget(root, name)) || DefinitionStore.IsLink(ImportWriter.SkillTarget(root, name)); index++)
        {
            name = $"{skill.Name}{CopySuffix}-{index}";
        }

        if (name.Length > MostNameLength)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, $"The copy's name, {name}, would be longer than {MostNameLength} characters. Rename the skill first.");
        }

        try
        {
            List<SkillFile> files = await DefinitionStore.ReadSkillFilesAsync(folder, cancellationToken, projects.RegularFileCheck).ConfigureAwait(false);
            SkillFile main = files.Find(file => file.Path == SkillParser.FileName) ?? throw new DefinitionFormatException("The skill's SKILL.md cannot be read.");
            if (FrontMatterLines.Set(DefinitionStore.Decode(main.Bytes), NameKey, name) is not string renamed)
            {
                return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The skill's name: line cannot be rewritten: its front matter isn't plain lines.");
            }

            SkillParser.Parse(yaml, name, renamed);
            byte[] bytes = Encoding.UTF8.GetBytes(renamed);
            await ImportWriter.WriteSkillAsync(
                root, name, [.. files.Select(file => (file.Path, file.Path == SkillParser.FileName ? bytes : file.Bytes))], replacing: null, cancellationToken).ConfigureAwait(false);
            return new DefinitionSaved(new DefinitionRef(DefinitionKind.Skill, name, skill.Origin), DefinitionStore.Hash(bytes));
        }
        catch (DefinitionFormatException problem)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, problem.Message, problem.Line);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        }
    }

    public Task<DefinitionSaveResult> AddSkillToAgentAsync(ThreadSource place, DefinitionRef skill, string agent, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return Task.Run(
            async () =>
            {
                IReadOnlyList<AgentListing> agents = await Definitions.ListAgentsAsync(Roots(place), cancellationToken).ConfigureAwait(false);
                List<string> offered = CanCarry(skill, agents, ProjectHasSkill(place, skill.Name));
                if (SkillFolderOf(place, skill) is null || !offered.Contains(agent) || agents.FirstOrDefault(listing => listing.Name == agent) is not AgentListing listing)
                {
                    return (DefinitionSaveResult)new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "That agent can't carry this skill here.");
                }

                DefinitionRef target = new(DefinitionKind.Agent, agent, OriginOf(listing.Root));
                if (await ReadDefinitionAsync(place, target, cancellationToken).ConfigureAwait(false) is not DefinitionDocument document)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
                }

                if (FrontMatterLines.AddToList(document.Text, SkillsKey, skill.Name) is not string text)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The agent's skills: line isn't a plain list, so Saffron leaves it to you. Add the skill in its file.");
                }

                // The agent save path: the parser, the version and the lease (feature 0010, AC-4).
                return await SaveDefinitionAsync(place, target, text, document.Version, cancellationToken).ConfigureAwait(false);
            },
            CancellationToken.None);
    }

    public Task<DefinitionSaveResult> SetSkillScriptsAskAsync(ThreadSource place, DefinitionRef skill, bool ask, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(skill);
        return Task.Run(
            async () =>
            {
                if (await ReadSkillFileAsync(place, skill, SkillParser.FileName, cancellationToken).ConfigureAwait(false) is not DefinitionDocument document)
                {
                    return (DefinitionSaveResult)new DefinitionNotSaved(DefinitionSaveRefusal.Gone);
                }

                if (FrontMatterLines.Set(document.Text, SkillParser.ScriptsKey, ask ? SkillParser.ScriptsAsk : SkillParser.ScriptsRun) is not string text)
                {
                    return new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The skill's front matter isn't plain lines, so Saffron leaves it to you. Set scripts: in its SKILL.md.");
                }

                DefinitionSaveResult result = await SaveSkillFileCoreAsync(place, skill, SkillParser.FileName, text, document.Version, cancellationToken).ConfigureAwait(false);
                LogSave(result);
                return result;
            },
            CancellationToken.None);
    }

    /// <summary>
    /// The run folder's copies of the thread agent's skills that ask before their scripts run (section 8): a command that
    /// names one asks. The copies are under the data folder, which commands do not see today, so this holds for when they do.
    /// </summary>
    private IReadOnlyList<string>? AskFolders(ThreadEntry entry) =>
        entry.Agent is ThreadAgent agent && agent.Skills.Any(skill => skill.AsksBeforeScripts)
            ? [.. agent.Skills.Where(skill => skill.AsksBeforeScripts).Select(skill => Path.Combine(paths.RunDirectory(entry.Id), RunSkillsFolder, skill.Name))]
            : null;

    private void LogSave(DefinitionSaveResult result)
    {
        if (result is DefinitionNotSaved refused)
        {
            DefinitionRefused(logger, refused.Reason);
        }
        else
        {
            DefinitionSavedLog(logger, DefinitionKind.Skill);
        }
    }

    [LoggerMessage(EventId = 1111, Level = LogLevel.Information, Message = "A skill was exported: {Exported}")]
    private static partial void SkillExported(ILogger logger, bool exported);
}
