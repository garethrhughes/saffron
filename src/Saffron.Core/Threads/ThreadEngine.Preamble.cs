using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0023, AC-6 and AC-9: what Saffron's preamble is told beyond a step's place. The commands are the thread's own copy,
/// taken when it started (feature 0034, AC-4); the preamble itself is never stored, shown or logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>
    /// The project's named commands as the thread took them when it started (<see cref="ThreadEntry.ProjectCommands"/>), and a
    /// failed starting check's output once the user carried on past it; and the sites commands may reach as the turn starts (feature 0049, AC-8).
    /// </summary>
    private PreambleContext PreambleContextOf(ThreadEntry entry)
    {
        IReadOnlyList<string> tools = GrantedFor(entry);
        lock (entry.Gate)
        {
            return new PreambleContext([], entry.Workflow?.CheckFailedBefore())
            {
                Commands = [.. entry.CommandSet.All.Where(Projects.ProjectCommandSet.IsListed).Select(command => new PreambleCommand(command.Folder, command.Name, command.Line))],
                KeepsRepositories = KeepsRepositories(entry),
                Sites = Registries?.Current ?? [],
                CheckerAnswers = entry.Checker is not null,
                RunsCommands = tools.Contains(ScratchpadPolicy.CommandTool, StringComparer.Ordinal),
                ChangesFiles = ScratchpadPolicy.ChangesFiles(tools),
            };
        }
    }
}
