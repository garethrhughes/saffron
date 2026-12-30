namespace Saffron.Core.Permissions;

/// <summary>
/// Why the guard refuses a command as unsure (feature 0055, AC-9), in the order a command with several is told them; publishing, which has a rule
/// of its own, comes before them all.
/// </summary>
public enum GitCause
{
    /// <summary>It names a file or folder that steers git, outside the text it writes.</summary>
    SteeringFile,

    /// <summary>The text it writes to a file mentions git.</summary>
    WrittenText,

    /// <summary>It sets a variable.</summary>
    Variable,

    /// <summary>It changes the shell otherwise: <c>export</c>, <c>unset</c>, a function.</summary>
    ShellState,

    /// <summary>It points git at another folder, repository or setting.</summary>
    Elsewhere,

    /// <summary>A form of git that isn't known to only read.</summary>
    Form,

    /// <summary>A <c>{ …; }</c>, a <c>( … )</c> or a <c>[ … ]</c> beside git or around it.</summary>
    Group,

    /// <summary>A program's name, or the whole command, that Saffron can't read.</summary>
    Unreadable,

    /// <summary>An <c>if</c>, a loop, arithmetic or an expansion with more in it than Saffron knows.</summary>
    Flow,

    /// <summary>This git's settings can't be pinned, and more than reading stands beside it.</summary>
    OldGit,

    /// <summary>A <c>cd</c> that isn't to one written-out folder in the working folder.</summary>
    Folder,

    /// <summary>Beside a <c>cd</c>, a subcommand that does more than read.</summary>
    Subcommand,

    /// <summary>Git is named, but not as the program of a command: in another program's words, a file's name or a comment.</summary>
    Named,

    /// <summary>Something else stands beside git.</summary>
    Beside,
}

/// <summary>What the guard found in a command.</summary>
/// <param name="Cause">Why, when the verdict is <see cref="GitGuardVerdict.Unsure"/>; null otherwise.</param>
public sealed record GitFinding(GitGuardVerdict Verdict, GitCause? Cause = null);

/// <summary>One <c>cd</c> of a command.</summary>
/// <param name="Folder">The folder it names, as written.</param>
/// <param name="Taken">Whether it is sure to be tried, in the shell the commands after it run in.</param>
public sealed record FolderChange(string Folder, bool Taken);

/// <summary>What the guard is told that a command's text doesn't say (feature 0055, AC-6 and AC-8).</summary>
/// <param name="StaysInside">Whether the folders a command's <c>cd</c>s name, in order, are all in the working folder.</param>
/// <param name="PinsSettings">Whether the git that runs reads no user's settings when told so (2.32 or later).</param>
public sealed record GitSurroundings(Func<IReadOnlyList<FolderChange>, bool> StaysInside, bool PinsSettings)
{
    /// <summary>The widest reading: every <c>cd</c> was kept in, and git's settings are pinned. For the run itself, once it was allowed.</summary>
    internal static GitSurroundings Widest { get; } = new(static _ => true, PinsSettings: true);
}
