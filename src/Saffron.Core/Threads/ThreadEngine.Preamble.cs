namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0023, AC-6 and AC-9: what Saffron's preamble is told beyond a step's place. The commands are the thread's own copy,
/// taken when it started (feature 0034, AC-4); the preamble itself is never stored, shown or logged.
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
            return new PreambleContext([.. entry.ProjectCommands], entry.Workflow?.CheckFailedBefore()) { KeepsRepositories = KeepsRepositories(entry), CheckerAnswers = entry.Checker is not null };
        }
    }
}
