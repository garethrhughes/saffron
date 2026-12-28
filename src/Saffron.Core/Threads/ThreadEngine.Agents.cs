using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// A thread's agent as it runs (feature 0007, sections 3 and 4): parsed from the thread's copy, never from the files on
/// disk, so editing them changes nothing for the thread (AC-6).
/// </summary>
/// <param name="Returns">The JSON every reply of the agent must return (feature 0008).</param>
/// <param name="Model">The agent's own model; null for the default. A workflow step runs with it (feature 0013, AC-5).</param>
internal sealed record ThreadAgent(
    string Name, string Hash, IReadOnlyList<string> Tools, string Instructions, ThreadCopyRecord Copy, IReadOnlyList<SkillDefinition> Skills, ReturnsDeclaration Returns,
    string? Model = null);

/// <summary>A skill a thread carries: its copy, and its <c>SKILL.md</c> as parsed from that copy.</summary>
internal sealed record CarriedSkill(SkillCopyRecord Copy, SkillDefinition Skill);

/// <summary>A YAML reader for an engine given none: every agent file is a problem, and the built-in assistant still runs.</summary>
internal sealed class NoYamlReader : IYamlReader
{
    public YamlNode Read(string yaml) => throw new YamlReadException(1, duplicateKey: false, "This build has no YAML reader.", null);
}

internal sealed partial class ThreadEngine
{
    internal const string RootProject = "project";

    /// <summary>The definition a thread's agent was copied from, for the failure card's Open the agent (DQ-86); null for the assistant.</summary>
    private static DefinitionRef? AgentRefOf(ThreadAgent? agent) => agent is null || IsCommandFinder(agent)
        ? null
        : new DefinitionRef(DefinitionKind.Agent, agent.Name, OriginOfCopy(agent.Copy.AgentRoot));
    internal const string RootHome = "home";
    internal const string RootSaffron = "saffron";

    /// <summary>
    /// A hidden shipped file's reason (feature 0016, section 9), naming the root whose file of the same name hides it, so a
    /// repository that hides one of Saffron's own is seen to (infosec of stream D, L-2). PLACEHOLDER, DQ-184.
    /// </summary>
    internal static string ShippedHidden(bool byProject, string file) =>
        byProject ? $"Hidden by this project's {file}." : $"Hidden by your home folder's {file}.";

    /// <summary>Why an agent listing is hidden: for a shipped one, whose file hides it; otherwise the project's.</summary>
    internal static string AgentHidden(AgentListing listing, IReadOnlyList<AgentListing> listed) =>
        listing.Root != DefinitionRootKind.Saffron ? "Hidden by this project's agent of the same name."
        : ShippedHidden(listed.Any(other => other.Name == listing.Name && other.Root == DefinitionRootKind.Project), listing.Name + ".md");

    /// <summary>
    /// Saffron's own read-only definitions root (feature 0016, section 9; ADR 0058, point 9), listed after home; null for none.
    /// Nothing Saffron writes ever goes there (<see cref="CanWrite"/>).
    /// </summary>
    public string? SaffronRoot { get; init; }

    /// <summary>The menu's and the destination's origin of a definition from <paramref name="root"/>.</summary>
    internal static AgentOrigin OriginOf(DefinitionRootKind root) => root switch
    {
        DefinitionRootKind.Project => AgentOrigin.Project,
        DefinitionRootKind.Saffron => AgentOrigin.Saffron,
        _ => AgentOrigin.EveryProject,
    };

    /// <summary>The root a definition of <paramref name="origin"/> is in; the built-in assistant has none.</summary>
    internal static DefinitionRootKind KindOf(AgentOrigin origin) => origin switch
    {
        AgentOrigin.Project => DefinitionRootKind.Project,
        AgentOrigin.EveryProject => DefinitionRootKind.Home,
        AgentOrigin.Saffron => DefinitionRootKind.Saffron,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "The built-in assistant has no root."),
    };

    /// <summary>The origin of a thread's copy, from the root name it was stored with.</summary>
    /// <summary>The copy's root name of a workflow from <paramref name="from"/>, as its agents' copies name theirs.</summary>
    private static string RootNameOf(AgentOrigin from) => from switch
    {
        AgentOrigin.EveryProject => RootHome,
        AgentOrigin.Saffron => RootSaffron,
        _ => RootProject,
    };

    /// <summary>A copy's root name as where it came from; a name not known is taken as the project's, never a trusted root (infosec re-review of 5a stream A, L-5).</summary>
    internal static AgentOrigin OriginOfCopy(string root) => root switch
    {
        RootHome => AgentOrigin.EveryProject,
        RootSaffron => AgentOrigin.Saffron,
        _ => AgentOrigin.Project,
    };

    /// <summary>
    /// Whether Saffron may write into <paramref name="root"/>: never into its own shipped root, whatever the folder's
    /// permissions (feature 0016, section 9: Save, Duplicate, a new file and Import never write there); otherwise as before.
    /// </summary>
    private bool CanWrite(string root) =>
        !(SaffronRoot is string shipped && string.Equals(Path.GetFullPath(root), Path.GetFullPath(shipped), StringComparison.Ordinal))
        && Saffron.Core.Definitions.Import.ImportWriter.IsWritable(root);
    private const string InstructionsFileName = "instructions.md";
    private const string RunSkillsFolder = "skills";

    private DefinitionStore? _definitions;

    /// <summary>The store, which checks an agent's model against the provider's list (feature 0007, section 1.2; infosec review of 3a, L-1).</summary>
    private DefinitionStore Definitions => _definitions ??= new DefinitionStore(
        yaml, projects.RegularFileOpener, async cancellationToken => [.. (await provider.ModelsAsync(cancellationToken).ConfigureAwait(false)).Select(model => model.Alias)]);

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string? agent, CancellationToken cancellationToken) =>
        StartWithAgentAsync(source, text, placement, agent, from: null, checker: null, cancellationToken);

    public Task<StartThreadResult> StartAsync(
        ThreadSource source, string text, Placement? placement, string? agent, AgentOrigin? origin, CheckerChoice checker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checker);
        return StartWithAgentAsync(source, text, placement, agent, origin, checker, cancellationToken);
    }

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string agent, AgentOrigin origin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (origin is not (AgentOrigin.Project or AgentOrigin.EveryProject or AgentOrigin.Saffron))
        {
            throw new ArgumentOutOfRangeException(nameof(origin), origin, "The built-in assistant is started without an agent.");
        }

        return StartWithAgentAsync(source, text, placement, agent, origin, checker: null, cancellationToken);
    }

    /// <param name="from">Where the user chose the agent; null takes the first root that has it (the harness's <c>--agent</c>).</param>
    private Task<StartThreadResult> StartWithAgentAsync(ThreadSource source, string text, Placement? placement, string? agent, AgentOrigin? from, CheckerChoice? checker, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (agent is null)
        {
            return StartAsAssistantAsync(source, text, placement, checker, cancellationToken);
        }

        if (WorkflowKeys.FileOf(agent) is string workflow)
        {
            // Feature 0013, section 5: a workflow's key, as AgentChoice.Key carries it.
            return Task.Run(() => StartWorkflowAsync(source, text, placement, workflow, from, checker, cancellationToken), CancellationToken.None);
        }

        return Task.Run(
            async () =>
            {
                AgentLoad load = from switch
                {
                    null => await Definitions.LoadAgentAsync(Roots(source), agent, cancellationToken).ConfigureAwait(false),
                    AgentOrigin.Project or AgentOrigin.EveryProject or AgentOrigin.Saffron =>
                        await Definitions.LoadAgentAsync(Roots(source), agent, KindOf(from.Value), cancellationToken).ConfigureAwait(false),
                    _ => throw new ArgumentOutOfRangeException(nameof(from), from, "The built-in assistant is started without an agent."),
                };
                if (load.Agent is not LoadedAgent loaded)
                {
                    AgentRefusedLog(logger);
                    return new AgentRefused(RefusalOf(load));
                }

                return await StartWithAgentAsync(source, text, placement, loaded, checker, cancellationToken).ConfigureAwait(false);
            },
            CancellationToken.None);
    }

    /// <summary>Why an agent that didn't load can't start: its problem, or the designer's fallback (DQ-151).</summary>
    internal static string RefusalOf(AgentLoad load) => load.Problem?.ToString() ?? "The agent couldn't be loaded.";

    public async Task<IReadOnlyList<AgentChoice>> ListAgentsAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ProjectSource listedProject && projects.Find(listedProject.ProjectId) is not null)
        {
            // Feature 0034: whether a workflow's project commands are there is read from what is stored now.
            await projects.ReadCommandsAsync(listedProject.ProjectId, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<AgentListing> listed = await Definitions.ListAgentsAsync(Roots(source), cancellationToken).ConfigureAwait(false);
        List<AgentChoice> choices = [new AgentChoice(AgentName, "Saffron's own assistant: no instructions of its own, every tool.", AgentOrigin.BuiltIn, null)];
        foreach (AgentListing listing in listed)
        {
            string? unavailable = listing.State switch
            {
                AgentListingState.Hidden => AgentHidden(listing, listed),
                AgentListingState.Problem => listing.Problem?.ToString() ?? "The file cannot be used.",
                _ => null,
            };
            choices.Add(new AgentChoice(listing.Name, Cleaned(listing.Description), OriginOf(listing.Root), unavailable, listing.Model));
        }

        // Feature 0013, section 5: the workflows after the agents, project first, then home, then Saffron's (feature 0016).
        IReadOnlyList<WorkflowListing> workflows = await Definitions.ListWorkflowsAsync(Roots(source), cancellationToken, NeverStarts).ConfigureAwait(false);
        choices.AddRange(workflows.Select(listing => WorkflowChoice(listing, workflows)));
        return choices;
    }

    /// <summary>A workflow's row in the chip's menu (AC-1 to AC-3): its name, and when it cannot be chosen, why.</summary>
    private static AgentChoice WorkflowChoice(WorkflowListing listing, IReadOnlyList<WorkflowListing> listed)
    {
        bool byProject = listed.Any(other => other.File == listing.File && other.Root == DefinitionRootKind.Project);
        string? unavailable = listing.State switch
        {
            // DQ-145, as WorkflowRows draws it.
            WorkflowListingState.Hidden => listing.Root == DefinitionRootKind.Saffron
                ? ShippedHidden(byProject, listing.File + ".yml")
                : "Hidden: this project has a workflow of the same file name.",
            WorkflowListingState.Problem => listing.Problem?.ToString() ?? "The file cannot be used.",

            // DQ-146: a valid file this build can't run yet says only why; the file and line are for a real problem.
            // DQ-284: so does one that loads and can never start.
            WorkflowListingState.NotYet or WorkflowListingState.NeverStarts => listing.Problem?.Reason ?? "The file cannot be used.",
            _ => null,
        };
        return new AgentChoice(listing.File, Cleaned(listing.Description), OriginOf(listing.Root), unavailable)
        {
            Kind = AgentChoiceKind.Workflow,
            Key = WorkflowKeys.Prefix + listing.File,
            Title = Cleaned(listing.Title) ?? listing.File,
            StepAgents = unavailable is null ? listing.StepAgents : null,
            StepCount = listing.State == WorkflowListingState.NeverStarts ? listing.StepCount : null,

            // Infosec of 697f054, L-1: said before the thread starts, in place of the steps' agents.
            Note = unavailable is null && listing.MissingCommands is { Count: > 0 } missing ? SkipReasons.MenuLine(missing) : null,
        };
    }

    /// <summary>
    /// A title or description from a file, each hidden character drawn as U+FFFD: a row echoes it, and "… is no longer
    /// available" echoes the title, so a direction mark never reorders a sentence (infosec N-1, feature 0015).
    /// </summary>
    private static string? Cleaned(string? text) => text is null ? null : Text.HiddenCharacters.Replace(text);

    /// <summary>
    /// The roots for a new thread in <paramref name="source"/>: the project's <c>.saffron/</c> first, then the home one (AC-1),
    /// then Saffron's own (feature 0016, section 9), so a project's or home definition of the same name hides a shipped one.
    /// </summary>
    private List<DefinitionRoot> Roots(ThreadSource source)
    {
        List<DefinitionRoot> roots = [];
        if (source is ProjectSource project && projects.Find(project.ProjectId) is ProjectRecord record)
        {
            // Feature 0034, AC-3: with the commands Saffron keeps for the project, read after the project's own file.
            roots.Add(new DefinitionRoot(DefinitionRootKind.Project, Path.Combine(record.Path, AppIdentity.ProjectFolderName)) { StoredCommands = projects.StoredCommands(record.Id) });
        }

        roots.AddRange(OutsideRoots());
        return roots;
    }

    /// <summary>The roots outside every project: the home one, then Saffron's own.</summary>
    private IEnumerable<DefinitionRoot> OutsideRoots()
    {
        if (homeDirectory is not null)
        {
            yield return new DefinitionRoot(DefinitionRootKind.Home, Path.Combine(homeDirectory, AppIdentity.GlobalFolderName));
        }

        if (ShippedRoot() is DefinitionRoot shipped)
        {
            yield return shipped;
        }
    }

    /// <summary>Saffron's own root, when there is one and it can be trusted.</summary>
    private DefinitionRoot? ShippedRoot() =>
        SaffronRoot is not null && IsTrustedShippedRoot(SaffronRoot) ? new DefinitionRoot(DefinitionRootKind.Saffron, SaffronRoot) : null;

    /// <summary>The built-in assistant's skills (ADR 0082, point 2), in the order it is told of them.</summary>
    internal static IReadOnlyList<string> AssistantSkillNames { get; } = ["saffron-files", "saffron-workflows"];

    /// <summary>
    /// The copies a new thread with no agent takes (feature 0038, AC-2 and AC-3): from Saffron's own root and no other, so no
    /// repository or home folder puts instructions into the assistant by choosing a name. One that is missing or broken is left
    /// out, and the assistant runs without it.
    /// </summary>
    private async Task<List<SkillCopyRecord>> AssistantSkillCopiesAsync(CancellationToken cancellationToken)
    {
        if (ShippedRoot() is not DefinitionRoot shipped)
        {
            return [];
        }

        List<SkillCopyRecord> copies = [];
        foreach (string name in AssistantSkillNames)
        {
            if (await Definitions.LoadSkillFromAsync(shipped, name, cancellationToken).ConfigureAwait(false) is LoadedSkill skill)
            {
                copies.Add(CopyOf(skill));
            }
        }

        if (copies.Count < AssistantSkillNames.Count)
        {
            AssistantSkillsMissing(logger, AssistantSkillNames.Count - copies.Count);
        }

        return copies;
    }

    /// <summary>
    /// The assistant's skills from the thread's copy. One the store no longer has whole, or that is not one of Saffron's own two, is
    /// left out: they are help, not the thread's instructions, so the thread still runs.
    /// </summary>
    private List<CarriedSkill> AssistantSkillsFrom(string threadId, IReadOnlyList<SkillCopyRecord> copies)
    {
        List<CarriedSkill> carried = [];
        foreach (SkillCopyRecord copy in copies)
        {
            if (copy.Root != RootSaffron || !AssistantSkillNames.Contains(copy.Name, StringComparer.Ordinal) || !copy.Files.All(file => StaysInside(file.Path)))
            {
                continue;
            }

            try
            {
                carried.Add(new CarriedSkill(copy, ParseSkill(copy)));
            }
            catch (Exception failure) when (failure is DefinitionFormatException or InvalidOperationException)
            {
                // Counted below.
            }
        }

        if (carried.Count < copies.Count)
        {
            AssistantSkillsUnreadable(logger, threadId, copies.Count - carried.Count);
        }

        return carried;
    }

    /// <summary>The skills a turn of <paramref name="entry"/> is given: its agent's, or the built-in assistant's.</summary>
    private static IReadOnlyList<CarriedSkill> CarriedBy(ThreadEntry entry) => entry switch
    {
        { Agent: ThreadAgent agent } => [.. agent.Copy.Skills.Zip(agent.Skills, (copy, skill) => new CarriedSkill(copy, skill))],
        { UnreadableCopy: null, UnreadableWorkflow: null, Workflow: null } => entry.AssistantSkills,
        _ => [],
    };

    private SkillDefinition ParseSkill(SkillCopyRecord skill) =>
        SkillParser.Parse(yaml, skill.Name, Encoding.UTF8.GetString(skill.Files.First(file => file.Path == SkillParser.FileName).Bytes));

    /// <summary>Whether a copied skill file's path is one under the skill's folder: no root, no backslash and no <c>..</c> step.</summary>
    private static bool StaysInside(string path) =>
        path.Length > 0 && !Path.IsPathRooted(path) && !path.Contains('\\', StringComparison.Ordinal)
        && path.Split('/').All(part => part is not ("" or "." or ".."));

    private int _shippedRootRefusedLogged;

    /// <summary>
    /// Whether Saffron's own root may be offered (infosec of stream D, L-1): not when it resolves inside a registered project,
    /// or anywhere in the home folder, as a dev build's <c>bin/</c> under its repository does, since an agent can write there.
    /// Saffron's data folder has no exemption: agents write its Scratchpad folders and worktrees, and nothing ships into it. An installed build's root (<c>/usr/lib/saffron/defaults</c>) is neither. A refused root offers
    /// no shipped definitions, and is logged once with no path.
    /// </summary>
    private bool IsTrustedShippedRoot(string root)
    {
        if (FolderPaths.Resolved(root) is not string real)
        {
            return false;
        }

        bool inProject = projects.All().Any(project => FolderPaths.Resolved(project.Path) is string folder && IsInside(real, folder));
        bool inHome = homeDirectory is not null && FolderPaths.Resolved(homeDirectory) is string home && IsInside(real, home);
        if (!inProject && !inHome)
        {
            return true;
        }

        if (Interlocked.Exchange(ref _shippedRootRefusedLogged, 1) == 0)
        {
            ShippedRootRefused(logger, inProject);
        }

        return false;
    }

    private static bool IsInside(string path, string folder) =>
        string.Equals(path, folder, StringComparison.Ordinal)
        || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    [LoggerMessage(EventId = 1125, Level = LogLevel.Warning, Message = "Saffron's own agents and workflows are not offered: their folder is inside a project ({InProject}) or the home folder")]
    private static partial void ShippedRootRefused(ILogger logger, bool inProject);

    /// <summary>As the start without an agent: no placement is the source's default (the Scratchpad, or the project's own).</summary>
    private Task<StartThreadResult> StartWithAgentAsync(ThreadSource source, string text, Placement? placement, LoadedAgent agent, CheckerChoice? checker, CancellationToken cancellationToken) =>
        (source, placement?.Kind) switch
        {
            (ScratchpadSource, WorkspaceKind.Scratchpad or null) => StartCoreAsync(source, text, agent, cancellationToken, checker: checker),
            (ProjectSource project, WorkspaceKind.Worktree or WorkspaceKind.Checkout or null) => StartProjectOrCancelAsync(project, text, placement, agent, cancellationToken, checker: checker),
            _ => throw new ArgumentException("A Scratchpad thread runs in the Scratchpad, and a project thread in a worktree or the project folder.", nameof(placement)),
        };

    /// <summary>The copy written with the thread (section 3): the agent file and each skill's files, by hash.</summary>
    private static ThreadCopyRecord CopyOf(string threadId, LoadedAgent agent) => new(
        threadId, agent.Agent.Name, RootName(agent.Root), new DefinitionFileCopy(agent.Agent.Name + ".md", agent.Hash, agent.Bytes),
        [.. agent.Skills.Select(CopyOf)]);

    private static SkillCopyRecord CopyOf(LoadedSkill skill) => new(
        skill.Skill.Name, RootName(skill.Root), skill.ManifestHash, [.. skill.Files.Select(file => new DefinitionFileCopy(file.Path, file.Hash, file.Bytes))]);

    private static string RootName(DefinitionRootKind root) => root switch
    {
        DefinitionRootKind.Project => RootProject,
        DefinitionRootKind.Saffron => RootSaffron,
        _ => RootHome,
    };

    /// <summary>
    /// Gives a loaded thread its agent from its copy. A copy that can no longer be read leaves the thread with no agent
    /// and marks it, so its turns fail closed and it never runs as the assistant (review 0001, 3a M-1).
    /// </summary>
    private void ApplyCopy(ThreadEntry entry, ThreadCopyRecord copy)
    {
        entry.Agent = AgentFrom(copy);
        entry.UnreadableCopy = entry.Agent is null ? copy : null;
    }

    /// <summary>The thread's agent from its copy, or null when the copy can no longer be parsed (a later reader refuses it) or is incomplete.</summary>
    private ThreadAgent? AgentFrom(ThreadCopyRecord copy)
    {
        ThreadAgent? agent = ParseAgent(copy);
        if (agent is null)
        {
            AgentCopyUnreadable(logger, copy.ThreadId);
        }

        return agent;
    }

    /// <summary>An agent from a copy, without logging: null when the copy is incomplete or no longer parses.</summary>
    private ThreadAgent? ParseAgent(ThreadCopyRecord copy)
    {
        if (copy.AgentFileMissing || copy.SkillFileMissing)
        {
            return null;
        }

        try
        {
            AgentDefinition agent = AgentParser.Parse(yaml, copy.AgentFile.Path, Encoding.UTF8.GetString(copy.AgentFile.Bytes));
            List<SkillDefinition> skills = [.. copy.Skills.Select(ParseSkill)];

            return new ThreadAgent(agent.Name, copy.AgentFile.Hash, agent.Tools, agent.Instructions, copy, skills, agent.Returns, agent.Model);
        }
        catch (Exception failure) when (failure is DefinitionFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The tools a turn is given: the agent's, in Core's order, or every tool for the built-in assistant (AC-4, AC-10).
    /// A thread whose copy cannot be read is not the assistant: none (review 0001, 3a M-1).
    /// </summary>
    /// <remarks>
    /// Feature 0038, AC-6: with one of the two shipped skills' names among the skills it carries, the check of Saffron's own files
    /// too. The assistant of a thread from before them carries none, and stays as it was (AC-2).
    /// </remarks>
    /// <remarks>A workflow thread is never the assistant (feature 0013, section 3): with its copy unreadable, or no step's agent, it gets none.</remarks>
    internal static IReadOnlyList<string> GrantedFor(ThreadEntry entry) => entry switch
    {
        { UnreadableWorkflow: not null } => [],
        { Agent: ThreadAgent agent } => WithCheck(entry, [.. ScratchpadPolicy.Tools.Where(tool => agent.Tools.Contains(tool, StringComparer.Ordinal))]),
        { UnreadableCopy: not null } or { Workflow: not null } => [],
        _ => WithCheck(entry, ScratchpadPolicy.Tools),
    };

    private static IReadOnlyList<string> WithCheck(ThreadEntry entry, IReadOnlyList<string> tools) =>
        CarriedBy(entry).Any(carried => AssistantSkillNames.Contains(carried.Skill.Name, StringComparer.Ordinal)) ? [.. tools, ScratchpadPolicy.CheckTool] : tools;

    /// <summary>The name the thread's header and step events show: its agent's, even when its copy cannot be read; a workflow's when its copy cannot be.</summary>
    private static string AgentNameOf(ThreadEntry entry) => ChosenAgentOf(entry) ?? AgentName;

    /// <summary>The same; null for Saffron's own assistant, whose name an agent's file can have too.</summary>
    private static string? ChosenAgentOf(ThreadEntry entry) => entry.Agent?.Name ?? entry.UnreadableCopy?.AgentName ?? entry.UnreadableWorkflow?.Name;

    /// <summary>
    /// Writes the thread's run folder from its copy (section 3): the instructions file, with a Skills section naming each
    /// skill's <c>SKILL.md</c>, and the skill files. Rewritten before every turn; the database is the record.
    /// </summary>
    /// <returns>The instructions file, and the skills folder when there is a skill; neither for a built-in assistant with no skill.</returns>
    private (string? InstructionsFile, string? SkillsDirectory) WriteRunFolder(ThreadEntry entry)
    {
        IReadOnlyList<CarriedSkill> carried = CarriedBy(entry);
        if (entry.Agent is null && carried.Count == 0)
        {
            return (null, null);
        }

        string run = paths.RunDirectory(entry.Id);
        PrivateFiles.DeleteDirectory(run);
        PrivateFiles.CreateDirectory(run);
        string skills = Path.Combine(run, RunSkillsFolder);
        StringBuilder instructions = new(entry.Agent?.Instructions);
        if (carried.Count > 0)
        {
            instructions.Append(instructions.Length == 0 ? string.Empty : "\n\n").Append("## Skills\n\nYou carry these skills. Read a skill's SKILL.md when its description fits the task; its other files are beside it.\n\n");
            foreach ((SkillCopyRecord skill, SkillDefinition definition) in carried)
            {
                string folder = Path.Combine(skills, skill.Name);
                foreach (DefinitionFileCopy file in skill.Files)
                {
                    // Infosec review of 3a, L-2: the copy's paths were made by enumeration under the skill's folder; checked
                    // again here, so a changed database cannot write outside the run folder.
                    string target = Path.GetFullPath(Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                    if (!StaysInside(file.Path)
                        || !target.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("A skill file's path in the thread's copy leaves its folder.");
                    }

                    PrivateFiles.CreateDirectory(Path.GetDirectoryName(target)!);
                    PrivateFiles.WriteAllBytes(target, file.Bytes);
                }

                instructions.Append("- ").Append(skill.Name).Append(": ").Append(definition.Description)
                    .Append(" (").Append(Path.Combine(folder, SkillParser.FileName)).Append(")\n");
            }
        }

        string instructionsFile = Path.Combine(run, InstructionsFileName);
        PrivateFiles.WriteAllBytes(instructionsFile, Encoding.UTF8.GetBytes(instructions.ToString()));
        return (instructionsFile, carried.Count > 0 ? skills : null);
    }

    [LoggerMessage(EventId = 1303, Level = LogLevel.Warning, Message = "{Count} of the built-in assistant's own skills could not be loaded from Saffron's folder; it runs without them")]
    private static partial void AssistantSkillsMissing(ILogger logger, int count);

    [LoggerMessage(EventId = 1304, Level = LogLevel.Warning, Message = "Thread {ThreadId}: {Count} of the assistant's skills can no longer be read from its copy; it runs without them")]
    private static partial void AssistantSkillsUnreadable(ILogger logger, string threadId, int count);

    [LoggerMessage(EventId = 1094, Level = LogLevel.Information, Message = "A thread was not started: its agent could not be loaded")]
    private static partial void AgentRefusedLog(ILogger logger);

    [LoggerMessage(EventId = 1095, Level = LogLevel.Warning, Message = "Thread {ThreadId}: its copy of its agent can no longer be read; its turns fail and it is given no tools")]
    private static partial void AgentCopyUnreadable(ILogger logger, string threadId);
}
