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
        SandboxReasons.TooManyGitFolders => new("This thread's folder holds too many git repositories to protect.", "Saffron can protect about 500." + FileToolsWork),
        SandboxReasons.ReferencesElsewhere => new("A git repository here keeps its branches outside its git folder.", "Saffron can't protect them there." + FileToolsWork),
        _ => new(SandboxMessages.For(reason)),
    };

    /// <summary>For a fixed rule that refuses a command (<see cref="PermissionRules"/>); null for any other rule, whose row keeps its tail.</summary>
    public static WhyLines? ForRule(string rule) => rule switch
    {
        PermissionRules.LeavesWorkingFolder => new("It leaves this thread's folder, or Saffron can't tell where it goes.", "Commands run inside it: use paths inside this thread's folder."),
        PermissionRules.GitPublish => new("Saffron makes commits and pushes itself. Agents can't."),
        PermissionRules.GitUnsure => new("Saffron couldn't tell what this command does with git, so it didn't run it."),
        _ => null,
    };

    private static WhyLines LastTwo(string text)
    {
        string[] lines = text.Split('\n');
        return new(lines[^2], lines[^1]);
    }
}
