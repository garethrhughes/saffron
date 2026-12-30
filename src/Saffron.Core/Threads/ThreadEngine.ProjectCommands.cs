using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0034, AC-2 to AC-4 (ADR 0074 points 4, 5 and 8): a thread's start in a project detects again when the project's
/// marker files changed, and takes the effective set of the project's commands, each with its source and acceptance; a
/// loaded thread reads only that copy. No line is logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>A thread's copy of its project's commands, or null for a thread not in the catalog.</summary>
    internal ProjectCommandSet? ProjectCommandsOf(ThreadId thread)
    {
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return null;
        }

        lock (entry.Gate)
        {
            return entry.CommandSet;
        }
    }

    /// <summary>The commands file of the project in <paramref name="folder"/>, for Settings (feature 0047, D-S8).</summary>
    internal Task<CommandsFileRead> ReadCommandsFileAsync(string folder, CancellationToken cancellationToken) =>
        Definitions.ProjectCommandsForUserAsync(Path.Combine(folder, AppIdentity.ProjectFolderName), cancellationToken);

    /// <summary>AC-2: the project's commands brought up to date before a thread in it starts: detected again if its marker files changed.</summary>
    private async Task RefreshProjectCommandsAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        if (source is ProjectSource project && projects.Find(project.ProjectId) is ProjectRecord record && projects.IsAvailable(record))
        {
            await projects.RefreshCommandsAsync(record, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// AC-3 and AC-4: the set a thread being started takes: none for a Scratchpad thread; otherwise the user's, the project's
    /// file (as the workflow read it, or read now), an agent's and the detected, by name, from what the start read.
    /// </summary>
    private async Task<(ProjectCommandSet Set, LoadedCommands? File)> CommandSetAtStartAsync(string? projectId, LoadedWorkflow? workflow, CancellationToken cancellationToken)
    {
        if (projectId is null || projects.Find(projectId) is not ProjectRecord project)
        {
            return (ProjectCommandSet.Empty, null);
        }

        if (workflow?.ProjectCommands is ProjectCommandSet loaded)
        {
            // The set the workflow was checked against is the one it runs.
            return (loaded, workflow.Commands);
        }

        LoadedCommands? file = await Definitions.ProjectCommandsFileAsync(Path.Combine(project.Path, AppIdentity.ProjectFolderName), cancellationToken).ConfigureAwait(false);
        return (ProjectCommandSets.Effective(projects.StoredCommands(projectId), file), file);
    }

    /// <summary>
    /// AC-4: a loaded thread's set from its copy. A thread stored before feature 0034 holds only the file: every command in it is
    /// the repository's, accepted only when the file's hash is now the project's accepted one. It never fails to load.
    /// </summary>
    private async Task<ProjectCommandSet> StoredCommandSetAsync(ThreadRecord record, WorkflowThreadRecord? workflow, CancellationToken cancellationToken)
    {
        DefinitionFileCopy? file = workflow?.Copy.Commands ?? await store.ReadThreadCommandsAsync(record.Id, cancellationToken).ConfigureAwait(false);
        if (await store.ReadThreadProjectCommandsAsync(record.Id, cancellationToken).ConfigureAwait(false) is IReadOnlyList<ProjectCommand> copy)
        {
            return new ProjectCommandSet(copy, file, await store.ReadThreadProjectPartsAsync(record.Id, cancellationToken).ConfigureAwait(false));
        }

        if (file is null)
        {
            return ProjectCommandSet.Empty;
        }

        IReadOnlyDictionary<string, string> commands;
        try
        {
            commands = CommandsFile.Parse(yaml, Encoding.UTF8.GetString(file.Bytes));
        }
        catch (DefinitionFormatException)
        {
            commands = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        string? accepted = record.ProjectId is string projectId
            ? (await store.ReadProjectCommandsAsync(projectId, cancellationToken).ConfigureAwait(false)).State.AcceptedFileSha256
            : null;
        return ProjectCommandSets.FromFileOnly(commands, file, accepted);
    }

    /// <summary>
    /// AC-6: a run step's project command, when the thread lists it (<see cref="ProjectCommandSet.IsListed"/>): only that one can
    /// be offered Allow for this thread. Null for a command written in the workflow, or one not listed.
    /// </summary>
    private static ProjectCommand? ListedByName(ThreadEntry entry, string? name, string folder)
    {
        if (name is null)
        {
            return null;
        }

        lock (entry.Gate)
        {
            return (folder.Length == 0 ? entry.CommandSet.Find(name) : entry.CommandSet.All.FirstOrDefault(listed => listed.Name == name && listed.Folder == folder)) is ProjectCommand command && ProjectCommandSet.IsListed(command) ? command : null;
        }
    }
}
