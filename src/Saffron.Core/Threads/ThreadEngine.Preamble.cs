using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0023, AC-6 and AC-9: what Saffron's preamble is told beyond a step's place. The commands are the thread's own copy,
/// taken when it started; the preamble itself is never stored, shown or logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>
    /// The project's named commands as the thread took them when it started (<see cref="ThreadEntry.ProjectCommands"/>), and a
    /// failed starting check's output once the user carried on past it.
    /// </summary>
    private static PreambleContext PreambleContextOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return new PreambleContext([.. entry.ProjectCommands], entry.Workflow?.CheckFailedBefore());
        }
    }

    /// <summary>
    /// The project's commands file for a thread being started that its workflow copy does not already hold: null for a
    /// Scratchpad thread, a project with none, or one that cannot be read (the list is advice).
    /// </summary>
    private async Task<LoadedCommands?> CommandsAtStartAsync(string? projectId, WorkflowCopyRecord? workflowCopy, CancellationToken cancellationToken)
    {
        if (workflowCopy?.Commands is not null || projectId is null || projects.Find(projectId) is not { } project)
        {
            return null;
        }

        return await Definitions.ProjectCommandsFileAsync(Path.Combine(project.Path, AppIdentity.ProjectFolderName), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A loaded thread's commands from its stored copy; none when it took none or the copy no longer reads.</summary>
    private async Task<IReadOnlyDictionary<string, string>> StoredCommandsAsync(string threadId, CancellationToken cancellationToken)
    {
        if (await store.ReadThreadCommandsAsync(threadId, cancellationToken).ConfigureAwait(false) is not DefinitionFileCopy file)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            return CommandsFile.Parse(yaml, Encoding.UTF8.GetString(file.Bytes));
        }
        catch (DefinitionFormatException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
