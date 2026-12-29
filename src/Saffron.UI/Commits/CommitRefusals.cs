using Saffron.Contracts.Commits;
using Saffron.UI.Controls;
using PushUnavailable = Saffron.Contracts.Commits.PushUnavailable;

namespace Saffron.UI.Commits;

/// <summary>
/// A refused commit, push or opening in its parts (DQ-277, DQ-278, DQ-285), in the designer's words as infosec settled them (feature 0047, round B). Never behind Why: that
/// nothing was done, the setting's name, where large files would go, the way out, and what the button without hooks leaves out.
/// </summary>
public static class CommitRefusals
{
    /// <summary>"Commit without hooks" (ADR 0075, amendment 8).</summary>
    public const string CommitWithoutHooks = "Commit without hooks";

    /// <summary>"Push without hooks" (ADR 0075, amendment 8).</summary>
    public const string PushWithoutHooks = "Push without hooks";

    /// <summary>A switch that could not be saved, in the refusal's look with the warn triangle (DQ-271).</summary>
    public static RefusalText Switch(string sentence) => new(sentence, isWarning: true);

    /// <param name="button">The button to press again where there was nothing to leave out, as it is drawn (H-S10).</param>
    public static RefusalText Of(CommitRefused refused, string? button = CommitSentences.Commit)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            CommitRefusal.ProgramInTree => ProgramInTree("Nothing was committed", refused.Setting, refused.Cause),
            CommitRefusal.ProgramLeftOut => ProgramNotFound("Nothing was committed", refused.GitReason),
            CommitRefusal.ConfigurationInTree => SettingsInTree("Nothing was committed", CommitThere),
            CommitRefusal.HooksChanged => HooksChanged("Nothing was committed", refused.OffersWithoutHooks, CantCommit, CommitLeavesOut, CommitThere),
            CommitRefusal.HooksNotChanged => NoChangedHook("Nothing was committed yet", button),
            CommitRefusal.HooksAnswerChanged => AnswerChanged("Nothing was committed yet", button),
            _ => new(CommitSentences.ShortRefusal(refused)),
        };
    }

    /// <param name="button">As for a commit.</param>
    public static RefusalText Of(PushRefused refused, string? button = CommitSentences.PushOffer)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            PushRefusal.Unavailable when refused.Unavailable == PushUnavailable.ProgramInTree => ProgramInTree("Nothing was pushed", refused.Setting, refused.Cause),
            PushRefusal.ProgramInTree => ProgramInTree("Nothing was pushed", refused.Setting, refused.Cause),
            PushRefusal.ProgramLeftOut => ProgramNotFound("Nothing was pushed", gitReason: null),
            PushRefusal.Unavailable when refused.Unavailable == PushUnavailable.ConfigurationInTree => SettingsInTree("Nothing was pushed", PushThere),
            PushRefusal.ConfigurationInTree => SettingsInTree("Nothing was pushed", PushThere),
            PushRefusal.HooksChanged => HooksChanged("Nothing was pushed", refused.OffersWithoutHooks, CantPush, PushLeavesOut, PushThere),
            PushRefusal.HooksNotChanged => NoChangedHook("Nothing was pushed yet", button),
            PushRefusal.HooksAnswerChanged => AnswerChanged("Nothing was pushed yet", button),
            PushRefusal.LfsAddressChanged when refused.LfsHost is string host => new(
                "Nothing was pushed: where large files go changed since this thread started.",
                [new("They would go to "), Mono(CommitSentences.Visible(host)), new(". If that is right, push from a terminal. If not, undo the change to "), Mono(".lfsconfig"), new(".")],
                IsWarning: true),
            PushRefusal.LfsAddressChanged => new(
                "Nothing was pushed: Saffron can't read where large files would go.",
                [new("It can't compare the address in "), Mono(".lfsconfig"), new(" with this thread's start. If it is right, push from a terminal. If not, undo any change to "), Mono(".lfsconfig"), new(".")],
                IsWarning: true),
            _ => new(CommitSentences.ShortRefusedPush(refused)),
        };
    }

    public static RefusalText Of(PullRequestRefused refused, PushUnavailable push = PushUnavailable.None)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            PullRequestRefusal.DestinationChanged => new("Nothing was opened: the remote leads to another repository now.", "Check it, then open the pull request again.", isWarning: true),
            _ => new(CommitSentences.ShortRefusedPullRequest(refused, push)),
        };
    }

    /// <summary>The program git would run, by its setting; the two causes that have a way out of their own keep it (DQ-277).</summary>
    internal static RefusalText ProgramInTree(string nothing, string? setting, ProgramCause cause) => new(
        $"{nothing}: an agent could change what git would run.",
        cause is ProgramCause.PythonModule or ProgramCause.QuotedFileName
            ? CommitSentences.ProgramWayOut(cause)
            : "Use a script outside the project instead. For sed, use a delimiter other than /.",
        "It is in a folder an agent can change, or takes its code or a file from there. Git would run it as you, outside the sandbox.")
    {
        Setting = setting is null ? string.Empty : CommitSentences.Visible(setting),
    };

    private static RefusalText ProgramNotFound(string nothing, string? gitReason) => new(
        $"{nothing}: git couldn't find a program it runs.",
        ProgramLeftOutWayOut,
        CommitSentences.WithGit(ProgramLeftOutWhy, gitReason));

    /// <summary>What to do about a program git could not find; a worktree's refusal says it too.</summary>
    internal const string ProgramLeftOutWayOut = "Install it outside the project, or give the full path of one that is outside in your git settings.";

    /// <summary>Why git could not find a program, behind Why.</summary>
    internal const string ProgramLeftOutWhy =
        "Saffron had left folders of your PATH out: those that are relative or in this project, where an agent could put a program of that name.";

    private static RefusalText SettingsInTree(string nothing, string there) => new(
        $"{nothing}: an agent could change your git settings.",
        $"Move the settings file, or the file it includes, out of this project, or {there}. If it is outside already, or this project is your home folder, open Why.",
        SettingsWhy);

    /// <summary>Which git settings file it is and what to do about each case, behind Why.</summary>
    internal const string SettingsWhy =
        "The file is in this project's folder, or is named in a way Saffron can't follow, such as ~name/. If it is outside, write its path in full. If the project is your home folder, open a folder inside it that has its own repository. If ~/.gitconfig is a link into the project, make it a real file outside.";

    // All of it in view (infosec): what the button leaves out is said before it is pressed, or why there is none (DQ-440, H-S7), and that a terminal runs the changed hooks.
    private static RefusalText HooksChanged(string nothing, bool offersWithoutHooks, string cant, string leavesOut, string there)
    {
        string changed = $"{nothing}: the repository's hooks changed since this thread started.";
        string look = $"ook at what changed, then start a new thread or {there}, where they run.";
        return offersWithoutHooks
            ? new(changed, $"Saffron won't run them. {leavesOut} Or l{look}")
            : new(changed) { Strong = $"{cant} without hooks here.", Points = ["Saffron won't run them, and git's settings have a hook too, which Saffron can't leave out.", $"L{look}"] };
    }

    // DQ-441 in infosec's words (H-S8): the press without hooks found nothing to leave out. Nothing is tried again; the next press is an ordinary one.
    private static RefusalText NoChangedHook(string nothing, string? button) =>
        new($"{nothing}: there is no changed hook to leave out any more.", PressAgain(button, "Any git hooks will run."), isWarning: true);

    private static RefusalText AnswerChanged(string nothing, string? button) =>
        new($"{nothing}: this project's answer about git hooks changed.", PressAgain(button, "It goes by the answer as it is now."), isWarning: true);

    // H-S10: no button is named that isn't there.
    private static string PressAgain(string? button, string then) => button is null ? string.Empty : $"Press {button} again. {then}";

    private const string CantCommit = "You can't commit";

    private const string CantPush = "You can't push";

    private const string CommitLeavesOut = CommitWithoutHooks + " leaves out every hook, your own checks too, and doesn't push.";

    private const string PushLeavesOut = PushWithoutHooks + " leaves out every hook, your own checks too, and opens no pull request. " + CommitSentences.LfsPointersOnly;

    private const string CommitThere = "commit from a terminal";

    private const string PushThere = "push from a terminal";

    private static DialogRun Mono(string text) => new(text, DialogRunStyle.Mono);
}
