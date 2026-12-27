using Saffron.Contracts.Commits;
using Saffron.UI.Controls;
using PushUnavailable = Saffron.Contracts.Commits.PushUnavailable;

namespace Saffron.UI.Commits;

/// <summary>
/// A refused commit, push or opening in its parts (DQ-277, DQ-278, DQ-285). The long ones carry security facts, so they are written twice: as built, and as the frame
/// (<see cref="SecurityWords.Refusals"/> says which is shown).
/// </summary>
public static class CommitRefusals
{
    /// <summary>"Commit without hooks" (ADR 0075, amendment 8).</summary>
    public const string CommitWithoutHooks = "Commit without hooks";

    /// <summary>"Push without hooks" (ADR 0075, amendment 8).</summary>
    public const string PushWithoutHooks = "Push without hooks";

    /// <summary>A switch that could not be saved, in the refusal's look with the warn triangle (DQ-271).</summary>
    public static RefusalText Switch(string sentence) => new(sentence, isWarning: true);

    public static RefusalText Of(CommitRefused refused) => Of(refused, SecurityWords.Refusals);

    public static RefusalText Of(PushRefused refused) => Of(refused, SecurityWords.Refusals);

    public static RefusalText Of(PullRequestRefused refused, PushUnavailable push = PushUnavailable.None) => Of(refused, push, SecurityWords.Refusals);

    internal static RefusalText Of(CommitRefused refused, bool framesWords)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            CommitRefusal.ProgramInTree => framesWords
                ? ProgramInTree("Nothing was committed", refused.Setting, refused.Cause)
                : new($"{CommitSentences.ProgramIn(refused.Setting)}, so Saffron won't commit.", CommitSentences.ProgramWayOut(refused.Cause)),
            CommitRefusal.ProgramLeftOut => framesWords
                ? ProgramNotFound("Nothing was committed", refused.GitReason)
                : new(CommitSentences.ProgramNotFound, CommitSentences.WithGit(CommitSentences.ProgramNotFoundWayOut + " Nothing was committed.", refused.GitReason)),
            CommitRefusal.ConfigurationInTree => framesWords
                ? SettingsInTree("Nothing was committed", "Or commit from a terminal.")
                : new($"{CommitSentences.SettingsIn}. So Saffron won't commit.", CommitSentences.SettingsWayOut + " Or commit from a terminal."),
            CommitRefusal.HooksChanged => framesWords
                ? HooksChanged("Nothing was committed", "Commit", refused.OffersWithoutHooks)
                : new("The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was committed.", "Start a new thread, or commit from a terminal."),
            _ => new(CommitSentences.ShortRefusal(refused)),
        };
    }

    internal static RefusalText Of(PushRefused refused, bool framesWords)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            PushRefusal.Unavailable when refused is { Unavailable: PushUnavailable.ProgramInTree, Setting: string setting } => framesWords
                ? ProgramInTree("Nothing was pushed", setting, refused.Cause)
                : new($"Nothing was pushed: a{CommitSentences.ProgramIn(setting)[1..]}.", CommitSentences.ProgramWayOut(refused.Cause)),
            PushRefusal.ProgramInTree => framesWords
                ? ProgramInTree("Nothing was pushed", refused.Setting, refused.Cause)
                : new($"{CommitSentences.ProgramIn(refused.Setting)}, so Saffron won't push.", CommitSentences.ProgramWayOut(refused.Cause)),
            PushRefusal.ProgramLeftOut => framesWords
                ? ProgramNotFound("Nothing was pushed", gitReason: null)
                : new(CommitSentences.ProgramNotFound, CommitSentences.ProgramNotFoundWayOut + " Nothing was pushed."),
            PushRefusal.ConfigurationInTree => framesWords
                ? SettingsInTree("Nothing was pushed", "Or push from a terminal.")
                : new($"{CommitSentences.SettingsIn}. So Saffron won't push.", CommitSentences.SettingsWayOut + " Or push from a terminal."),
            PushRefusal.HooksChanged => framesWords
                ? HooksChanged("Nothing was pushed", "Push", refused.OffersWithoutHooks)
                : new("The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was pushed.", "Start a new thread, or push from a terminal."),
            PushRefusal.LfsAddressChanged when refused.LfsHost is string host => framesWords
                ? new(
                    "Nothing was pushed: this thread changed where large files go.",
                    [new("They would go to "), Mono(CommitSentences.Visible(host)), new(". If that is right, push from a terminal. If not, undo the change to "), Mono(".lfsconfig"), new(".")],
                    IsWarning: true)
                : new(
                    $"This project's .lfsconfig, changed in this thread, sends large files to {CommitSentences.Visible(host)}, so Saffron won't push.",
                    "If that's right, push from a terminal; if not, undo the change to .lfsconfig.",
                    isWarning: true),
            PushRefusal.LfsAddressChanged => framesWords
                ? new(
                    "Nothing was pushed: Saffron can't read where large files would go.",
                    [new("It can't compare the address in "), Mono(".lfsconfig"), new(" with this thread's start. If it is right, push from a terminal. If not, undo any change to "), Mono(".lfsconfig"), new(".")],
                    IsWarning: true)
                : new(
                    "This project's .lfsconfig sends large files to an address Saffron can't read or compare with this thread's start, so Saffron won't push.",
                    "If that's right, push from a terminal; if not, undo any change to .lfsconfig.",
                    isWarning: true),
            _ => new(CommitSentences.ShortRefusedPush(refused)),
        };
    }

    internal static RefusalText Of(PullRequestRefused refused, PushUnavailable push, bool framesWords)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            PullRequestRefusal.DestinationChanged => framesWords
                ? new("Nothing was opened: the remote leads to another repository now.", "Check it, then open the pull request again.", isWarning: true)
                : new("The remote now leads to another repository than the one shown here. Nothing was opened.", "Check it, then open the pull request again.", isWarning: true),
            _ => new(CommitSentences.ShortRefusedPullRequest(refused, push)),
        };
    }

    /// <summary>The program git would run, by its setting; the two causes that have a way out of their own keep it (DQ-277).</summary>
    internal static RefusalText ProgramInTree(string nothing, string? setting, ProgramCause cause) => new(
        $"{nothing}: an agent could change a program git runs.",
        cause is ProgramCause.PythonModule or ProgramCause.QuotedFileName
            ? CommitSentences.ProgramWayOut(cause)
            : "Use a script outside the project instead. For sed, use a delimiter other than /.",
        "It is in a folder an agent can change, or takes its code or a file from there. Git would run it as you, outside the sandbox.")
    {
        Setting = setting is null ? string.Empty : CommitSentences.Visible(setting),
    };

    private static RefusalText ProgramNotFound(string nothing, string? gitReason) => new(
        $"{nothing}: git couldn't find a program it runs.",
        "Install it outside the project, or give its full path in your git settings.",
        CommitSentences.WithGit(ProgramLeftOutWhy, gitReason));

    /// <summary>Why git could not find a program, behind Why.</summary>
    internal const string ProgramLeftOutWhy =
        "Saffron had left folders of your PATH out: those that are relative or in this project, where an agent could put a program of that name.";

    private static RefusalText SettingsInTree(string nothing, string otherwise) => new(
        $"{nothing}: an agent could change your git settings.",
        $"Move the settings file, or the file it includes, out of this project. {otherwise}",
        SettingsWhy);

    /// <summary>Which git settings file it is and what to do about each case, behind Why.</summary>
    internal const string SettingsWhy =
        "The file is in this project's folder, or is named in a way Saffron can't follow, such as ~name/. If it is outside, write its path in full. If the project is your home folder, open a folder inside it that has its own repository. If ~/.gitconfig is a link into the project, make it a real file outside.";

    private static RefusalText HooksChanged(string nothing, string act, bool offersWithoutHooks) => new(
        $"{nothing}: the repository's hooks changed since this thread started.",
        $"Saffron won't run them. {(offersWithoutHooks ? $"{act} without them, start" : "Start")} a new thread, or {act.ToLowerInvariant()} from a terminal.");

    private static DialogRun Mono(string text) => new(text, DialogRunStyle.Mono);
}
