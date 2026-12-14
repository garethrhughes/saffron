using Saffron.Contracts.Hosting;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0023, AC-6 and AC-9: what Saffron's preamble is told beyond a step's place. Read for each turn and never stored,
/// shown or logged, as the rest of the preamble.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>
    /// The project's named commands (the thread's copy where its workflow holds one, as its run steps run; else the project's
    /// file as it is now), and a failed starting check's output once the user carried on past it.
    /// </summary>
    private async Task<PreambleContext> PreambleContextAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string>? commands;
        string? failedBefore;
        lock (entry.Gate)
        {
            commands = entry.Workflow is { Commands.Count: > 0 } workflow ? workflow.Commands : null;
            failedBefore = entry.Workflow?.CheckFailedBefore();
        }

        if (commands is null && entry.ProjectId is string projectId && projects.Find(projectId) is { } project)
        {
            commands = await Definitions.ProjectCommandsAsync(Path.Combine(project.Path, AppIdentity.ProjectFolderName), cancellationToken).ConfigureAwait(false);
        }

        return new PreambleContext([.. commands ?? new Dictionary<string, string>(StringComparer.Ordinal)], failedBefore);
    }
}
