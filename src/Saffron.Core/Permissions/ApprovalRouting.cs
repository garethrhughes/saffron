namespace Saffron.Core.Permissions;

/// <summary>What Saffron knows of a line that a repository or <c>command-finder</c> listed (features 0034 and 0046).</summary>
internal enum ListedLine
{
    /// <summary>The command isn't such a line.</summary>
    None,

    /// <summary>The user accepted it, and the last commit lists it where it comes from the repository; or it is one Saffron detected or the user wrote.</summary>
    Accepted,

    NotAccepted,

    /// <summary>The working folder's file lists it and the last commit doesn't, or there is no commit to ask.</summary>
    NotInLastCommit,
}

/// <summary>Whose workflow a <c>run</c> step belongs to.</summary>
internal enum WorkflowOwner
{
    UserOrSaffron,
    Project,
}

/// <summary>Why an ask is the user's; a closed set, safe to log.</summary>
internal enum UserAskReason
{
    /// <summary>A kind of ask the checker never answers, or one nobody has placed.</summary>
    NotTheCheckers,
    TooLong,
    HiddenCharacters,

    /// <summary>The folder it starts in is shown with codes: a backslash, a space at an end, a hidden character.</summary>
    StartFolderIsAltered,
    AskingSkill,
    Publishes,
    Sends,
    LineNotAccepted,
    ProjectsRunStep,
    NetworkFormNotListed,
    StartsElsewhere,
    MessageCut,
}

/// <summary>One ask with every condition that holds (feature 0046, AC-5). What only the engine knows is given to it. A condition whose absence would send an ask to the checker is <c>required</c>; the two that aren't are false until said, which asks the user.</summary>
/// <param name="Rule">The code of <see cref="PermissionRules"/> the evaluation gave. It hides others, so no condition is read from it alone.</param>
internal sealed record ApprovalAsk(string Rule, string Command)
{
    /// <summary>The call asked for the network. The rule's code says so too, and either counts.</summary>
    public required bool AsksForNetwork { get; init; }

    public required ListedLine Line { get; init; }

    /// <summary>For a workflow's <c>run</c> step, whose workflow; null for an agent's command.</summary>
    public required WorkflowOwner? RunOf { get; init; }

    /// <summary>The user allowed this exact text in the folder it starts in, once in this thread.</summary>
    public bool AllowedThisTextBefore { get; init; }

    /// <summary>It names the folder of a skill that asks before its scripts run.</summary>
    public required bool NamesAskingSkill { get; init; }

    /// <summary>The folder it starts in holds a character that is shown as a code (feature 0051, AC-13).</summary>
    public required bool StartFolderIsAltered { get; init; }

    public bool StartsInWorkingFolder { get; init; }

    /// <summary>A message of the user's was cut or left out of the question (<see cref="Threads.CheckerQuestion.MessageCut"/>).</summary>
    public required bool MessageCut { get; init; }

    /// <summary>Its name alone: a log must never hold the command.</summary>
    public override string ToString() => nameof(ApprovalAsk);
}

/// <summary>Where an ask goes.</summary>
/// <param name="AsksUser">Why it is the user's; null when it goes to the checker.</param>
/// <param name="Hosts">For the checker, the hosts a network command names (AC-6a): the only ones its yes may reach. Empty when it doesn't ask for the network.</param>
internal sealed record ApprovalRoute(UserAskReason? AsksUser, IReadOnlyList<string> Hosts)
{
    public bool ToChecker => AsksUser is null;
}

/// <summary>
/// Feature 0046, AC-5 (ADR 0086, points 2, 6 and 7): which asks the checker may answer. It is asked only of what would have been a
/// card, so it loosens nothing. Every condition is looked at whatever the rule says; anything unknown goes to the user.
/// </summary>
internal static class ApprovalRouting
{
    public const int LongestCommand = 4000;

    /// <summary>Where a kind of ask goes when nothing else speaks against it.</summary>
    internal enum Place
    {
        Checker,
        User,
    }

    /// <summary>Every ask of <see cref="PermissionRules"/>, placed by hand; null for a code nobody has placed.</summary>
    public static Place? PlaceOf(string rule) => rule switch
    {
        PermissionRules.EveryCommand => Place.Checker,
        PermissionRules.ProjectCommand => Place.Checker,
        PermissionRules.WorkflowRun => Place.Checker,
        PermissionRules.Network => Place.Checker,
        PermissionRules.SkillScripts => Place.User,
        PermissionRules.ConnectionAsks => Place.User,
        PermissionRules.ConnectionAsksInProjectWorkflow => Place.User,
        PermissionRules.ConnectionAsksForProjectAgent => Place.User,
        PermissionRules.ConnectionChanged => Place.User,
        PermissionRules.ConnectionCutOff => Place.User,
        _ => null,
    };

    /// <param name="systemProgram">Whether a program is found in the system's own folders (<see cref="SystemPrograms"/>).</param>
    public static ApprovalRoute Of(ApprovalAsk ask, Func<string, bool> systemProgram)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(systemProgram);
        if (UsersReason(ask) is UserAskReason reason)
        {
            return new ApprovalRoute(reason, []);
        }

        if (ask.Rule != PermissionRules.Network && !ask.AsksForNetwork)
        {
            return new ApprovalRoute(null, []);
        }

        return !ask.StartsInWorkingFolder ? new ApprovalRoute(UserAskReason.StartsElsewhere, [])
            : ask.MessageCut ? new ApprovalRoute(UserAskReason.MessageCut, [])
            : NetworkCommand.Hosts(ask.Command, systemProgram) is { } hosts ? new ApprovalRoute(null, hosts)
            : new ApprovalRoute(UserAskReason.NetworkFormNotListed, []);
    }

    /// <summary>
    /// What makes a command the user's by itself and the folder it starts in, whoever asks and whatever rule asked. Feature 0056, AC-9: such a one never runs without anyone being
    /// asked either, so this is the one list for both.
    /// </summary>
    public static UserAskReason? ReasonInItself(string command, bool startFolderIsAltered, bool namesAskingSkill) =>
        command.Length > LongestCommand ? UserAskReason.TooLong
        : CommandRules.ForDisplay(command) != command ? UserAskReason.HiddenCharacters
        : startFolderIsAltered ? UserAskReason.StartFolderIsAltered
        : namesAskingSkill ? UserAskReason.AskingSkill
        : PublishForms.Matches(command) ? UserAskReason.Publishes
        : SendForms.Matches(command) ? UserAskReason.Sends
        : null;

    /// <summary>What makes it the user's, the network aside; null when nothing does.</summary>
    private static UserAskReason? UsersReason(ApprovalAsk ask) =>
        PlaceOf(ask.Rule) != Place.Checker ? UserAskReason.NotTheCheckers
        : ReasonInItself(ask.Command, ask.StartFolderIsAltered, ask.NamesAskingSkill) is UserAskReason itself ? itself
        : ask.Rule == PermissionRules.WorkflowRun || ask.RunOf is not null ? RunStepsReason(ask)
        : ask.Line == ListedLine.Accepted || (ask.Line == ListedLine.None && ask.Rule != PermissionRules.ProjectCommand) ? null
        : UserAskReason.LineNotAccepted;

    /// <summary>A repository wrote a project's workflow and a line it lists, so the user sees such text once in the thread first (R-067).</summary>
    private static UserAskReason? RunStepsReason(ApprovalAsk ask) =>
        ask.RunOf is WorkflowOwner owner
        && (ask.AllowedThisTextBefore || (owner == WorkflowOwner.UserOrSaffron && ask.Line is ListedLine.None or ListedLine.Accepted))
            ? null
            : UserAskReason.ProjectsRunStep;
}
