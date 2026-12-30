namespace Saffron.Core.Commands;

/// <summary>What an agent is told of its thread's kept temporary folder (feature 0055, AC-13, AC-15 and AC-16). A fixed set: none names what is in it.</summary>
public enum TemporaryNote
{
    /// <summary>Replaced: something a command started may not have ended, and could go on writing there.</summary>
    ReplacedNotEnded,

    /// <summary>Replaced: it held too much, or took too long to look through.</summary>
    ReplacedTooMuch,

    /// <summary>Replaced: something in it could not be read or cleaned.</summary>
    ReplacedUnreadable,

    /// <summary>The command had an empty one: a folder it is shown is at, in or around the place a command's temporary folder has.</summary>
    InTheWay,

    /// <summary>The command had an empty one: Saffron could not make the kept folder.</summary>
    NotMade,

    /// <summary>The command had an empty one: it ran with the network.</summary>
    Network,
}

/// <summary>
/// The temporary folder one thread's agents share (ADR 0091, point 1; feature 0055, section 4): what an agent's command left there is there at the thread's next
/// one. Made by the sandbox (<see cref="ICommandSandbox.NewTemporary"/>), which alone knows where a command sees it and how it is cleaned; a sandbox that keeps
/// none gives every command an empty one. In a <see cref="SandboxPolicy"/> only for an agent's own command. Another thread, or the app started again, has
/// another. Used while the thread's folder is held, but for <see cref="TakeReplaced"/>.
/// </summary>
public abstract class ThreadTemporary
{
    /// <summary>Why the last command given this had an empty one all the same; null when it had the kept one.</summary>
    public abstract TemporaryNote? Without { get; }

    /// <summary>
    /// A command given this ended, however it did, and its folder is still held: what it left is cleaned and measured, or replaced with an empty folder. It never throws.
    /// </summary>
    /// <param name="mayHaveRun">False when the sandbox failed before anything of the command ran.</param>
    public abstract void Ended(bool mayHaveRun);

    /// <summary>Why the folder was replaced since this was last asked; null when it was not. For the next result an agent of the thread gets.</summary>
    public abstract TemporaryNote? TakeReplaced();
}
