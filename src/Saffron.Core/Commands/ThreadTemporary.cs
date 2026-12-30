namespace Saffron.Core.Commands;

/// <summary>What an agent is told of its thread's kept <c>/tmp</c> (feature 0054, AC-13, AC-15 and AC-16). A fixed set: none names what is in it.</summary>
public enum TemporaryNote
{
    /// <summary>Replaced: something a command started may not have ended, and could go on writing there.</summary>
    ReplacedNotEnded,

    /// <summary>Replaced: it held too much, or took too long to look through.</summary>
    ReplacedTooMuch,

    /// <summary>Replaced: something in it could not be read or cleaned.</summary>
    ReplacedUnreadable,

    /// <summary>The command had an empty one: a folder it is shown is at, in or around <c>/tmp</c>.</summary>
    InTheWay,

    /// <summary>The command had an empty one: Saffron could not make the kept folder.</summary>
    NotMade,

    /// <summary>The command had an empty one: it ran with the network.</summary>
    Network,
}

/// <summary>
/// The <c>/tmp</c> one thread's agents share (ADR 0091, point 1; feature 0054, section 4): what an agent's command left there is there at the thread's next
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

/// <summary>PLACEHOLDER wording (feature 0054): the lines before a command's output that tell its agent of <c>/tmp</c>. Never on the user's row, never logged.</summary>
public static class TemporaryNotes
{
    private const string Emptied = "Saffron has replaced /tmp with an empty folder, so files left there are gone: ";

    public static string For(TemporaryNote note) => note switch
    {
        TemporaryNote.ReplacedNotEnded => Emptied + "something a command started may still have been running.",
        TemporaryNote.ReplacedTooMuch => Emptied + "it held more than 2 GiB or 100,000 files, or took too long to check.",
        TemporaryNote.ReplacedUnreadable => Emptied + "something in it could not be read.",
        TemporaryNote.InTheWay => "This command had an empty /tmp, and nothing it left there is kept: a folder commands can see here is at, in or around /tmp.",
        TemporaryNote.NotMade => "This command had an empty /tmp, and nothing it left there is kept: Saffron could not make the thread's own.",
        TemporaryNote.Network => "This command ran with the network, so it had an empty /tmp, and nothing it left there is kept.",
        _ => throw new ArgumentOutOfRangeException(nameof(note), note, null),
    };
}
