namespace Saffron.Core.Commands;

/// <summary>
/// What is fixed for commands on one platform (feature 0054, D-1), given by its sandbox (<see cref="ICommandSandbox.Platform"/>). The search
/// path is made of the folders <see cref="Permissions.SystemPrograms"/> trusts a program by, so the two cannot drift apart.
/// </summary>
/// <param name="AheadOfSystem">Folders searched before the system's, whose programs are not the system's own.</param>
/// <param name="SystemFolders">The folders of the system's own programs, in the order they are searched.</param>
/// <param name="SignalReset">
/// The words that start a program with its signals at their default (ADR 0079; issue #34): the program and its arguments go after them. It must
/// become that program, and end with a status other than 0 when it cannot.
/// </param>
/// <param name="TrialProgram">A program that does nothing and ends with 0: <paramref name="SignalReset"/> is tried on it first.</param>
public sealed record CommandPlatform(
    IReadOnlyList<string> AheadOfSystem, IReadOnlyList<string> SystemFolders, IReadOnlyList<string> SignalReset, string TrialProgram)
{
    /// <summary>A fixed search path: the user's own PATH names folders in the home folder, which the command cannot see.</summary>
    public string SearchPath => string.Join(':', AheadOfSystem.Concat(SystemFolders));
}
