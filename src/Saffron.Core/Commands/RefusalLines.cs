using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;

namespace Saffron.Core.Commands;

/// <summary>
/// What the user's row says of a command Saffron didn't run (feature 0047, D-2), in infosec's words of 2026-12-28. Chosen from the reason's code, never from a command's text or
/// output (D-S23). The agent is told <see cref="SandboxMessages.For(string)"/> or <see cref="PermissionMessages"/>, which these don't change (D-S25), and never these: the second
/// can hold a path or a process (D-S24).
/// </summary>
internal static class RefusalLines
{
    private const string FileToolsWork = " The file tools still work.";

    private const string LinkMissingOrMoved = "A protected folder in this thread's folder is a link, missing or moved.";
    /// <summary>A worktree's .git is a file, so "a real folder" was untrue (infosec, L-2). With <see cref="FileToolsWork"/> it is over the row's 74 characters (DQ-506): the opened row says that.</summary>
    private const string SeeWhatChanged = "See what changed: it must be there, and not be a link.";
    private const string WithoutTheNetwork = "Run it without the network.";
    private const string InstallIt = "Install it, then restart Saffron.";
    private const string UpdateIt = "Update it, then restart Saffron.";
    private const string InstallOrUpdateIt = "Install or update it, then restart Saffron.";
    private const string PublishesItself = "Saffron makes commits and pushes itself.";
    private const string LeavesTheFolder = "It leaves this thread's folder, or Saffron can't tell where it goes.";

    /// <summary>The store refused the request, so no answer to it could be taken (DQ-274).</summary>
    public static WhyLines RequestNotSaved { get; } = new(PermissionMessages.RequestNotSaved, "Ask the agent to try again.");

    /// <summary>DQ-270: this one did run, so its row isn't drawn as refused.</summary>
    public static WhyLines StatusUnknown { get; } = new("Saffron couldn't read how this command ended.", "It doesn't count as passed. Run it again.");

    /// <summary>For one of <see cref="SandboxReasons"/>. A reason nobody has written a pair for keeps the built words, whole.</summary>
    public static WhyLines For(string reason, RefusalDetail? detail) => reason switch
    {
        // The built pair of a socket or a git folder is the last two lines of the whole text.
        SandboxReasons.HostSocketUnsafe when detail?.Socket is not null => LastTwo(SandboxMessages.For(reason, detail)),
        SandboxReasons.GitFolderUnsafe when !string.IsNullOrEmpty(detail?.HeldBy) => LastTwo(SandboxMessages.For(reason, detail)),
        SandboxReasons.HostSocketUnsafe => new("Saffron couldn't be sure of keeping it from other programs' sockets.", "Other commands may still run. This one can be tried again."),
        SandboxReasons.GitFolderUnsafe => new("Saffron couldn't protect a git repository inside this thread's folder.", "A .git there is a link, can't be read, or has a name it can't use."),
        SandboxReasons.HostSocketsClosing => new("Other programs kept closing sockets while this command was starting.", "Commands can still run. Try it again."),
        SandboxReasons.SelfTestTimedOut => new("The check of its sandbox took too long.", "This computer may be very busy. Try it again."),

        // The pause is CommandRunner.SelfTestPause.
        SandboxReasons.SelfTestNeverEnds => new("The check of its sandbox keeps running out of time.", "The first command 5 minutes after the last check tries it again."),
        SandboxReasons.NetworkSelfTestNeverEnds => new(
            "The check of its sandbox for network runs keeps running out of time.", "Run it without the network, or try again 5 minutes after the last check."),
        SandboxReasons.TooManyGitFolders => new("This thread's folder holds too many git repositories to protect.", "Saffron can protect about 450." + FileToolsWork),

        // PLACEHOLDER wording (feature 0056, AC-20a).
        SandboxReasons.SecretFilesUnlisted => new("Saffron couldn't list the files here that may hold secrets.", "It hides them from a run you didn't allow yourself."),
        SandboxReasons.TooManySecretFiles => new("Too many files here may hold secrets.", "Saffron hides them from a run you didn't allow yourself."),
        SandboxReasons.ReferencesElsewhere => new("A git repository here keeps its branches outside its git folder.", "Saffron can't protect them there." + FileToolsWork),
        SandboxReasons.ProtectedPathUnsafe => new(LinkMissingOrMoved, SeeWhatChanged),
        SandboxReasons.FolderTooLarge => new("Saffron couldn't check this thread's folder for sockets: it is too large.", "It holds over 1,000,000 files, or folders nested deeper than 256."),
        SandboxReasons.ScopeUnavailable => new("Saffron couldn't keep a network run from this computer's desktop sockets.", WithoutTheNetwork),
        SandboxReasons.ScopeWrapperWritable => new("Saffron's own files are in a folder commands can write.", WithoutTheNetwork),

        // Restart: CommandRunner.MayPass doesn't look for these again in a session.
        SandboxReasons.BwrapMissing => new("bubblewrap (bwrap) isn't installed.", InstallIt + FileToolsWork),
        SandboxReasons.BwrapTooOld => new("The installed bubblewrap (bwrap) is too old.", UpdateIt + FileToolsWork),
        SandboxReasons.SeccompMissing => new("libseccomp isn't installed, or is too old.", InstallOrUpdateIt + FileToolsWork),
        SandboxReasons.NamespacesOff => new("The system doesn't allow user namespaces.", FileToolsWork.TrimStart()),
        SandboxReasons.UnsupportedPlatform => new("Saffron doesn't run agent commands on this system yet.", FileToolsWork.TrimStart()),
        SandboxReasons.SelfTestFailed => new("Saffron's sandbox failed its check.", FileToolsWork.TrimStart()),
        SandboxReasons.HomeUnknown => new("Saffron doesn't know the home folder, so it can't hide it.", FileToolsWork.TrimStart()),
        SandboxReasons.StartFailed => new("Saffron's sandbox couldn't start.", FileToolsWork.TrimStart()),
        _ => new(SandboxMessages.For(reason)),
    };

    /// <summary>What the opened row adds to the agent's text of a reason (DQ-534); null when that has every fact.</summary>
    public static string? Apart(string reason, RefusalDetail? detail) => reason switch
    {
        SandboxReasons.ProtectedPathUnsafe => $"{LinkMissingOrMoved} {SeeWhatChanged}",
        SandboxReasons.BwrapMissing => InstallIt,
        SandboxReasons.BwrapTooOld => UpdateIt,
        SandboxReasons.SeccompMissing => InstallOrUpdateIt,
        _ => SandboxMessages.ForUserAlone(reason, detail),
    };

    /// <summary>As <see cref="Apart(string, RefusalDetail?)"/>, for a fixed rule with lines of its own.</summary>
    public static string? ApartForRule(string rule) => rule switch
    {
        PermissionRules.LeavesWorkingFolder => LeavesTheFolder,
        PermissionRules.GitPublish => PublishesItself,
        _ => null,
    };

    /// <summary>For a fixed rule that refuses a command (<see cref="PermissionRules"/>); null for any other rule, whose row keeps its tail.</summary>
    /// <param name="cause">For <see cref="PermissionRules.GitUnsure"/>: why (feature 0055, AC-9; provisional words).</param>
    public static WhyLines? ForRule(string rule, GitCause? cause = null) => rule switch
    {
        PermissionRules.LeavesWorkingFolder => new(LeavesTheFolder, "Commands run inside it: use paths inside this thread's folder."),
        PermissionRules.GitPublish => new(PublishesItself + " Agents can't."),
        PermissionRules.GitUnsure => ForGit(cause),
        _ => null,
    };

    private static WhyLines ForGit(GitCause? cause) => cause switch
    {
        GitCause.SteeringFile => new("It names a file that steers git, so Saffron didn't run it."),
        GitCause.WrittenText => new("The text it writes mentions git, so Saffron didn't run it."),
        GitCause.Variable => new("It sets a variable, or names one of git's, so Saffron didn't run it."),
        GitCause.ShellState => new("It changes the shell beside git, so Saffron didn't run it."),
        GitCause.Elsewhere => new("It points git at another place, so Saffron didn't run it."),
        GitCause.Form => new("Saffron can't tell that this use of git only reads, so it didn't run it."),
        GitCause.Group => new("It has a group or a test beside git, so Saffron didn't run it."),
        GitCause.Unreadable => new("Saffron couldn't read what this would run, so it didn't run it."),
        GitCause.Flow => new("An if, loop, test, case, read or sum is beside git, so it didn't run."),
        GitCause.OldGit => new("Saffron can't keep this computer's git from reading other settings.", "The system's own git, 2.32 or later, can."),
        GitCause.Folder => new("Saffron couldn't tell which folder git would run in, so it didn't run it."),
        GitCause.Subcommand => new("Beside a cd git may only read, so Saffron didn't run it."),
        GitCause.Named => new("It names git other than as a program it runs, so Saffron didn't run it."),
        GitCause.Beside => new("It has git beside something Saffron can't be sure of, so it didn't run."),
        _ => new("Saffron couldn't tell what this does with git, so it didn't run it."),
    };

    private static WhyLines LastTwo(string text)
    {
        string[] lines = text.Split('\n');
        return new(lines[^2], lines[^1]);
    }
}
