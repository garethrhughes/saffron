using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// Import from a folder (feature 0009): a preview that reads and writes nothing, held for ten minutes, then the import,
/// which reads the folder again and writes only what the preview showed.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string OriginAgent = "agent";
    private const string OriginSkill = "skill";

    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, HeldImport> _imports = new(StringComparer.Ordinal);

    public Task<ImportPreviewResult> PreviewImportAsync(ThreadSource into, string folder, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(into);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return Task.Run(() => PreviewFromAsync(into, folder, source: null, cancellationToken), CancellationToken.None);
    }

    /// <summary>
    /// The preview of <paramref name="folder"/>, a picked folder or (with <paramref name="source"/>) a package's or a clone's
    /// folder in Saffron's own data folder, which the held preview then owns.
    /// </summary>
    private async Task<ImportPreviewResult> PreviewFromAsync(ThreadSource into, string folder, ImportSourceNote? source, CancellationToken cancellationToken)
    {
        Planned planned;
        try
        {
            planned = WithSource(await PlanImportAsync(into, folder, source?.OnlySkill, cancellationToken).ConfigureAwait(false), source);
        }
        catch (ImportFolderException refused)
        {
            DropScratch(source);
            // A detail can carry a file's name or a name: from the folder: drawn by the shared rule (infosec 3e, L-3).
            return new ImportRefused(refused.Reason, refused.Detail is null ? null : Shown(refused.Detail));
        }

        if (planned.Plan.Agents.Count == 0 && planned.Plan.Skills.Count == 0)
        {
            DropScratch(source);
            // The folder the person picked, as their path, the home folder as ~ (DQ-106).
            return new ImportRefused(ImportRefusal.NothingToImport, Shown(source?.ShownFrom ?? PickedPath(folder)));
        }

        DateTimeOffset now = time.GetUtcNow();
        foreach ((string id, HeldImport held) in _imports)
        {
            if (now - held.At > PreviewLifetime && _imports.TryRemove(id, out _))
            {
                DropScratch(held.Source);
            }
        }

        // One held preview per place (infosec 3c, L-4): a new preview drops the one before it.
        foreach ((string id, HeldImport held) in _imports)
        {
            if (held.Into == into && _imports.TryRemove(id, out _))
            {
                DropScratch(held.Source);
            }
        }

        string previewId = Guid.CreateVersion7(now).ToString("N");
        _imports[previewId] = new HeldImport(into, folder, planned, now, source);
        List<string> agents = [.. planned.Writes(skill: false)];
        List<string> skills = [.. planned.Writes(skill: true)];
        ImportPreviewed(logger, agents.Count, skills.Count, planned.Notices.Count, planned.Plan.ConflictLines);
        return (ImportPreviewResult)new ImportPreview(
            previewId, Shown(planned.Plan.From), planned.Target, planned.ProjectName, [.. agents.Select(Shown)], [.. skills.Select(Shown)],
            [.. planned.Notices.Select(notice => notice with { Name = Shown(notice.Name), Detail = notice.Detail is null ? null : Shown(notice.Detail) })],
            planned.Plan.ConflictLines, skills.Contains(ClaudeFormat.SharedSkill, StringComparer.Ordinal) ? ClaudeFormat.SharedSkill : null);
    }

    public Task<ImportResult> ImportAsync(string previewId, bool rewrite, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentException.ThrowIfNullOrWhiteSpace(previewId);
        return Task.Run(
            async () =>
            {
                if (!_imports.TryRemove(previewId, out HeldImport? held))
                {
                    return new ImportFailed(ImportRefusal.PreviewExpired);
                }

                try
                {
                    return await ImportHeldAsync(held, rewrite, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    DropScratch(held.Source);
                }
            },
            CancellationToken.None);
    }

    public Task DiscardImportAsync(string previewId, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentException.ThrowIfNullOrWhiteSpace(previewId);
        if (_imports.TryRemove(previewId, out HeldImport? held))
        {
            // A package's or a clone's folder in Saffron's data folder goes with its preview (review 0001, 3c m-1).
            DropScratch(held.Source);
        }

        return Task.CompletedTask;
    }

    private async Task<ImportResult> ImportHeldAsync(HeldImport held, bool rewrite, CancellationToken cancellationToken)
    {
        if (time.GetUtcNow() - held.At > PreviewLifetime)
        {
            return new ImportFailed(ImportRefusal.PreviewExpired);
        }

        // No command runs in the project from the target's checks to its writes (infosec 3e, M-1 (a)).
        using IDisposable? lease = await HoldProjectAsync(
            held.Planned.Target == ImportTarget.Project ? AgentOrigin.Project : AgentOrigin.EveryProject, held.Planned.Root, cancellationToken).ConfigureAwait(false);
        Planned again;
        try
        {
            again = WithSource(await PlanImportAsync(held.Into, held.Folder, held.Source?.OnlySkill, cancellationToken).ConfigureAwait(false), held.Source);
        }
        catch (ImportFolderException refused)
        {
            return new ImportFailed(refused.Reason, refused.Detail is null ? null : Shown(refused.Detail));
        }

        // The folder, or what the target holds, changed since the preview: nothing is written that the user did not see.
        if (again.Plan.Fingerprint != held.Planned.Plan.Fingerprint || !again.Actions.SequenceEqual(held.Planned.Actions)
            || again.Root != held.Planned.Root)
        {
            return new ImportFailed(ImportRefusal.SourceChanged);
        }

        return await WriteImportAsync(again, rewrite, held.Source, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Plans the import and decides, for each planned agent and skill, what the writer does with the target's file. With
    /// <paramref name="onlySkill"/> (Import again, feature 0012 section 4) the source is planned as it was first imported and
    /// cut to that one skill, so the shared skill, whose source is the whole folder, comes again without the folder's agents.
    /// </summary>
    private async Task<Planned> PlanImportAsync(ThreadSource into, string folder, string? onlySkill, CancellationToken cancellationToken)
    {
        (string root, ImportTarget target, string? projectName) = ImportRoot(into)
            ?? throw new ImportFolderException(ImportRefusal.TargetUnwritable, null);
        if (!CanWrite(root))
        {
            throw new ImportFolderException(ImportRefusal.TargetUnwritable, null);
        }

        IReadOnlyList<string> models = [.. (await provider.ModelsAsync(cancellationToken).ConfigureAwait(false)).Select(model => model.Alias)];
        ImportPlan plan;
        try
        {
            plan = await ClaudeImportPlanner.PlanAsync(yaml, folder, models, cancellationToken, projects.RegularFileOpener).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed (infosec 3c, L-1): the reason, never the exception's message, which holds the path.
            throw new ImportFolderException(ImportRefusal.FolderUnreadable, null);
        }

        // A source with nothing in it at all is still said as nothing to import.
        if (onlySkill is not null && (plan.Agents.Count != 0 || plan.Skills.Count != 0))
        {
            plan = ClaudeImportPlanner.OnlySkill(plan, onlySkill)
                ?? throw new ImportFolderException(ImportRefusal.FolderUnreadable, $"The source no longer holds the skill {onlySkill}.");
        }

        Dictionary<string, string> written = (await store.ReadImportOriginsAsync(root + Path.DirectorySeparatorChar, cancellationToken).ConfigureAwait(false))
            .ToDictionary(origin => origin.Target, origin => origin.WrittenHash, StringComparer.Ordinal);
        List<(string Name, bool Skill, ImportAction Action)> actions = [];
        List<ImportNotice> notices = [.. plan.Notices];
        foreach (PlannedSkill skill in plan.Skills)
        {
            ImportAction action = await ImportWriter.DecideAsync(ImportWriter.SkillTarget(root, skill.Name), skill: true, written, projects.RegularFileOpener, cancellationToken).ConfigureAwait(false);
            actions.Add((skill.Name, true, action));
        }

        foreach (PlannedAgent agent in plan.Agents)
        {
            ImportAction action = await ImportWriter.DecideAsync(ImportWriter.AgentTarget(root, agent.Name), skill: false, written, projects.RegularFileOpener, cancellationToken).ConfigureAwait(false);
            actions.Add((agent.Name, false, action));
        }

        foreach ((string name, _, ImportAction action) in actions)
        {
            if (action is ImportAction.KeepChanged or ImportAction.KeepNotImported)
            {
                notices.Add(new ImportNotice(action == ImportAction.KeepChanged ? ImportNoticeKind.KeptChanged : ImportNoticeKind.KeptNotImported, name));
            }
        }

        return new Planned(plan, root, target, projectName, actions, notices);
    }

    private async Task<ImportResult> WriteImportAsync(Planned planned, bool rewrite, ImportSourceNote? source, CancellationToken cancellationToken)
    {
        string root = planned.Root;
        List<WriteOp> ops = [];
        List<string> agents = [];
        List<string> skills = [];
        DateTimeOffset now = time.GetUtcNow();
        try
        {
            Directory.CreateDirectory(root);
            ImportWriter.SweepLeftovers(root);
            IReadOnlyList<ImportOriginRecord> origins = await store.ReadImportOriginsAsync(root + Path.DirectorySeparatorChar, cancellationToken).ConfigureAwait(false);
            Dictionary<string, string> writtenHashes = origins.ToDictionary(origin => origin.Target, origin => origin.WrittenHash, StringComparer.Ordinal);
            foreach (ImportOriginRecord origin in origins)
            {
                if (!File.Exists(origin.Target) && !Directory.Exists(origin.Target))
                {
                    ops.Add(new ForgetImportOrigin(origin.Target));
                }
            }

            foreach (PlannedSkill skill in planned.Plan.Skills)
            {
                if (!planned.WillWrite(skill.Name, skill: true))
                {
                    continue;
                }

                string? replacing = planned.IsUpdate(skill.Name, skill: true) ? writtenHashes.GetValueOrDefault(ImportWriter.SkillTarget(root, skill.Name)) : null;
                string hash = await ImportWriter.WriteSkillAsync(
                    root, skill.Name, [.. skill.Files.Select(file => (file.Path, rewrite ? file.Rewritten : file.Plain))], replacing, projects.RegularFileOpener, cancellationToken, logger).ConfigureAwait(false);
                ops.Add(new SetImportOrigin(source is null
                    ? new ImportOriginRecord(ImportWriter.SkillTarget(root, skill.Name), OriginSkill, skill.Source, skill.SourceHash, hash, rewrite, now)
                    : new ImportOriginRecord(
                        ImportWriter.SkillTarget(root, skill.Name), OriginSkill, source.Recorded, skill.SourceHash, hash, rewrite, now, source.Kind, source.Commit, source.Folder)));
                skills.Add(skill.Name);
            }

            foreach (PlannedAgent agent in planned.Plan.Agents)
            {
                if (!planned.WillWrite(agent.Name, skill: false))
                {
                    continue;
                }

                string hash = ImportWriter.WriteAgent(root, agent.Name, System.Text.Encoding.UTF8.GetBytes(rewrite ? agent.Rewritten : agent.Plain), replace: planned.IsUpdate(agent.Name, skill: false));
                ops.Add(new SetImportOrigin(new ImportOriginRecord(ImportWriter.AgentTarget(root, agent.Name), OriginAgent, agent.Source, agent.SourceHash, hash, rewrite, now)));
                agents.Add(agent.Name);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // What was written keeps its origin, so a later import can update it.
            await store.WriteAsync(new WriteCommand(ops, Flush: true), cancellationToken).ConfigureAwait(false);
            ImportStopped(logger, agents.Count, skills.Count);

            // Nothing written is the refusal it always was; something written is said as such (review 0001, 3c m-2).
            return agents.Count + skills.Count == 0
                ? new ImportFailed(ImportRefusal.TargetUnwritable, "A file could not be written.")
                : new ImportPartial([.. agents.Select(Shown)], [.. skills.Select(Shown)]);
        }

        await store.WriteAsync(new WriteCommand(ops, Flush: true), cancellationToken).ConfigureAwait(false);
        Imported(logger, agents.Count, skills.Count, rewrite);
        return new ImportDone([.. agents.Select(Shown)], [.. skills.Select(Shown)]);
    }

    /// <summary>
    /// Infosec L-5 (2026-12-07 answers): a name or detail from the imported folder, with each hidden character as U+FFFD by
    /// the shared rule, walking code points, before it enters the contract. The dialog only cuts it.
    /// </summary>
    private static string Shown(string text) => HiddenCharacters.Replace(text);

    /// <summary>The folder picked, whole, with the home folder written <c>~</c> (DQ-106). The user's own path, for the dialog only; never logged.</summary>
    private string PickedPath(string folder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return full;
        }

        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(homeDirectory));
        return full == home ? "~"
            : full.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? "~/" + full[(home.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/')
            : full;
    }

    /// <summary>The project's <c>.saffron/</c> for a project, the home one from the Scratchpad (section 6); null when there is none.</summary>
    private (string Root, ImportTarget Target, string? ProjectName)? ImportRoot(ThreadSource into)
    {
        if (into is ProjectSource project)
        {
            return projects.Find(project.ProjectId) is ProjectRecord record
                ? (Path.Combine(record.Path, AppIdentity.ProjectFolderName), ImportTarget.Project, record.Name)
                : null;
        }

        return homeDirectory is null ? null : (Path.Combine(homeDirectory, AppIdentity.GlobalFolderName), ImportTarget.EveryProject, null);
    }

    [LoggerMessage(EventId = 1097, Level = LogLevel.Information, Message = "Import previewed: {Agents} agents and {Skills} skills to write, {Notices} notices, {Conflicts} conflicting lines")]
    private static partial void ImportPreviewed(ILogger logger, int agents, int skills, int notices, int conflicts);

    [LoggerMessage(EventId = 1098, Level = LogLevel.Information, Message = "Imported {Agents} agents and {Skills} skills (rewritten: {Rewritten})")]
    private static partial void Imported(ILogger logger, int agents, int skills, bool rewritten);

    [LoggerMessage(EventId = 1099, Level = LogLevel.Warning, Message = "An import stopped part way: a file could not be written; {Agents} agents and {Skills} skills were written")]
    private static partial void ImportStopped(ILogger logger, int agents, int skills);

    /// <summary>A plan with the target decided: what is written, updated or kept.</summary>
    private sealed record Planned(
        ImportPlan Plan, string Root, ImportTarget Target, string? ProjectName, IReadOnlyList<(string Name, bool Skill, ImportAction Action)> Actions,
        IReadOnlyList<ImportNotice> Notices)
    {
        public IEnumerable<string> Writes(bool skill) =>
            Actions.Where(action => action.Skill == skill && action.Action is ImportAction.Write or ImportAction.Update).Select(action => action.Name);

        public bool WillWrite(string name, bool skill) =>
            Actions.Any(action => action.Name == name && action.Skill == skill && action.Action is ImportAction.Write or ImportAction.Update);

        public bool IsUpdate(string name, bool skill) =>
            Actions.Any(action => action.Name == name && action.Skill == skill && action.Action is ImportAction.Update);
    }

    private sealed record HeldImport(ThreadSource Into, string Folder, Planned Planned, DateTimeOffset At, ImportSourceNote? Source);
}
