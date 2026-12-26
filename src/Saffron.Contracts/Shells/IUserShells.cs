using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Shells;

/// <summary>
/// The user's own shells in the terminal drawer (feature 0045; ADR 0085, point 8): their tabs, and starting and ending them. What one shows and is given is
/// <see cref="IShellScreens"/>. Callable from any thread; nothing here blocks the caller. Nothing of a shell is stored, logged, or given to an agent.
/// <para>
/// A shell starts only by <see cref="OpenAsync"/> and <see cref="RunAgainAsync"/>, and the page calls those only from the user's own press (AC-1). Shells go on when no one
/// looks at them (AC-4), and end with their tab, their thread (<see cref="IThreadService.DeleteAsync(ThreadId, WorkspaceRemoval, CancellationToken)"/>) and Saffron
/// (<see cref="Hosting.IEngineHost.StopAsync"/>), which end them without asking: the page asks first, with <see cref="ReadRunningAsync"/>.
/// </para>
/// </summary>
public interface IUserShells
{
    /// <summary>False where Saffron can't give the user a shell yet (Windows and macOS): the page offers none.</summary>
    bool IsSupported { get; }

    /// <summary>The thread's shells now, then again at each change; a reader that is slow gets only the newest. Ends when the thread is gone.</summary>
    IAsyncEnumerable<ShellTabs> ObserveAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// Starts the user's login shell in the thread's working folder: <see cref="ShellOpened"/>, <see cref="ShellFolderAsks"/> (nothing was started; call again with the
    /// answer), or <see cref="ShellRefused"/>. Cancelling starts none, or ends the one that had just begun.
    /// </summary>
    Task<ShellOpenResult> OpenAsync(ShellOpenRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Closes the tab, and ends what runs in it: <see cref="ShellCloseAsks"/> with nothing changed when a program other than the shell runs there and
    /// <paramref name="endPrograms"/> is false; else <see cref="ShellClosed"/>, once its session has ended or can't be ended. A shell that is gone is closed.
    /// </summary>
    /// <param name="endPrograms">The user has said yes to <see cref="ShellCloseAsks"/>. It covers what runs by then, not only what was named.</param>
    Task<ShellCloseResult> CloseAsync(ShellId shell, bool endPrograms, CancellationToken cancellationToken);

    /// <summary>What runs in the thread's shells, or in all of them with null: for the one question before a thread is deleted or Saffron quits.</summary>
    Task<ShellsRunning> ReadRunningAsync(ThreadId? thread, CancellationToken cancellationToken);

    /// <summary>Saffron is quitting, and the user has said yes: ends every shell, and none starts any more. Returns what couldn't be ended, to be told while there is a window.</summary>
    Task<ShellPrograms> CloseAllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// "Run again in my shell" (AC-15, AC-16): puts a command an agent ran on a shell's prompt, and never sends Return. It uses <see cref="RunAgainRequest.Shown"/> when that shell
    /// passes every test, else opens a new one in the command's folder. Nothing is written unless it returns <see cref="RunAgainPlaced"/>, and nothing is ever written after it returned.
    /// Each other answer says what the page does next: <see cref="RunAgainAsksText"/> and <see cref="RunAgainAsksFolder"/> are asked and it is called again with the answer; <see cref="RunAgainRefused"/> ends it.
    /// </summary>
    Task<RunAgainResult> RunAgainAsync(RunAgainRequest request, CancellationToken cancellationToken);
}

/// <param name="Size">The terminal's size in the drawer, so that the shell starts at it.</param>
/// <param name="Folder">The user's answer to <see cref="ShellFolderAsks"/>; null the first time.</param>
public sealed record ShellOpenRequest(ThreadId Thread, ShellSize Size, ShellFolderAnswer? Folder = null);

/// <summary>What opening a shell came to.</summary>
public abstract record ShellOpenResult;

/// <summary>It runs. Its tab is in <see cref="IUserShells.ObserveAsync"/> before this returns.</summary>
public sealed record ShellOpened(ShellId Shell) : ShellOpenResult;

/// <summary>Nothing was started: the user answers first (AC-2a). Cancel, which has the focus, is not calling again.</summary>
public sealed record ShellFolderAsks(ShellFolderQuestion Question) : ShellOpenResult;

/// <summary>Nothing was started.</summary>
public sealed record ShellRefused(ShellRefusal Reason) : ShellOpenResult;

/// <summary>Why Saffron asks before it opens a shell in a folder (AC-2a).</summary>
public enum ShellFolderFinding
{
    /// <summary>The folder has, or is, a git repository that isn't the thread's own protected one: an agent may have made it.</summary>
    Repository,

    /// <summary>Saffron couldn't tell whether there is one.</summary>
    CouldNotTell,
}

/// <param name="Id">Handed back in <see cref="ShellFolderAnswer.Question"/>. It is good for this finding in this folder, once: if either has changed by then, Saffron asks again.</param>
/// <param name="Folder">The folder asked about, as <see cref="ShellTab.Folder"/>.</param>
/// <param name="OffersHome">"Open in my home folder" is offered. Not for Run again, whose command belongs in this folder.</param>
public sealed record ShellFolderQuestion(string Id, ShellFolderFinding Finding, string Folder, bool OffersHome)
{
    /// <summary>The finding alone: a log or an exception must never hold the folder.</summary>
    public override string ToString() => $"ShellFolderQuestion {Finding}";
}

public enum ShellFolderChoice { Here, Home }

/// <param name="Question">The question's <see cref="ShellFolderQuestion.Id"/>.</param>
public sealed record ShellFolderAnswer(string Question, ShellFolderChoice Choice);

/// <summary>Why no shell was started. The page writes the sentence.</summary>
public enum ShellRefusal
{
    /// <summary>This system has no shells in Saffron yet.</summary>
    NotSupported,

    /// <summary>No such thread.</summary>
    ThreadNotFound,

    /// <summary>The thread is being deleted, or its worktree removed (AC-5a).</summary>
    ThreadEnding,

    /// <summary>Saffron is quitting.</summary>
    SaffronClosing,

    /// <summary><see cref="ShellLimits.MostInThread"/> tabs are open in the thread.</summary>
    TooManyInThread,

    /// <summary><see cref="ShellLimits.MostInAll"/> tabs are open in Saffron.</summary>
    TooManyInAll,

    /// <summary>The thread's folder is gone, or the user can't go into it.</summary>
    FolderGone,

    /// <summary>It is now a link, or another folder than the thread recorded.</summary>
    FolderChanged,

    /// <summary>The home folder the user chose can't be opened.</summary>
    HomeGone,

    /// <summary>The system has no account record for the user, or it names no shell.</summary>
    NoShellInAccount,

    /// <summary>The account's shell isn't there or can't be run.</summary>
    ShellMissing,

    /// <summary>The account's shell is <c>nologin</c> or <c>false</c>.</summary>
    ShellNotAllowed,

    /// <summary>The environment Saffron was started with can't be read (AC-3).</summary>
    EnvironmentUnreadable,

    /// <summary>The system started no process or gave no terminal.</summary>
    StartFailed,
}

/// <summary>What closing a tab came to.</summary>
public abstract record ShellCloseResult;

/// <summary>Nothing changed: ask, naming the programs, and call again.</summary>
public sealed record ShellCloseAsks(ShellPrograms Programs) : ShellCloseResult;

/// <summary>The tab is gone.</summary>
/// <param name="StillRunning">What Saffron may not end, such as a <c>sudo</c> (AC-5b): its terminal is closed, and the user is told. Mostly none.</param>
public sealed record ShellClosed(ShellPrograms StillRunning) : ShellCloseResult;
