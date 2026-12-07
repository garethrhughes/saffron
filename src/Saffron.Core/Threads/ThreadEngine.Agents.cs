using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// A thread's agent as it runs (feature 0007, sections 3 and 4): parsed from the thread's copy, never from the files on
/// disk, so editing them changes nothing for the thread (AC-6).
/// </summary>
/// <param name="Returns">The JSON every reply of the agent must return (feature 0008).</param>
internal sealed record ThreadAgent(
    string Name, string Hash, IReadOnlyList<string> Tools, string Instructions, ThreadCopyRecord Copy, IReadOnlyList<SkillDefinition> Skills, ReturnsDeclaration Returns);

/// <summary>A YAML reader for an engine given none: every agent file is a problem, and the built-in assistant still runs.</summary>
internal sealed class NoYamlReader : IYamlReader
{
    public YamlNode Read(string yaml) => throw new YamlReadException(1, duplicateKey: false, "This build has no YAML reader.", null);
}

internal sealed partial class ThreadEngine
{
    private const string RootProject = "project";

    /// <summary>The definition a thread's agent was copied from, for the failure card's Open the agent (DQ-86); null for the assistant.</summary>
    private static DefinitionRef? AgentRefOf(ThreadAgent? agent) => agent is null
        ? null
        : new DefinitionRef(DefinitionKind.Agent, agent.Name, agent.Copy.AgentRoot == RootProject ? AgentOrigin.Project : AgentOrigin.EveryProject);
    private const string RootHome = "home";
    private const string InstructionsFileName = "instructions.md";
    private const string RunSkillsFolder = "skills";

    private DefinitionStore? _definitions;

    /// <summary>The store, which checks an agent's model against the provider's list (feature 0007, section 1.2; infosec review of 3a, L-1).</summary>
    private DefinitionStore Definitions => _definitions ??= new DefinitionStore(
        yaml, projects.RegularFileCheck, async cancellationToken => [.. (await provider.ModelsAsync(cancellationToken).ConfigureAwait(false)).Select(model => model.Alias)]);

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string? agent, CancellationToken cancellationToken) =>
        StartWithAgentAsync(source, text, placement, agent, from: null, cancellationToken);

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string agent, AgentOrigin origin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (origin is not (AgentOrigin.Project or AgentOrigin.EveryProject))
        {
            throw new ArgumentOutOfRangeException(nameof(origin), origin, "The built-in assistant is started without an agent.");
        }

        return StartWithAgentAsync(source, text, placement, agent, origin, cancellationToken);
    }

    /// <param name="from">Where the user chose the agent; null takes the first root that has it (the harness's <c>--agent</c>).</param>
    private Task<StartThreadResult> StartWithAgentAsync(ThreadSource source, string text, Placement? placement, string? agent, AgentOrigin? from, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (agent is null)
        {
            return placement is null ? StartAsync(source, text, cancellationToken) : StartAsync(source, text, placement, cancellationToken);
        }

        return Task.Run(
            async () =>
            {
                AgentLoad load = from switch
                {
                    null => await Definitions.LoadAgentAsync(Roots(source), agent, cancellationToken).ConfigureAwait(false),
                    AgentOrigin.Project => await Definitions.LoadAgentAsync(Roots(source), agent, DefinitionRootKind.Project, cancellationToken).ConfigureAwait(false),
                    AgentOrigin.EveryProject => await Definitions.LoadAgentAsync(Roots(source), agent, DefinitionRootKind.Home, cancellationToken).ConfigureAwait(false),
                    _ => throw new ArgumentOutOfRangeException(nameof(from), from, "The built-in assistant is started without an agent."),
                };
                if (load.Agent is not LoadedAgent loaded)
                {
                    AgentRefusedLog(logger);
                    return new AgentRefused(load.Problem?.ToString() ?? "The agent could not be loaded.");
                }

                return await StartWithAgentAsync(source, text, placement, loaded, cancellationToken).ConfigureAwait(false);
            },
            CancellationToken.None);
    }

    public async Task<IReadOnlyList<AgentChoice>> ListAgentsAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        IReadOnlyList<AgentListing> listed = await Definitions.ListAgentsAsync(Roots(source), cancellationToken).ConfigureAwait(false);
        List<AgentChoice> choices = [new AgentChoice(AgentName, "Saffron's own assistant: no instructions of its own, every tool.", AgentOrigin.BuiltIn, null)];
        foreach (AgentListing listing in listed)
        {
            string? unavailable = listing.State switch
            {
                AgentListingState.Hidden => "Hidden by this project's agent of the same name.",
                AgentListingState.Problem => listing.Problem?.ToString() ?? "The file cannot be used.",
                _ => null,
            };
            choices.Add(new AgentChoice(listing.Name, listing.Description, listing.Root == DefinitionRootKind.Project ? AgentOrigin.Project : AgentOrigin.EveryProject, unavailable, listing.Model));
        }

        return choices;
    }

    /// <summary>The roots for a new thread in <paramref name="source"/>: the project's <c>.saffron/</c> first, then the home one (AC-1).</summary>
    private List<DefinitionRoot> Roots(ThreadSource source)
    {
        List<DefinitionRoot> roots = [];
        if (source is ProjectSource project && projects.Find(project.ProjectId) is ProjectRecord record)
        {
            roots.Add(new DefinitionRoot(DefinitionRootKind.Project, Path.Combine(record.Path, AppIdentity.ProjectFolderName)));
        }

        if (homeDirectory is not null)
        {
            roots.Add(new DefinitionRoot(DefinitionRootKind.Home, Path.Combine(homeDirectory, AppIdentity.GlobalFolderName)));
        }

        return roots;
    }

    /// <summary>As the start without an agent: no placement is the source's default (the Scratchpad, or the project's own).</summary>
    private Task<StartThreadResult> StartWithAgentAsync(ThreadSource source, string text, Placement? placement, LoadedAgent agent, CancellationToken cancellationToken) =>
        (source, placement?.Kind) switch
        {
            (ScratchpadSource, WorkspaceKind.Scratchpad or null) => StartCoreAsync(source, text, agent, cancellationToken),
            (ProjectSource project, WorkspaceKind.Worktree or WorkspaceKind.Checkout or null) => StartProjectOrCancelAsync(project, text, placement, agent, cancellationToken),
            _ => throw new ArgumentException("A Scratchpad thread runs in the Scratchpad, and a project thread in a worktree or the project folder.", nameof(placement)),
        };

    /// <summary>The copy written with the thread (section 3): the agent file and each skill's files, by hash.</summary>
    private static ThreadCopyRecord CopyOf(string threadId, LoadedAgent agent) => new(
        threadId, agent.Agent.Name, RootName(agent.Root), new DefinitionFileCopy(agent.Agent.Name + ".md", agent.Hash, agent.Bytes),
        [.. agent.Skills.Select(skill => new SkillCopyRecord(
            skill.Skill.Name, RootName(skill.Root), skill.ManifestHash, [.. skill.Files.Select(file => new DefinitionFileCopy(file.Path, file.Hash, file.Bytes))]))]);

    private static string RootName(DefinitionRootKind root) => root == DefinitionRootKind.Project ? RootProject : RootHome;

    /// <summary>
    /// Gives a loaded thread its agent from its copy. A copy that can no longer be read leaves the thread with no agent
    /// and marks it, so its turns fail closed and it never runs as the assistant (review 0001, 3a M-1).
    /// </summary>
    private void ApplyCopy(ThreadEntry entry, ThreadCopyRecord copy)
    {
        entry.Agent = AgentFrom(copy);
        entry.UnreadableCopy = entry.Agent is null ? copy : null;
    }

    /// <summary>
    /// A thread with a workflow copy is never the assistant (infosec, review 0001 fixes, M-1): until workflows run (feature
    /// 0013), it is marked as a copy that cannot be read, so its turns fail closed with no tools, under the workflow's name.
    /// </summary>
    private void ApplyWorkflowCopy(ThreadEntry entry, WorkflowCopyRecord workflow)
    {
        entry.Agent = null;
        entry.UnreadableCopy = new ThreadCopyRecord(entry.Id, workflow.Name, workflow.Root, workflow.File, [], AgentFileMissing: true);
        AgentCopyUnreadable(logger, entry.Id);
    }

    /// <summary>The thread's agent from its copy, or null when the copy can no longer be parsed (a later reader refuses it) or is incomplete.</summary>
    private ThreadAgent? AgentFrom(ThreadCopyRecord copy)
    {
        if (copy.AgentFileMissing || copy.SkillFileMissing)
        {
            AgentCopyUnreadable(logger, copy.ThreadId);
            return null;
        }

        try
        {
            AgentDefinition agent = AgentParser.Parse(yaml, copy.AgentFile.Path, Encoding.UTF8.GetString(copy.AgentFile.Bytes));
            List<SkillDefinition> skills = [];
            foreach (SkillCopyRecord skill in copy.Skills)
            {
                DefinitionFileCopy file = skill.Files.First(candidate => candidate.Path == SkillParser.FileName);
                skills.Add(SkillParser.Parse(yaml, skill.Name, Encoding.UTF8.GetString(file.Bytes)));
            }

            return new ThreadAgent(agent.Name, copy.AgentFile.Hash, agent.Tools, agent.Instructions, copy, skills, agent.Returns);
        }
        catch (Exception failure) when (failure is DefinitionFormatException or InvalidOperationException)
        {
            AgentCopyUnreadable(logger, copy.ThreadId);
            return null;
        }
    }

    /// <summary>
    /// The tools a turn is given: the agent's, in Core's order, or every tool for the built-in assistant (AC-4, AC-10).
    /// A thread whose copy cannot be read is not the assistant: none (review 0001, 3a M-1).
    /// </summary>
    internal static IReadOnlyList<string> GrantedFor(ThreadEntry entry) => entry switch
    {
        { Agent: ThreadAgent agent } => [.. ScratchpadPolicy.Tools.Where(tool => agent.Tools.Contains(tool, StringComparer.Ordinal))],
        { UnreadableCopy: not null } => [],
        _ => ScratchpadPolicy.Tools,
    };

    /// <summary>The name the thread's header and step events show: its agent's, even when its copy cannot be read.</summary>
    private static string AgentNameOf(ThreadEntry entry) => entry.Agent?.Name ?? entry.UnreadableCopy?.AgentName ?? AgentName;

    /// <summary>
    /// Writes the thread's run folder from its copy (section 3): the instructions file, with a Skills section naming each
    /// skill's <c>SKILL.md</c>, and the skill files. Rewritten before every turn; the database is the record.
    /// </summary>
    /// <returns>The instructions file, and the skills folder when there is a skill.</returns>
    private (string InstructionsFile, string? SkillsDirectory) WriteRunFolder(ThreadEntry entry, ThreadAgent agent)
    {
        string run = paths.RunDirectory(entry.Id);
        PrivateFiles.DeleteDirectory(run);
        PrivateFiles.CreateDirectory(run);
        string skills = Path.Combine(run, RunSkillsFolder);
        StringBuilder instructions = new(agent.Instructions);
        if (agent.Copy.Skills.Count > 0)
        {
            instructions.Append("\n\n## Skills\n\nYou carry these skills. Read a skill's SKILL.md when its description fits the task; its other files are beside it.\n\n");
            for (int index = 0; index < agent.Copy.Skills.Count; index++)
            {
                SkillCopyRecord skill = agent.Copy.Skills[index];
                string folder = Path.Combine(skills, skill.Name);
                foreach (DefinitionFileCopy file in skill.Files)
                {
                    // Infosec review of 3a, L-2: the copy's paths were made by enumeration under the skill's folder; checked
                    // again here, so a changed database cannot write outside the run folder.
                    string target = Path.GetFullPath(Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                    if (Path.IsPathRooted(file.Path) || file.Path.Contains('\\', StringComparison.Ordinal)
                        || !target.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("A skill file's path in the thread's copy leaves its folder.");
                    }

                    PrivateFiles.CreateDirectory(Path.GetDirectoryName(target)!);
                    PrivateFiles.WriteAllBytes(target, file.Bytes);
                }

                instructions.Append("- ").Append(skill.Name).Append(": ").Append(agent.Skills[index].Description)
                    .Append(" (").Append(Path.Combine(folder, SkillParser.FileName)).Append(")\n");
            }
        }

        string instructionsFile = Path.Combine(run, InstructionsFileName);
        PrivateFiles.WriteAllBytes(instructionsFile, Encoding.UTF8.GetBytes(instructions.ToString()));
        return (instructionsFile, agent.Copy.Skills.Count > 0 ? skills : null);
    }

    [LoggerMessage(EventId = 1094, Level = LogLevel.Information, Message = "A thread was not started: its agent could not be loaded")]
    private static partial void AgentRefusedLog(ILogger logger);

    [LoggerMessage(EventId = 1095, Level = LogLevel.Warning, Message = "Thread {ThreadId}: its copy of its agent can no longer be read; its turns fail and it is given no tools")]
    private static partial void AgentCopyUnreadable(ILogger logger, string threadId);
}
