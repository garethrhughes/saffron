using Saffron.Contracts.Shells;

namespace Saffron.Core.Shells;

/// <summary>
/// The system's side of the user's own shells (feature 0045, AC-2 to AC-5b): the account's shell, and starting it in a terminal of its own. Implemented on Linux by <c>Saffron.Platform.Linux</c>, with
/// a pseudo-terminal, a session and process descriptors; elsewhere there is none yet. Nothing it throws or says holds a path, a name or a value of the environment.
/// </summary>
public interface IShellHost
{
    bool IsSupported { get; }

    /// <summary>The user's account as the system records it, never as the environment says; null when there is no record.</summary>
    ShellAccount? ReadAccount();

    /// <summary>Starts it, or says why not. Blocks shortly; called off the UI thread.</summary>
    ShellStartResult Start(ShellStart start);

    /// <summary>A process works in <paramref name="folder"/> or below it, as far as the user may see: not one of another user, such as a <c>sudo</c>.</summary>
    bool IsUsed(string folder);
}

/// <param name="Home">The user's (confidential), as <paramref name="Shell"/>'s place may be.</param>
/// <param name="Shell">The path of the login shell; empty when the account names none.</param>
public sealed record ShellAccount(string Home, string Shell)
{
    public override string ToString() => nameof(ShellAccount);
}

/// <summary>A folder by what it is, not by its name: another folder put in its place isn't it.</summary>
public readonly record struct FolderId(ulong Device, ulong Inode);

/// <param name="Shell">The program's path, from <see cref="ShellAccount.Shell"/>.</param>
/// <param name="Folder">Where it starts; it must be <paramref name="FolderId"/> at that moment, and no link.</param>
public sealed record ShellStart(string Shell, string Folder, FolderId FolderId, ShellSize Size)
{
    public override string ToString() => nameof(ShellStart);
}

/// <param name="Process">Set when <paramref name="Refusal"/> is null.</param>
public sealed record ShellStartResult(IShellProcess? Process, ShellRefusal? Refusal);

/// <summary>What a shell's program is, by its file's name. Only <see cref="Bash"/> and <see cref="Fish"/> are known to be safe to put a command in (AC-15).</summary>
public enum ShellKind { Other, Bash, Fish }

/// <summary>What <see cref="IShellProcess.Wait"/> came back for.</summary>
[Flags]
public enum ShellSignals
{
    None = 0,

    /// <summary>There is something to read.</summary>
    Output = 1,

    /// <summary>There is room to write.</summary>
    Room = 2,

    /// <summary><see cref="IShellProcess.Wake"/> was called.</summary>
    Woken = 4,

    /// <summary>The shell itself has ended.</summary>
    Ended = 8,

    /// <summary>No process has the terminal open.</summary>
    HungUp = 16,
}

/// <summary>What the system says of a shell's prompt at one moment (AC-15).</summary>
/// <param name="ShellHasTerminal">(a) The terminal's foreground group is the shell's own.</param>
/// <param name="IsStartedProgram">(b) The process still runs the program file Saffron started.</param>
/// <param name="IsLineEditor">(c) The terminal neither buffers lines nor echoes, as a line editor sets it.</param>
/// <param name="HasUnreadInput">Something written to it hasn't been read yet.</param>
/// <param name="Folder">(e) Its folder; null when it can't be read.</param>
public readonly record struct ShellPromptFacts(bool ShellHasTerminal, bool IsStartedProgram, bool IsLineEditor, bool HasUnreadInput, FolderId? Folder)
{
    /// <summary>The shell itself is at work just now, so that its prompt may not be drawn whole yet. One that waits for a key sleeps.</summary>
    public bool IsBusy { get; init; }
}

/// <param name="Kind"><see cref="ShellEndKind.Exited"/>, <see cref="ShellEndKind.Signalled"/> or <see cref="ShellEndKind.Unknown"/>.</param>
public readonly record struct ShellExit(ShellEndKind Kind, int? Code);

/// <summary>
/// A shell in its own session and terminal. The reading and writing side is for one thread, the shell's own; <see cref="Wake"/>, <see cref="ReadPrograms"/> and <see cref="EndAsync"/> are for any.
/// </summary>
public interface IShellProcess : IDisposable
{
    ShellKind Kind { get; }

    /// <summary>Waits for one of <see cref="ShellSignals"/>, or for <paramref name="limit"/>.</summary>
    /// <param name="wantsRoom">There is something to write.</param>
    /// <param name="watches">Whether the terminal and the shell's end are still of interest; else it only waits to be woken.</param>
    ShellSignals Wait(bool wantsRoom, bool watches, TimeSpan? limit);

    void Wake();

    /// <summary>What was printed, without waiting: how much was read, 0 when there is nothing now, -1 when no process has the terminal open.</summary>
    int Read(Span<byte> into);

    /// <summary>Without waiting: how much was taken, 0 when there is no room now, -1 when no process has the terminal open.</summary>
    int Write(ReadOnlySpan<byte> bytes);

    void Resize(ShellSize size);

    ShellPromptFacts ReadPrompt();

    /// <summary>The process group that has the terminal now, so that another program can be told from this one; 0 when it can't be read.</summary>
    int ForegroundGroup { get; }

    /// <summary>How the shell ended, or null while it runs. Reading it doesn't let its number go.</summary>
    ShellExit? ReadExit();

    /// <summary>The names of what runs in its session besides the shell itself, as the system gives them; the shell too, once it became another program. Uncleaned.</summary>
    IReadOnlyList<string> ReadPrograms();

    /// <summary>
    /// Ends its session (AC-5, AC-5b): a hang-up to every process of it, and after <paramref name="grace"/> a kill of what remains. Returns the names of those that couldn't be ended, uncleaned.
    /// Its terminal has to be read meanwhile, or a program that prints as it ends would wait. This, <see cref="ReadPrograms"/> and <see cref="ReadExit"/> can be asked again after it was disposed, for
    /// what couldn't be ended; a number that the system has given to another process since is never taken for the shell's.
    /// </summary>
    Task<IReadOnlyList<string>> EndAsync(TimeSpan grace);
}

/// <summary>Where there are no shells yet (Windows and macOS).</summary>
public sealed class NoShellHost : IShellHost
{
    public bool IsSupported => false;

    public ShellAccount? ReadAccount() => null;

    public ShellStartResult Start(ShellStart start) => new(null, ShellRefusal.NotSupported);

    public bool IsUsed(string folder) => false;
}
