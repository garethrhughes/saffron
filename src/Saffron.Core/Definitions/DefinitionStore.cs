using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Diagnostics;
using Saffron.Core.Workflows;

namespace Saffron.Core.Definitions;

/// <summary>
/// Reads agents and skills from a list of roots, project first (feature 0007, section 2). Files are read when needed;
/// nothing is watched (D-7). A symlink is never followed (section 1.4). Never logs a file's content.
/// </summary>
/// <param name="openRegular">
/// Opens a file below a real folder when it is a regular file, following no link out of the folder and never waiting (<see cref="IFileIdentityReader.OpenRegularFile"/>);
/// a pipe or a device in a definitions folder is then a problem, never waited on (infosec 3d, L-3). Null where there is no such opener.
/// </param>
/// <param name="models">
/// The model aliases the thread's provider lists; an agent's <c>model:</c> that is not one is a problem (feature 0007,
/// section 1.2; infosec review of 3a, L-1). Null checks nothing.
/// </param>
public sealed class DefinitionStore(IYamlReader yaml, Func<string, string, FileOpening>? openRegular = null, Func<CancellationToken, Task<IReadOnlyCollection<string>>>? models = null) : IDefinitionStore
{
    public const string AgentsFolder = "agents";
    public const string SkillsFolder = "skills";
    public const string WorkflowsFolder = "workflows";
    public const int MaxAgentBytes = 256 * 1024;
    public const int MaxSkillFiles = 200;

    /// <summary>The most folders in a skill: as many as its files, so a folder of folders is not walked for ever.</summary>
    public const int MaxSkillFolders = 200;
    public const int MaxSkillBytes = 4 * 1024 * 1024;

    /// <summary>Why a file whose name is not a definition's name is listed and can't be chosen (infosec L-1, feature 0015).</summary>
    public const string NotANameReason = "The file name isn't lower-case letters, digits and hyphens.";

    /// <summary>
    /// What an agent is told of a file in the project that is a link, is no regular file, is not in its folder as opened, or cannot be
    /// read (feature 0038, AC-8): one sentence, as which of them it is may say something of what is elsewhere.
    /// </summary>
    internal const string NotSimplyRead = "It, or a file or folder it needs, can't be read or isn't a plain file in its folder.";

    /// <summary>Why a pipe, a device or a folder in a file's place is refused.</summary>
    internal const string NotRegular = "The file is not a regular file.";

    private const string NotInside = "The file is not inside its folder.";
    private const string CouldNotBeRead = "The file could not be read.";

    /// <summary>The most characters of such a file's name shown: a name's own limit.</summary>
    public const int ShownNameLength = 64;

    /// <summary>The most folder levels in a skill (infosec review of 3a, L-5).</summary>
    public const int MaxSkillDepth = 8;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AgentListing>> ListAgentsAsync(IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        List<AgentListing> listings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        ModelList modelList = new(models);
        foreach (DefinitionRoot root in roots)
        {
            foreach (string file in AgentFiles(root))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (NotAName(name) is DefinitionProblem notAName)
                {
                    listings.Add(new AgentListing(notAName.File, root.Kind, null, AgentListingState.Problem, notAName));
                    continue;
                }

                if (!seen.Add(name))
                {
                    listings.Add(new AgentListing(name, root.Kind, null, AgentListingState.Hidden, null));
                    continue;
                }

                AgentLoad load = await LoadFileAsync(roots, root, file, modelList, cancellationToken).ConfigureAwait(false);
                listings.Add(load.Agent is { } agent
                    ? new AgentListing(name, root.Kind, agent.Agent.Description, AgentListingState.Ready, null, agent.Agent.Model,
                        agent.Skills.Count == 0 ? null : [.. agent.Skills.Select(skill => new SkillUse(skill.Skill.Name, skill.Root))])
                    {
                        ReadsSkills = AgentParser.CanReadSkills(agent.Agent.Tools),
                    }
                    : new AgentListing(name, root.Kind, load.Description, AgentListingState.Problem, load.Problem));
            }
        }

        return listings;
    }

    /// <inheritdoc/>
    public Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken) =>
        LoadAgentFromAsync(roots, name, from: null, cancellationToken);

    /// <inheritdoc/>
    public Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, DefinitionRootKind from, CancellationToken cancellationToken) =>
        LoadAgentFromAsync(roots, name, from, cancellationToken);

    private async Task<AgentLoad> LoadAgentFromAsync(IReadOnlyList<DefinitionRoot> roots, string name, DefinitionRootKind? from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(name);
        if (!FrontMatter.NamePattern().IsMatch(name))
        {
            // Infosec review of 3a, L-2: the name becomes part of a path.
            return AgentLoad.NotFound(name);
        }

        foreach (DefinitionRoot root in roots.Where(root => from is null || root.Kind == from))
        {
            // A root whose own folders are linked offers nothing, as in the list (infosec re-check, N-1): the next root is
            // tried, so a repository's linked .saffron cannot stop the user's own agents. A linked file is its problem.
            string file = Path.Combine(root.Path, AgentsFolder, name + ".md");
            if (HasLinkFrom(root.Path, Path.Combine(root.Path, AgentsFolder)))
            {
                continue;
            }

            if (File.Exists(file) || IsLink(file))
            {
                return await LoadFileAsync(roots, root, file, new ModelList(models), cancellationToken).ConfigureAwait(false);
            }
        }

        return AgentLoad.NotFound(name);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WorkflowListing>> ListWorkflowsAsync(
        IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken, Func<LoadedWorkflow, string?>? neverStarts = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        List<WorkflowListing> listings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (DefinitionRoot root in roots)
        {
            foreach (string file in WorkflowFiles(root))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (NotAName(name) is DefinitionProblem notAName)
                {
                    listings.Add(new WorkflowListing(notAName.File, root.Kind, null, null, WorkflowListingState.Problem, notAName));
                    continue;
                }

                if (!seen.Add(name))
                {
                    listings.Add(new WorkflowListing(name, root.Kind, null, null, WorkflowListingState.Hidden, null));
                    continue;
                }

                WorkflowLoad load = await LoadWorkflowFileAsync(roots, root, file, cancellationToken).ConfigureAwait(false);
                string? never = load.Workflow is { } loaded ? neverStarts?.Invoke(loaded) : null;
                WorkflowListingState state = never is not null ? WorkflowListingState.NeverStarts
                    : load.Workflow is not null ? WorkflowListingState.Ready
                    : load.NotYet ? WorkflowListingState.NotYet
                    : WorkflowListingState.Problem;
                listings.Add(new WorkflowListing(name, root.Kind, load.Title, load.Description, state, never is null ? load.Problem : new DefinitionProblem(name, null, never), load.Workflow?.Workflow.StepAgents(),
                    load.Workflow is { } ready ? MissingCommands(ready) : null,
                    load.Workflow is { } counted ? new WorkflowWalker(counted.Workflow).StepCount : 0));
            }
        }

        return listings;
    }

    /// <inheritdoc/>
    public Task<WorkflowLoad> LoadWorkflowAsync(IReadOnlyList<DefinitionRoot> roots, string file, CancellationToken cancellationToken) =>
        LoadWorkflowFromAsync(roots, file, from: null, cancellationToken);

    /// <inheritdoc/>
    public Task<WorkflowLoad> LoadWorkflowAsync(IReadOnlyList<DefinitionRoot> roots, string file, DefinitionRootKind from, CancellationToken cancellationToken) =>
        LoadWorkflowFromAsync(roots, file, from, cancellationToken);

    private async Task<WorkflowLoad> LoadWorkflowFromAsync(IReadOnlyList<DefinitionRoot> roots, string file, DefinitionRootKind? from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(file);
        if (!FrontMatter.NamePattern().IsMatch(file))
        {
            return WorkflowLoad.Refused(new DefinitionProblem(file, null, "No workflow of this name."));
        }

        foreach (DefinitionRoot root in roots.Where(root => from is null || root.Kind == from))
        {
            string path = Path.Combine(root.Path, WorkflowsFolder, file + WorkflowParser.Extension);
            if (HasLinkFrom(root.Path, Path.Combine(root.Path, WorkflowsFolder)))
            {
                continue;
            }

            if (File.Exists(path) || IsLink(path))
            {
                return await LoadWorkflowFileAsync(roots, root, path, cancellationToken).ConfigureAwait(false);
            }
        }

        return WorkflowLoad.Refused(new DefinitionProblem(file, null, "No workflow of this name."));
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

    /// <summary>
    /// Null for a file name that is a definition's name; otherwise the problem that lists it, under its name with each
    /// hidden character drawn as U+FFFD and cut to <see cref="ShownNameLength"/> (infosec L-1, feature 0015): the name is
    /// the folder owner's to choose, and the row and its reason show it.
    /// </summary>
    private static DefinitionProblem? NotAName(string name)
    {
        if (FrontMatter.NamePattern().IsMatch(name))
        {
            return null;
        }

        string shown = Text.HiddenCharacters.Replace(name);
        if (shown.Length > ShownNameLength)
        {
            shown = shown[..(char.IsHighSurrogate(shown[ShownNameLength - 1]) ? ShownNameLength - 1 : ShownNameLength)];
        }

        return new DefinitionProblem(shown, null, NotANameReason);
    }

    private static List<string> AgentFiles(DefinitionRoot root)
    {
        string folder = Path.Combine(root.Path, AgentsFolder);
        if (!Directory.Exists(folder) || HasLinkFrom(root.Path, folder))
        {
            return [];
        }

        return Directory.EnumerateFileSystemEntries(folder, "*.md", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static List<string> WorkflowFiles(DefinitionRoot root)
    {
        string folder = Path.Combine(root.Path, WorkflowsFolder);
        if (!Directory.Exists(folder) || HasLinkFrom(root.Path, folder))
        {
            return [];
        }

        return Directory.EnumerateFileSystemEntries(folder, "*" + WorkflowParser.Extension, SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// A workflow file and every agent it names (feature 0013, section 3). A workflow from every project's folder uses only
    /// every project's agents, so a repository cannot change what the user's own workflow runs (as an agent's skills,
    /// infosec review of 3a, M-2); a project's workflow finds the project's agents first.
    /// </summary>
    private async Task<WorkflowLoad> LoadWorkflowFileAsync(IReadOnlyList<DefinitionRoot> roots, DefinitionRoot root, string file, CancellationToken cancellationToken)
    {
        string shown = Shown(root, file);
        WorkflowDefinition? workflow = null;
        try
        {
            string folder = Path.Combine(root.Path, WorkflowsFolder);
            string? real = FolderPaths.Resolved(folder);
            if (HasLinkFrom(root.Path, file) || real is null || !IsWhereExpected(root.Path, folder, real))
            {
                throw new DefinitionFormatException(null, "The file, or a folder on its way, is a symlink.");
            }

            byte[] bytes = await ReadFileAsync(file, WorkflowParser.MaxBytes, cancellationToken, openRegular, inside: real).ConfigureAwait(false);
            workflow = OfItsText(() => WorkflowParser.Parse(yaml, Path.GetFileName(file), Decode(bytes)));
            if (WorkflowSupport.FirstNotRun(workflow) is { } notRun)
            {
                return new WorkflowLoad(null, workflow.Name, workflow.Description, new DefinitionProblem(shown, notRun.Line, WorkflowSupport.Reason(notRun)), NotYet: true)
                {
                    Told = ToldOf(root, shown, OfTheFile(notRun.Line, WorkflowSupport.Reason(notRun))),
                };
            }

            IReadOnlyList<DefinitionRoot> agentRoots = AgentRootsFor(root, roots);
            List<LoadedAgent> agents = [];
            foreach (string name in workflow.AgentNames())
            {
                AgentLoad agent = await LoadAgentAsync(agentRoots, name, cancellationToken).ConfigureAwait(false);
                if (agent.Agent is null)
                {
                    int line = workflow.AllBlocks().OfType<AgentBlock>().First(step => step.Agent == name).Line;
                    throw new DefinitionFormatException(line, $"The agent {name} cannot be used: {agent.Problem}")
                    {
                        Told = agent.Told is string told ? $"The agent {name} cannot be used: {told}" : OutsideTold("agent", name),
                    };
                }

                agents.Add(agent.Agent);
            }

            if (WorkflowSupport.HeadlineProblem(workflow, name => agents.FirstOrDefault(agent => agent.Agent.Name == name)?.Agent.Returns) is { } headline)
            {
                throw OfTheFile(headline.Line, headline.Message);
            }

            // Feature 0035, AC-4: a pull request's body is one field an earlier step returns, or the workflow does not load.
            if (WorkflowSupport.BodyFromProblem(workflow, name => agents.FirstOrDefault(agent => agent.Agent.Name == name)?.Agent.Returns) is { } bodyFrom)
            {
                throw OfTheFile(bodyFrom.Line, bodyFrom.Message);
            }

            (LoadedCommands? commands, Projects.ProjectCommandSet? effective, bool findsCommands) = await CommandsForAsync(roots, workflow, cancellationToken).ConfigureAwait(false);
            return new WorkflowLoad(
                new LoadedWorkflow(workflow, root.Kind, bytes, Hash(bytes), agents, commands) { ProjectCommands = effective, FindsCommands = findsCommands },
                workflow.Name, workflow.Description, null);
        }
        catch (DefinitionFormatException exception)
        {
            return new WorkflowLoad(null, workflow?.Name, workflow?.Description, new DefinitionProblem(shown, exception.Line, exception.Message)) { Told = ToldOf(root, shown, exception) };
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            DefinitionFormatException unread = new(null, CouldNotBeRead);
            return new WorkflowLoad(null, null, null, new DefinitionProblem(shown, null, unread.Message)) { Told = ToldOf(root, shown, unread) };
        }
    }

    /// <summary>
    /// The problem of a definition in <paramref name="root"/> as an agent may be told it (feature 0038, AC-8): nothing for one outside the
    /// project; for one in it, the exception's own words for an agent, or when it has none, one sentence that says nothing of why.
    /// </summary>
    private static string? ToldOf(DefinitionRoot root, string shown, DefinitionFormatException exception) =>
        root.Kind != DefinitionRootKind.Project ? null
            : exception.Told is string told ? new DefinitionProblem(shown, exception.Line, told).ToString()
            : new DefinitionProblem(shown, null, NotSimplyRead).ToString();

    /// <summary>A problem worded from the file's own text, or from the name and limits alone: an agent may be told it as it is.</summary>
    private static DefinitionFormatException OfTheFile(int? line, string message) => new(line, message) { Told = message };

    /// <summary>What <paramref name="read"/> makes of one file's text, whose problems quote that text alone, so that an agent may be told them.</summary>
    private static T OfItsText<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (DefinitionFormatException exception)
        {
            exception.Told ??= exception.Message;
            throw;
        }
    }

    /// <summary>What an agent is told of a definition outside the project that does not load (ADR 0082, point 7): its name, which the project's own file gives.</summary>
    private static string OutsideTold(string kind, string name) =>
        $"The {kind} {name}, outside this project, does not load; the user can see why on the Agents and skills screen.";

    /// <summary>
    /// The project's commands file when <paramref name="workflow"/> names a project command (feature 0016, section 6; AC-7), from
    /// the project's root whichever root the workflow is in, and the effective set with what Saffron keeps for the project
    /// (feature 0034, AC-3: the user's, the file's, an agent's, then the detected); both null when it names none. With no
    /// project, any project command is a problem (ADR 0064, point 4). A workflow that needs one no source gives, or that has no
    /// project, cannot run: the first such run step's line and the command are its problem. A file that is there and cannot be
    /// used is a problem whatever names it: it is never taken as no command.
    /// </summary>
    /// <remarks>
    /// Feature 0034, AC-8: a check the workflow needs and the project lacks is no problem while <c>command-finder</c> may still
    /// run for the project (<see cref="Projects.CommandFinder.MayRun"/>): the thread starts with it, and fails closed if it
    /// finds none. Once it has run and found none, the workflow is refused here as before.
    /// </remarks>
    private async Task<(LoadedCommands? File, Projects.ProjectCommandSet? Effective, bool FindsCommands)> CommandsForAsync(
        IReadOnlyList<DefinitionRoot> roots, WorkflowDefinition workflow, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> named = workflow.ProjectCommands();
        if (named.Count == 0)
        {
            return (null, null, false);
        }

        IReadOnlyList<string> required = workflow.RequiredProjectCommands();
        // The first step that needs the command, or for one only optional steps name, the first of those.
        int LineOf(string name) => workflow.AllBlocks().OfType<RunBlock>()
            .First(step => step.ProjectCommand == name && (!step.Optional || !required.Contains(name, StringComparer.Ordinal))).Line;
        // ADR 0064, point 4 (ADR 0058, point 6): with no project, optional or not, a project command is a problem.
        if (roots.FirstOrDefault(root => root.Kind == DefinitionRootKind.Project) is not DefinitionRoot project)
        {
            throw OfTheFile(LineOf(named[0]), $"Runs {RunBlock.ProjectCommandsPrefix}{named[0]}, and a thread with no project has no project commands.");
        }

        string first = named[0];
        LoadedCommands? commands;
        try
        {
            commands = await ReadCommandsAsync(project, cancellationToken).ConfigureAwait(false);
        }
        catch (DefinitionFormatException exception)
        {
            string where = exception.Line is int line ? string.Create(CultureInfo.InvariantCulture, $"line {line}: ") : string.Empty;
            string lead = $"Runs {RunBlock.ProjectCommandsPrefix}{first}, and this project's .saffron/{CommandsFile.FileName} can't be used: ";
            throw new DefinitionFormatException(LineOf(first), $"{lead}{where}{exception.Message}") { Told = exception.Told is string told ? lead + where + told : lead + NotSimplyRead };
        }

        Projects.StoredProjectCommands stored = project.StoredCommands ?? Projects.StoredProjectCommands.None;
        Projects.ProjectCommandSet effective = Projects.ProjectCommandSets.Effective(stored, commands);

        // Feature 0051, AC-8: it doesn't run while any part has a check. A root read with no store behind it (no stored commands) has no command-finder to run: refused as before.
        bool finds = project.StoredCommands is not null && !effective.AnyPartHasCheck && !effective.CheckIsLeftOut && Projects.CommandFinder.Applies(workflow, effective.Lines) && Projects.CommandFinder.MayRun(stored.State);
        if (required.FirstOrDefault(name => !effective.Lines.ContainsKey(name) && !(finds && name == StartingCheck.Command)) is string missing)
        {
            if (missing == StartingCheck.Command && WhyNoCheckRuns(effective) is string why)
            {
                throw OfTheFile(LineOf(missing), $"Runs {RunBlock.ProjectCommandsPrefix}{missing}, and {why}");
            }

            throw commands is null
                ? OfTheFile(LineOf(missing), $"Runs {RunBlock.ProjectCommandsPrefix}{missing}, and this project has no .saffron/{CommandsFile.FileName}.")
                : OfTheFile(LineOf(missing), $"Runs {RunBlock.ProjectCommandsPrefix}{missing}, which this project's .saffron/{CommandsFile.FileName} doesn't have.");
        }

        return (commands, effective, finds);
    }

    /// <summary>
    /// Why the project has no check for a workflow though a folder of it has one (feature 0051): the user left it out, or it is another folder's; null when no folder has.
    /// Neither a folder nor a line is named, since the reason is shown and told to agents.
    /// </summary>
    private static string? WhyNoCheckRuns(Projects.ProjectCommandSet set) =>
        set.EveryPartIsLeftOut ? "every folder is left out of this project's check in Settings."
        : set.CheckIsLeftOut ? "the top folder is left out of this project's check in Settings."
        : set.AnyPartHasCheck ? "this project's check is in another folder: for now a workflow runs the top folder's only."
        : null;

    /// <summary>
    /// The project's commands file in <paramref name="projectRoot"/> (its <c>.saffron</c> folder), for a thread to keep for
    /// Saffron's preamble (feature 0023, AC-6; infosec L-3): null when there is no file, or one that cannot be read or used:
    /// the list is advice, and a workflow that runs one reports its own problem.
    /// </summary>
    public async Task<LoadedCommands?> ProjectCommandsFileAsync(string projectRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectRoot);
        try
        {
            return await ReadCommandsAsync(new DefinitionRoot(DefinitionRootKind.Project, projectRoot), cancellationToken).ConfigureAwait(false);
        }
        catch (DefinitionFormatException)
        {
            return null;
        }
    }

    /// <summary>The same file for the user's own page (feature 0047, D-S8): what could be read, or why it couldn't.</summary>
    internal async Task<Projects.CommandsFileRead> ProjectCommandsForUserAsync(string projectRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectRoot);
        try
        {
            return new Projects.CommandsFileRead(await ReadCommandsAsync(new DefinitionRoot(DefinitionRootKind.Project, projectRoot), cancellationToken).ConfigureAwait(false), Problem: null);
        }
        catch (DefinitionFormatException exception)
        {
            return new Projects.CommandsFileRead(null, exception.Message);
        }
    }

    /// <summary>Why the commands file in <paramref name="project"/> cannot be used, as an agent may be told it, or null when it can (feature 0038, AC-5 and AC-8).</summary>
    internal async Task<string?> CommandsProblemAsync(DefinitionRoot project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        string shown = Shown(project, Path.Combine(project.Path, CommandsFile.FileName));
        try
        {
            return await ReadCommandsAsync(project, cancellationToken).ConfigureAwait(false) is null ? ToldOf(project, shown, new DefinitionFormatException(CouldNotBeRead)) : null;
        }
        catch (DefinitionFormatException exception)
        {
            return ToldOf(project, shown, exception);
        }
    }

    /// <summary>The optional commands a ready workflow names that the project lacks, each once, in file order (ADR 0064); null for none.</summary>
    private static List<string>? MissingCommands(LoadedWorkflow workflow)
    {
        List<string> missing = [.. workflow.Workflow.ProjectCommands().Where(name => workflow.ProjectCommands?.Lines.ContainsKey(name) != true)];
        return missing.Count == 0 ? null : missing;
    }

    /// <summary>
    /// The project's commands file, or null only when it is not there at all (infosec of 697f054, L-2): no <c>.saffron</c>
    /// folder, or no entry of that name in it. A linked <c>.saffron</c>, a folder that cannot be read, a link, a dangling link
    /// or a folder in the file's place is a problem, never taken as no command.
    /// </summary>
    private async Task<LoadedCommands?> ReadCommandsAsync(DefinitionRoot project, CancellationToken cancellationToken)
    {
        string folder = Path.TrimEndingDirectorySeparator(project.Path);
        if (!HasEntry(Path.GetDirectoryName(folder)!, Path.GetFileName(folder)))
        {
            return null;
        }

        if (IsLink(folder))
        {
            throw new DefinitionFormatException(null, "The file, or a folder on its way, is a symlink.");
        }

        if (!HasEntry(folder, CommandsFile.FileName))
        {
            return null;
        }

        string path = Path.Combine(folder, CommandsFile.FileName);
        try
        {
            string? real = FolderPaths.Resolved(folder);
            if (HasLinkFrom(folder, path) || real is null || !IsWhereExpected(folder, folder, real))
            {
                throw new DefinitionFormatException(null, "The file, or a folder on its way, is a symlink.");
            }

            byte[] bytes = await ReadFileAsync(path, CommandsFile.MaxBytes, cancellationToken, openRegular, inside: real).ConfigureAwait(false);
            return new LoadedCommands(bytes, Hash(bytes), OfItsText(() => CommandsFile.Parse(yaml, Decode(bytes))));
        }
        catch (IOException)
        {
            throw new DefinitionFormatException(null, CouldNotBeRead);
        }
        catch (UnauthorizedAccessException)
        {
            throw new DefinitionFormatException(null, CouldNotBeRead);
        }
    }

    /// <summary>Whether <paramref name="folder"/> has an entry named <paramref name="name"/>, of any kind; a folder that cannot be read is a problem.</summary>
    internal static bool HasEntry(string folder, string name)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder, name, ExactName).Any();
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            throw new DefinitionFormatException(null, "The folder could not be read.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new DefinitionFormatException(null, "The folder could not be read.");
        }
    }

    /// <summary>One entry by its exact name: no wildcards, case as written, nothing passed over.</summary>
    private static readonly EnumerationOptions ExactName = new()
    {
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseSensitive,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
    };

    private async Task<AgentLoad> LoadFileAsync(IReadOnlyList<DefinitionRoot> roots, DefinitionRoot root, string file, ModelList modelList, CancellationToken cancellationToken)
    {
        string shown = Shown(root, file);
        string? description = null;
        try
        {
            if (HasLinkFrom(root.Path, file))
            {
                throw new DefinitionFormatException(null, "The file, or a folder on its way, is a symlink.");
            }

            // Infosec 3e step 2, M-2: the file as opened must be in the real agents folder (a swap for a link after the look is refused).
            string agents = FolderPaths.Resolved(Path.Combine(root.Path, AgentsFolder)) ?? throw new DefinitionFormatException(null, "The agents folder cannot be read.");
            if (!IsWhereExpected(root.Path, Path.Combine(root.Path, AgentsFolder), agents))
            {
                throw new DefinitionFormatException(null, "The file, or a folder on its way, is a symlink.");
            }

            byte[] bytes = await ReadFileAsync(file, MaxAgentBytes, cancellationToken, openRegular, inside: agents).ConfigureAwait(false);
            AgentDefinition agent = OfItsText(() => AgentParser.Parse(yaml, Path.GetFileName(file), Decode(bytes)));
            description = agent.Description;
            if (agent.Model is string model && await modelList.ProblemWithAsync(model, cancellationToken).ConfigureAwait(false) is string modelProblem)
            {
                // Feature 0007, section 1.2 (infosec review of 3a, L-1).
                throw OfTheFile(agent.ModelLine, modelProblem);
            }

            OfItsText(() =>
            {
                AgentParser.CheckWritesReadable(agent);
                AgentParser.CheckSkillsReadable(agent);
                return agent;
            });

            // Infosec review of 3a, M-2: an agent from every project's folder carries only every project's skills, so a
            // repository cannot change what the user's own agent reads. A project's agent finds the project's first.
            IReadOnlyList<DefinitionRoot> skillRoots = SkillRootsFor(root, roots);
            List<LoadedSkill> skills = [];
            for (int index = 0; index < agent.Skills.Count; index++)
            {
                string skill = agent.Skills[index];
                int? line = index < agent.SkillLines.Count ? agent.SkillLines[index] : agent.SkillsLine;
                LoadedSkill? loaded;
                try
                {
                    loaded = await LoadSkillAsync(skillRoots, skill, cancellationToken).ConfigureAwait(false);
                }
                catch (DefinitionFormatException exception) when (exception.Data["root"] is not DefinitionRootKind.Project)
                {
                    // Feature 0038, AC-8: the skill's own file and line are the app's to show; an agent is told the line that lists it.
                    exception.Data["told"] = new DefinitionProblem(shown, line, OutsideTold("skill", skill)).ToString();
                    throw;
                }

                skills.Add(loaded ?? throw OfTheFile(line, $"The skill {skill} is not in this project's or every project's skills."));
            }

            return new AgentLoad(new LoadedAgent(agent, root.Kind, bytes, Hash(bytes), skills), description, null);
        }
        catch (DefinitionFormatException exception)
        {
            string named = exception.Data["file"] as string ?? shown;
            return new AgentLoad(null, description, new DefinitionProblem(named, exception.Line, exception.Message))
            {
                Told = root.Kind != DefinitionRootKind.Project ? null : exception.Data["told"] as string ?? ToldOf(root, named, exception),
            };
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            DefinitionFormatException unread = new(null, CouldNotBeRead);
            return new AgentLoad(null, description, new DefinitionProblem(shown, null, unread.Message)) { Told = ToldOf(root, shown, unread) };
        }
    }

    /// <summary>
    /// The roots a workflow in <paramref name="root"/> finds its agents in (feature 0013, section 3): a project's workflow, every
    /// root, the project's first; a home or Saffron workflow, home then Saffron's (feature 0016, section 9), never the
    /// project's, so a repository cannot change what the user's own or Saffron's workflow runs (infosec review of 3a, M-2).
    /// </summary>
    internal static IReadOnlyList<DefinitionRoot> AgentRootsFor(DefinitionRoot root, IReadOnlyList<DefinitionRoot> roots) =>
        root.Kind == DefinitionRootKind.Project ? roots : [.. roots.Where(candidate => candidate.Kind != DefinitionRootKind.Project)];

    /// <summary>
    /// The roots an agent in <paramref name="root"/> finds its skills in (ADR 0062, point 2): a project's agent, the project's,
    /// then home, then Saffron's own; a home or Saffron agent, home then Saffron's own, never the project's, so a repository
    /// cannot change what the user's own or Saffron's agent reads (infosec review of 3a, M-2). The first root with the name wins.
    /// </summary>
    internal static IReadOnlyList<DefinitionRoot> SkillRootsFor(DefinitionRoot root, IReadOnlyList<DefinitionRoot> roots) =>
        root.Kind == DefinitionRootKind.Project ? roots : [.. roots.Where(candidate => candidate.Kind != DefinitionRootKind.Project)];

    /// <summary>
    /// The provider's model aliases, read once per listing or load, and only when an agent names a model (review of the
    /// 0001 fixes, item 3). A list that cannot be read is a problem on each <c>model:</c> line, never an exception out of
    /// the store; a cancelled read is cancelled.
    /// </summary>
    private sealed class ModelList(Func<CancellationToken, Task<IReadOnlyCollection<string>>>? source)
    {
        private IReadOnlyCollection<string>? _aliases;
        private bool _unreadable;

        /// <summary>Why <paramref name="model"/> cannot be used, or null when it can (or nothing is checked).</summary>
        public async Task<string?> ProblemWithAsync(string model, CancellationToken cancellationToken)
        {
            if (source is null)
            {
                return null;
            }

            if (_aliases is null && !_unreadable)
            {
                try
                {
                    _aliases = await source(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
#pragma warning disable CA1031 // Whatever the provider throws (its CLI missing, not yet checked, a script refused), every agent without a model still loads.
                catch (Exception)
#pragma warning restore CA1031
                {
                    _unreadable = true;
                }
            }

            return _unreadable
                ? $"Saffron couldn't get this provider's models, so it can't check {model}."
                : _aliases!.Contains(model, StringComparer.Ordinal)
                    ? null
                    : $"This provider doesn't offer the model {model}.";
        }
    }

    /// <summary>
    /// The skill <paramref name="name"/> from <paramref name="root"/> alone, or null when it is not there or cannot be used (feature
    /// 0038, AC-3: the built-in assistant's skills come only from Saffron's own root).
    /// </summary>
    public async Task<LoadedSkill?> LoadSkillFromAsync(DefinitionRoot root, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        try
        {
            return await LoadSkillAsync([root], name, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is DefinitionFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Why the skill <paramref name="name"/> in the project's <paramref name="root"/> cannot be used, as an agent may be told it, or null
    /// when it can (feature 0038, AC-5 and AC-8): as a thread that lists it would load it, its whole folder.
    /// </summary>
    internal async Task<string?> SkillProblemAsync(DefinitionRoot root, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        string shown = Shown(root, Path.Combine(root.Path, SkillsFolder, name, SkillParser.FileName));
        try
        {
            return await LoadSkillAsync([root], name, cancellationToken).ConfigureAwait(false) is null ? ToldOf(root, shown, OfTheFile(null, "No skill of this name.")) : null;
        }
        catch (DefinitionFormatException exception)
        {
            return ToldOf(root, shown, exception);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return ToldOf(root, shown, new DefinitionFormatException(CouldNotBeRead));
        }
    }

    private async Task<LoadedSkill?> LoadSkillAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken)
    {
        foreach (DefinitionRoot root in roots)
        {
            string folder = Path.Combine(root.Path, SkillsFolder, name);
            bool linked = HasLinkFrom(root.Path, folder);
            if (!Directory.Exists(folder) && !linked)
            {
                continue;
            }

            string shown = Shown(root, Path.Combine(folder, SkillParser.FileName));
            try
            {
                if (linked)
                {
                    throw new DefinitionFormatException(null, "The skill's folder, or a folder on its way, is a symlink.");
                }

                List<SkillFile> files = await ReadSkillFilesAsync(folder, cancellationToken, openRegular, root: root.Path).ConfigureAwait(false);
                SkillFile skillFile = files.Find(file => file.Path == SkillParser.FileName)
                    ?? throw OfTheFile(null, "The skill's folder has no SKILL.md.");
                SkillDefinition skill = OfItsText(() => SkillParser.Parse(yaml, name, Decode(skillFile.Bytes)));
                return new LoadedSkill(skill, root.Kind, files, ManifestHash(files));
            }
            catch (DefinitionFormatException exception)
            {
                exception.Data["file"] = shown;
                exception.Data["root"] = root.Kind;
                throw;
            }
        }

        return null;
    }

    /// <summary>
    /// The skill's files, walked one folder at a time so that no link is ever entered (infosec review of 3a, L-5): a link
    /// anywhere is refused before anything under it is read. What is never part of a skill (Saffron's temporary files and
    /// a git folder, <see cref="SkillFolderFiles.IsLeftOut"/>; infosec 3e, L-1 and M-2) is skipped, never entered, and its
    /// path added to <paramref name="leftOut"/>, so whatever loads, copies or imports a skill leaves it behind alike.
    /// </summary>
    /// <summary>
    /// True when <paramref name="real"/>, a folder's resolved place, is still where <paramref name="folder"/> lies under
    /// <paramref name="root"/>: a parent swapped for a link between the link check and the resolve moves it, and is refused
    /// (infosec confirmation of 3e step 2, C-1).
    /// </summary>
    internal static bool IsWhereExpected(string root, string folder, string real) =>
        FolderPaths.Resolved(root) is string realRoot
        && string.Equals(Path.GetRelativePath(realRoot, real), Path.GetRelativePath(root, folder), StringComparison.Ordinal);

    /// <summary>The folders on the way to a skill's file, <c>a</c> and <c>a/b</c> for <c>a/b/c.md</c>: what it adds to those the skill may have.</summary>
    internal static IEnumerable<string> FoldersOf(string relative)
    {
        for (int slash = relative.IndexOf('/', StringComparison.Ordinal); slash >= 0; slash = relative.IndexOf('/', slash + 1))
        {
            yield return relative[..slash];
        }
    }

    /// <param name="folders">Given each folder in the skill, an empty one too: those <see cref="MaxSkillFolders"/> counts.</param>
    internal static async Task<List<SkillFile>> ReadSkillFilesAsync(string folder, CancellationToken cancellationToken, Func<string, string, FileOpening>? openRegular = null, List<string>? leftOut = null, string? root = null, List<string>? folders = null)
    {
        // The folder itself is never a link, and its real place is fixed before the walk, so every file is opened inside the
        // folder whose entries were checked (infosec re-check of 3e step 2, M-1 and L-1).
        if (IsLink(folder))
        {
            throw new DefinitionFormatException(null, "The skill's folder is a symlink.");
        }

        string real = FolderPaths.Resolved(folder) ?? throw new DefinitionFormatException(null, "The skill's folder cannot be read.");
        if (root is not null && !IsWhereExpected(root, folder, real))
        {
            throw new DefinitionFormatException(null, "The skill's folder, or a folder on its way, is a symlink.");
        }

        List<SkillFile> files = [];
        long total = 0;
        Stack<(string Folder, int Depth)> pending = new([(real, 0)]);
        List<string> found = [];
        int walked = 0;
        while (pending.TryPop(out (string Folder, int Depth) next))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(next.Folder, "*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(real, entry).Replace(Path.DirectorySeparatorChar, '/');
                if (SkillFolderFiles.IsLeftOut(Path.GetFileName(entry)))
                {
                    leftOut?.Add(relative);
                    continue;
                }

                if (IsLink(entry))
                {
                    throw new DefinitionFormatException(null, $"The skill has a symlink, {relative}.");
                }

                if (Directory.Exists(entry))
                {
                    if (next.Depth + 1 > MaxSkillDepth)
                    {
                        throw OfTheFile(null, $"The skill has folders more than {MaxSkillDepth} deep.");
                    }

                    if (++walked > MaxSkillFolders)
                    {
                        throw OfTheFile(null, $"The skill has more than {MaxSkillFolders} folders.");
                    }

                    folders?.Add(relative);
                    pending.Push((entry, next.Depth + 1));
                    continue;
                }

                found.Add(entry);
                if (found.Count > MaxSkillFiles)
                {
                    throw OfTheFile(null, $"The skill has more than {MaxSkillFiles} files.");
                }
            }
        }

        // Infosec 3e step 2, M-2: each file as opened must be in the skill's real folder, so a file a command swaps for a link
        // after the walk (or after the look just before the open) is refused, never read through.
        foreach (string entry in found.Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(real, entry).Replace(Path.DirectorySeparatorChar, '/');

            byte[] bytes = await ReadFileAsync(entry, MaxSkillBytes, cancellationToken, openRegular, inside: real).ConfigureAwait(false);
            total += bytes.Length;
            if (total > MaxSkillBytes)
            {
                throw OfTheFile(null, $"The skill is larger than {MaxSkillBytes / (1024 * 1024)} MiB.");
            }

            files.Add(new SkillFile(relative, bytes, Hash(bytes)));
        }

        return files;
    }

    /// <summary>
    /// The file's bytes, at most <paramref name="maxBytes"/>: a link is refused, and so is anything
    /// <paramref name="openRegular"/> does not open as a regular file (a pipe would block the read for good; infosec 3c, L-2):
    /// it looks at the file it has opened, following no link out of the folder and never waiting, so nothing put in the
    /// file's place after a look is waited on or read.
    /// The read stops one byte past the limit, so a file that grows after its size was looked at is still refused. With
    /// <paramref name="inside"/>, the file as opened must be inside that folder, both really (infosec 3e, M-1). With <paramref name="onlyName"/>
    /// one that has another name too, or may have, is refused: a write through that one is told to nobody who watches this.
    /// </summary>
    internal static async Task<byte[]> ReadFileAsync(string file, int maxBytes, CancellationToken cancellationToken, Func<string, string, FileOpening>? openRegular = null, string? inside = null, bool onlyName = false)
    {
        if (IsLink(file))
        {
            throw new DefinitionFormatException(null, "The file is a symlink.");
        }

        await using FileStream stream = Opened(file, openRegular, inside, onlyName);
        if (inside is not null && !SkillFileWriter.OpenedInside(stream.SafeFileHandle, file, inside))
        {
            // A folder on the way was swapped for a link after it was checked (infosec 3e, M-1): the file opened is elsewhere.
            throw new DefinitionFormatException(null, NotInside);
        }

        long length = stream.Length;
        if (length > maxBytes)
        {
            throw OfTheFile(null, $"The file is larger than {maxBytes / 1024} KiB.");
        }

        byte[] buffer = new byte[Math.Min(maxBytes, (int)length) + 1];
        int read = 0;
        while (true)
        {
            if (read == buffer.Length)
            {
                if (buffer.Length > maxBytes)
                {
                    throw OfTheFile(null, $"The file is larger than {maxBytes / 1024} KiB.");
                }

                Array.Resize(ref buffer, Math.Min(maxBytes + 1, buffer.Length * 2));
            }

            int count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        return read == buffer.Length ? buffer : buffer[..read];
    }

    /// <summary>The file open for reading: through <paramref name="openRegular"/> from its real folder, or as any file where there is none.</summary>
    private static FileStream Opened(string file, Func<string, string, FileOpening>? openRegular, string? inside, bool onlyName)
    {
        if (openRegular is null)
        {
            if (onlyName)
            {
                throw new DefinitionFormatException(null, "Whether the file has a second name can't be told on this system, so it isn't used.");
            }

            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.Asynchronous);
        }

        string parent = FolderPaths.Resolved(Path.GetDirectoryName(file)!) ?? throw new DirectoryNotFoundException();
        string from = inside ?? parent;
        string relative = Path.GetRelativePath(from, Path.Combine(parent, Path.GetFileName(file)));
        if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar)[0] == "..")
        {
            throw new DefinitionFormatException(null, NotInside);
        }

        FileOpening opening = openRegular(from, relative);
        if (onlyName && opening is { Handle: { } other, Links: not 1 })
        {
            other.Dispose();
            throw new DefinitionFormatException(null, "The file has a second name somewhere (a hard link), so it can be changed from there.");
        }

        return opening switch
        {
            { Handle: { } handle } => new FileStream(handle, FileAccess.Read, bufferSize: 1),
            { Refusal: FileOpenRefusal.Missing } => throw new FileNotFoundException(),
            { Refusal: FileOpenRefusal.NotAllowed } => throw new UnauthorizedAccessException(),
            { Refusal: FileOpenRefusal.Outside } => throw new DefinitionFormatException(null, NotInside),
            _ => throw new DefinitionFormatException(null, NotRegular),
        };
    }

    internal static string Decode(byte[] bytes)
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

    internal static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    /// <summary>
    /// Whether the root folder itself, or any part of <paramref name="path"/> below it, is a link (infosec review of 3a,
    /// M-1): a repository's <c>.saffron</c>, <c>agents</c> or <c>skills</c> pointing elsewhere is never followed. What is
    /// above the root (the project folder and its parents) is the user's own and may be linked.
    /// </summary>
    internal static bool HasLinkFrom(string root, string path)
    {
        string current = Path.TrimEndingDirectorySeparator(root);
        if (IsLink(current))
        {
            return true;
        }

        foreach (string part in Path.GetRelativePath(current, path).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..")
            {
                return true;
            }

            current = Path.Combine(current, part);
            if (IsLink(current))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The file as a problem names it: relative to its root, with the root's own name in front.</summary>
    private static string Shown(DefinitionRoot root, string file) =>
        Path.Combine(ShownRoot(root), Path.GetRelativePath(root.Path, file)).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>A root as a problem names it: its folder's name, or "Saffron" for Saffron's own, wherever the app is installed.</summary>
    public static string ShownRoot(DefinitionRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return root.Kind == DefinitionRootKind.Saffron ? SaffronRootName : Path.GetFileName(Path.TrimEndingDirectorySeparator(root.Path));
    }

    /// <summary>How Saffron's own root is named in a shown path and a problem (feature 0016, section 9).</summary>
    public const string SaffronRootName = "Saffron";
}

/// <summary>Agents and skills as files (proposal 0001, section 7: one store with a list of roots, project first).</summary>
public interface IDefinitionStore
{
    /// <summary>Every agent in the roots: ready, hidden by the project's, or with its problem (AC-1, AC-7, AC-8).</summary>
    Task<IReadOnlyList<AgentListing>> ListAgentsAsync(IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken);

    /// <summary>The agent <paramref name="name"/> from the first root that has it, with its skills, or its problem.</summary>
    Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, CancellationToken cancellationToken);

    /// <summary>
    /// The agent <paramref name="name"/> from the root of kind <paramref name="from"/> only, as the user chose it (review
    /// 0001, 3a m-2); its skills are found as for <see cref="LoadAgentAsync(IReadOnlyList{DefinitionRoot}, string, CancellationToken)"/>.
    /// </summary>
    Task<AgentLoad> LoadAgentAsync(IReadOnlyList<DefinitionRoot> roots, string name, DefinitionRootKind from, CancellationToken cancellationToken);

    /// <summary>Every workflow in the roots (feature 0013, AC-1 to AC-3): ready, hidden by the project's, not run yet, or with its problem.</summary>
    /// <param name="neverStarts">The start's own rule (DQ-284): why no task could start a workflow that loads, or null. Left out, none is asked.</param>
    Task<IReadOnlyList<WorkflowListing>> ListWorkflowsAsync(
        IReadOnlyList<DefinitionRoot> roots, CancellationToken cancellationToken, Func<LoadedWorkflow, string?>? neverStarts = null);

    /// <summary>The workflow file <paramref name="file"/> (without <c>.yml</c>) from the first root that has it, with every agent it names, or its problem.</summary>
    Task<WorkflowLoad> LoadWorkflowAsync(IReadOnlyList<DefinitionRoot> roots, string file, CancellationToken cancellationToken);

    /// <summary>
    /// The workflow file <paramref name="file"/> from the root of kind <paramref name="from"/> only, as the user chose it; its
    /// agents are found as for the overload above, and a project command in the project's root (feature 0016, section 6).
    /// </summary>
    Task<WorkflowLoad> LoadWorkflowAsync(IReadOnlyList<DefinitionRoot> roots, string file, DefinitionRootKind from, CancellationToken cancellationToken);
}

/// <summary>An agent loaded, or why it could not be. <see cref="Description"/> is set when the file was read that far.</summary>
public sealed record AgentLoad(LoadedAgent? Agent, string? Description, DefinitionProblem? Problem)
{
    /// <summary>
    /// The problem as an agent may be told it (feature 0038, AC-8): with nothing from a file outside the project, for an agent of the
    /// user's own or Saffron's own root that is nothing at all. Null unless the loader says otherwise.
    /// </summary>
    public string? Told { get; init; }

    /// <summary>No such agent: the problem quotes only the name it was asked for.</summary>
    internal static AgentLoad NotFound(string name)
    {
        DefinitionProblem problem = new(name, null, "No agent of this name.");
        return new AgentLoad(null, null, problem) { Told = problem.ToString() };
    }
}

/// <summary>A workflow loaded, or why it could not be. <see cref="Title"/> and <see cref="Description"/> are set when the file parsed.</summary>
/// <param name="NotYet">The file is valid and uses a block this build does not run yet (feature 0013, AC-3).</param>
public sealed record WorkflowLoad(LoadedWorkflow? Workflow, string? Title, string? Description, DefinitionProblem? Problem, bool NotYet = false)
{
    /// <summary>The problem as an agent may be told it (feature 0038, AC-8), as <see cref="AgentLoad.Told"/>. Null unless the loader says otherwise.</summary>
    public string? Told { get; init; }

    public static WorkflowLoad Refused(DefinitionProblem problem) => new(null, null, null, problem);
}
