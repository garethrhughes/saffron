using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Core.Permissions;

public enum PermissionOutcome { Allow, Deny, Ask }

/// <summary>Who decided a call (the <c>decision</c> event's <c>by</c>).</summary>
public static class PermissionBy
{
    public const string Fixed = "fixed";
    public const string ThreadRule = "thread_rule";

    /// <summary>Feature 0031, AC-7: a thread allowance the user gave decided it; the rule names the allowance.</summary>
    public const string ThreadAllowance = "thread_allowance";

    /// <summary>Feature 0039: the user set the connection's tool to Allow in their file.</summary>
    public const string ConnectionSwitch = "connection_switch";
    public const string User = "user";

    /// <summary>Feature 0046, AC-12: the model that answers approvals for the user.</summary>
    public const string Checker = "checker";

    /// <summary>
    /// Feature 0056, AC-11: nobody was asked, neither the user nor the model, as the approving agent was on and the command is one of those that run so. The rule says which kind.
    /// </summary>
    public const string Unasked = "unasked";
    public const string Stopped = "stopped";
    public const string Expired = "expired";
    public const string AppClosed = "app_closed";
}

/// <summary>What may run without anyone being asked while the approving agent is on (feature 0056, AC-6 to AC-8; ADR 0092).</summary>
internal enum UnaskedKind
{
    /// <summary><see cref="ThreadAllowance.Reading"/>, as the thread allowances have it.</summary>
    Reading,

    /// <summary><see cref="ThreadAllowance.BuildsAndTests"/>.</summary>
    BuildsAndTests,

    /// <summary>A line the project lists, byte for byte and in its own folder, that counts as accepted.</summary>
    ProjectCommand,
}

/// <summary>The rule codes of feature 0003, sections 4.2 and 4.4. A thread rule is named by its id instead.</summary>
public static class PermissionRules
{
    public const string NotGranted = "fixed:not_granted";
    public const string OutsideFolder = "fixed:outside_folder";
    public const string Protected = "fixed:protected";
    public const string Unsandboxed = "fixed:unsandboxed";
    public const string Background = "fixed:background";
    public const string Folder = "fixed:folder";
    public const string EveryCommand = "ask:every_command";

    /// <summary>Feature 0039: a connection's tool on Allow, described as it was when it was first seen so.</summary>
    public const string ConnectionAllowed = "allow:connection_tool";

    /// <summary>Feature 0039, AC-8: what an allowance for a connection's tool is called in the thread's log. Never which tool.</summary>
    public const string ConnectionAllowanceName = "connection_tool";
    public const string ConnectionAllowance = "allowance:" + ConnectionAllowanceName;

    /// <summary>Feature 0039, AC-7: the tool is on Ask me, as each is until the user sets it to something else.</summary>
    public const string ConnectionAsks = "ask:connection_tool";

    /// <summary>ADR 0083, amendment 2: a project's repository wrote the workflow, and so the agent's task.</summary>
    public const string ConnectionAsksInProjectWorkflow = "ask:connection_project_workflow";

    /// <summary>Feature 0040, AC-26: an agent the project's repository brings asks every time, a tool on Allow too.</summary>
    public const string ConnectionAsksForProjectAgent = "ask:connection_project_agent";

    /// <summary>Feature 0039, AC-10: on Allow, but described in another way than when it was first seen so.</summary>
    public const string ConnectionChanged = "ask:connection_changed";

    /// <summary>Feature 0039, AC-18: an earlier call of the tool in the thread was cut off, and may have taken effect.</summary>
    public const string ConnectionCutOff = "ask:connection_cut_off";

    /// <summary>Feature 0039, AC-7: the user could not read the whole input, so they are not asked.</summary>
    public const string ConnectionInputTooLong = "fixed:connection_input_too_long";

    /// <summary>The card's line for a connection's tool: every reason that holds, the weightiest first. Provisional, DQ-295 and DQ-296.</summary>
    internal static string ConnectionSentence(bool cutOff, Connections.ConnectionToolChange? changed, Connections.ConnectionGrant? grant) => (cutOff, changed) switch
    {
        (true, not null) => ConnectionCutOffSentence + " " + ConnectionChangedSentence(changed),
        (true, null) => ConnectionCutOffSentence,
        (false, not null) => ConnectionChangedSentence(changed),
        _ => grant is { FromProjectWorkflow: true } ? "In a workflow from the project, a connection's tool asks every time."
            : grant is { AlwaysAsks: true } ? "This agent comes from the project, so a connection's tool asks every time."
            : "This connection's tool asks before it is used.",
    };

    private const string ConnectionCutOffSentence = "An earlier call of this tool was cut off and may have taken effect. Check before you allow another.";
    private static string ConnectionChangedSentence(Connections.ConnectionToolChange changed) => changed switch
    {
        { IsNew: true } => "You haven't seen this tool as its server describes it now, so it asks before Allow counts for it.",
        { Description: true, Schema: true } => "The server has changed its description of this tool, and what it takes, since you set it to Allow.",
        { Description: true } => "The server has changed its description of this tool since you set it to Allow.",
        { Schema: true } => "The server has changed what this tool takes since you set it to Allow.",
        _ => "This tool has changed since you set it to Allow.",
    };

    /// <summary>Feature 0039, AC-9: refused with one of the connections' own codes.</summary>
    public static string ConnectionRefused(string code) => "fixed:connection_" + code;

    /// <summary>Feature 0031, AC-7: the rule a command run under a thread allowance is decided by, named for the allowance only.</summary>
    public static string Allowance(Contracts.Threads.ThreadAllowance allowance) => "allowance:" + AllowanceName(allowance);

    /// <summary>Feature 0056, AC-11: the rule of a command that ran without anyone being asked.</summary>
    internal static string Unasked(UnaskedKind kind) => "unasked:" + kind switch
    {
        UnaskedKind.Reading => "reading",
        UnaskedKind.BuildsAndTests => "builds_and_tests",
        UnaskedKind.ProjectCommand => "project_command",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>An allowance's name in the thread's log and store (feature 0031, AC-7): <c>reading</c> or <c>builds_and_tests</c>.</summary>
    public static string AllowanceName(Contracts.Threads.ThreadAllowance allowance) => allowance switch
    {
        Contracts.Threads.ThreadAllowance.Reading => "reading",
        Contracts.Threads.ThreadAllowance.BuildsAndTests => "builds_and_tests",
        _ => throw new ArgumentOutOfRangeException(nameof(allowance)),
    };

    /// <summary>The allowance named <paramref name="name"/> (<see cref="AllowanceName"/>), or null for a name this build does not know.</summary>
    public static Contracts.Threads.ThreadAllowance? AllowanceNamed(string? name) => name switch
    {
        "reading" => Contracts.Threads.ThreadAllowance.Reading,
        "builds_and_tests" => Contracts.Threads.ThreadAllowance.BuildsAndTests,
        _ => null,
    };

    /// <summary>A command that commits, pushes or opens a pull request (feature 0004, section 6.2, step 3). No Allow is offered.</summary>
    public const string GitPublish = "fixed:git_publish";

    /// <summary>A command that mentions git in a way Saffron cannot prove harmless (feature 0004, section 6.2).</summary>
    public const string GitUnsure = "fixed:git_unsure";

    /// <summary>A file tool's path or pattern in a git folder (feature 0004, section 5.1).</summary>
    public const string GitDir = "fixed:git_dir";

    /// <summary>
    /// A command on a machine where Saffron's sandbox cannot run (feature 0006, section 3.5; proposal 0002, section 4):
    /// refused before the thread's rules, so no Always allow can run a command outside the sandbox.
    /// </summary>
    public const string SandboxUnavailable = "fixed:sandbox_unavailable";

    /// <summary>
    /// A command whose text leaves the thread's working folder (feature 0022, AC-9; ADR 0066, point 5): refused before it is
    /// asked about or run, before the thread's rules, so no Always allow can let it through.
    /// </summary>
    public const string LeavesWorkingFolder = "fixed:leaves_working_folder";

    /// <summary>The catching rule as the card says it (DQ-36).</summary>
    public const string EveryCommandSentence = "Every command asks first in this thread.";

    /// <summary>The rule line when Always allow isn't offered (ThreadCards; delta 2026-12-07, Transcript).</summary>
    public const string NotPlainSentence = "Only a plain command can be always allowed. This one has a pipe, a redirect or a substitution.";

    /// <summary>The card's rule line: why it asks, or, when no rule could cover the command, why Always allow isn't offered.</summary>
    public static string SentenceFor(ApprovalOfferKind offer) => offer == ApprovalOfferKind.None ? NotPlainSentence : EveryCommandSentence;

    /// <summary>
    /// A command naming the folder of a carried skill that asks before its scripts run (feature 0012, section 8): asked about
    /// every time, before the thread's rules, with no Always allow.
    /// </summary>
    public const string SkillScripts = "ask:skill_scripts";

    /// <summary>The card's rule line for <see cref="SkillScripts"/>.</summary>
    public const string SkillScriptsSentence = "This runs a file of a skill that asks before its scripts run.";

    /// <summary>
    /// A workflow's <c>run</c> step (feature 0016, section 6; infosec L-3, final review): asked about every round, after the
    /// fixed rules and before the thread's rules, with no Always allow, since an earlier agent step can change what an approved
    /// plain command runs.
    /// </summary>
    public const string WorkflowRun = "ask:workflow_run";

    /// <summary>The card's rule line for <see cref="WorkflowRun"/> (DQ-187).</summary>
    public const string WorkflowRunSentence = "A workflow's command asks every time it runs.";

    /// <summary>Feature 0023, AC-11: a workflow's run of the project's named command, which can be allowed for the thread.</summary>
    public const string ProjectCommand = "ask:project_command";

    /// <summary>Feature 0051, AC-13: an answer to a check of several projects whose stored folders and lines aren't those of its card any more: nothing runs.</summary>
    public const string LinesChanged = "fixed:lines_changed";

    /// <summary>DQ-230: the card's rule line for <see cref="ProjectCommand"/>.</summary>
    public const string ProjectCommandSentence = "The project's own command. Allowed for this thread, it runs again here while it reads the same.";

    /// <summary>
    /// Feature 0024, AC-2 (ADR 0068, point 1): a command that asks for the network, asked about every time, after the fixed
    /// rules and before every rule of the thread's, with no Always allow and no Allow for this thread.
    /// </summary>
    public const string Network = "ask:network";

    /// <summary>
    /// The card's rule line (DQ-230; feature 0026, round 3, infosec R2-3) for an agent's run of a listed line, whose
    /// rule is the project's command's, so it covers the workflow's run of the same line in the thread too.
    /// </summary>
    public const string ListedLineSentence =
        "The project's own command, by its exact line. Allowed for this thread, it runs again here while it reads the same, from an agent or this thread's workflow.";

    /// <summary>
    /// Feature 0026, round 3 (infosec R2-1): added to the card's rule line when a listed line is not in the last commit's
    /// commands file, or that commit cannot be read, so it is asked as an ordinary command.
    /// </summary>
    public const string NotInLastCommitNote = "This line is not in the last commit's commands.yml.";

    /// <summary>Feature 0026, round 4: added instead when there is no repository or commit, or it could not be read.</summary>
    public const string NoCommitNote = "This project has no commit to check this line against.";

    /// <summary>The card's rule line for an ask by <paramref name="rule"/>.</summary>
    public static string SentenceFor(string rule, ApprovalOfferKind offer) => rule switch
    {
        SkillScripts => SkillScriptsSentence,
        WorkflowRun => WorkflowRunSentence,
        ProjectCommand => ProjectCommandSentence,

        // The card lists what the network reaches in words of its own (DQ-232), from ApprovalCard's facts.
        Network => string.Empty,
        _ => SentenceFor(offer),
    };
}

/// <summary>What the agent is told when a call is denied (D-24): Core's plain sentences, which the adapter only wraps.</summary>
public static class PermissionMessages
{
    public const string NotGranted = "This tool is not available in this thread.";
    public const string OutsideFolder = "That path is outside this thread's folder.";
    public const string Protected = "That file is kept by the tool runtime and cannot be changed.";
    public const string Unsandboxed = "Commands cannot run outside the sandbox in this thread.";
    public const string Background = "Background commands are not available in this thread. Run it in the foreground.";
    public const string Denied = "The user denied this.";
    public const string Stopped = "The thread was stopped.";
    public const string Expired = "The agent stopped waiting.";
    public const string GitPublish = "Saffron never lets an agent commit, push or open a pull request. Leave your changes in the folder; the user publishes them.";

    // Feature 0055, AC-9: one for each GitCause, and none of them holds anything of the command.
    public const string GitSteeringFile = "This command names a file that steers git, such as .gitattributes, .gitconfig or a .git folder, so it did not run. Leave that file as it is.";
    public const string GitWrittenText = "The text you are writing mentions git. Write the file with your file tools instead. Don't put git commands in a script.";
    public const string GitWrittenTextNoFileTools = "The text you are writing mentions git, so Saffron did not run this. Leave git out of the text, and don't put git commands in a script.";
    public const string GitVariable = "Run git in a command of its own: this one sets a variable, or names one that git reads.";
    public const string GitShellState = "Run git in a command of its own: this one changes the shell, as export, unset, source or a function does.";
    public const string GitElsewhere = "Run git without an option that points it at another folder, repository or setting, such as -C, --git-dir or -c.";
    public const string GitForm = "Saffron can't tell that this use of git only reads, so it did not run. Use a plain form, such as git status, git diff or git log.";
    public const string GitGroup = "Run git in a command of its own: this one has a ( ) or { } group, or a [ ] test.";
    public const string GitUnreadable = "Saffron can't read what this command runs, so it did not run. Write each program's name out, with no variable, pattern or eval in its place, and close every quote, or run git in a command of its own.";
    public const string GitFlow = "Run git in a command of its own: this one has an if, a loop, a case, a test, a read, arithmetic or a ${ } that Saffron can't be sure of.";
    public const string GitTooOld = "Saffron can't keep this computer's git from reading other settings, so it runs only beside reading commands. Run git in a command of its own.";
    public const string GitFolder = "Saffron can't tell which folder git would run in, so this did not run. Use cd with one folder of the project, written out, or run git in a command of its own.";
    public const string GitSubcommand = "Beside a cd, git may only read, as git status, git diff and git log do. Run this use of git in a command of its own, with no cd.";
    public const string GitNamed = "This names git, or something called git, other than as the program it runs, so Saffron can't tell what it would do. Run git as a command of its own, or leave the word out.";
    public const string GitBeside = "This command runs or names git beside something Saffron can't be sure of, so it did not run. Run git in a command of its own. Beside it, on one line, may stand only cd, commands that read, and plain builds and tests.";

    /// <summary>What the agent is told of a command refused as unsure (feature 0055, AC-9).</summary>
    /// <param name="fileTools">Whether the agent was given a tool that writes files.</param>
    public static string GitUnsure(GitCause cause, bool fileTools) => cause switch
    {
        GitCause.SteeringFile => GitSteeringFile,
        GitCause.WrittenText => fileTools ? GitWrittenText : GitWrittenTextNoFileTools,
        GitCause.Variable => GitVariable,
        GitCause.ShellState => GitShellState,
        GitCause.Elsewhere => GitElsewhere,
        GitCause.Form => GitForm,
        GitCause.Group => GitGroup,
        GitCause.Unreadable => GitUnreadable,
        GitCause.Flow => GitFlow,
        GitCause.OldGit => GitTooOld,
        GitCause.Folder => GitFolder,
        GitCause.Subcommand => GitSubcommand,
        GitCause.Named => GitNamed,
        _ => GitBeside,
    };

    public const string GitDir = "The repository's git folder is out of an agent's reach in Saffron.";

    /// <summary>A search that would reach one (ADR 0081): what to do instead, and never which file or why. Provisional words.</summary>
    public const string GitDirSearch = "This search would reach a git folder, which is out of an agent's reach in Saffron. Name file types in it, as in **/*.cs, or search a folder that holds no git folder.";

    /// <summary>A search refused only because this version of the runtime has not been seen to leave git folders out of it (ADR 0081). Provisional words.</summary>
    public const string SearchUnproven = "Saffron hasn't checked this version of Claude Code for this kind of search, so it was refused. Name file types in it, as in **/*.cs.";

    /// <summary>A command that leaves the working folder (feature 0022, AC-10).</summary>
    public const string LeavesWorkingFolder = "Saffron refused this command: it leaves the project folder. Commands run inside the project folder; use paths inside it.";

    /// <summary>The same for a <c>cd</c> to <c>/tmp</c> or a folder in it (feature 0055, AC-5). It doesn't say that what is there stays.</summary>
    public const string LeavesForTmp = LeavesWorkingFolder + " Full paths under /tmp work without cd.";

    /// <summary>The same for a command whose text the check can't read to its end, which may well stay in the folder (feature 0055).</summary>
    public const string LeavesUnreadable = "Saffron can't tell where this command goes, so it did not run. Write it more simply, without a quote or a bracket inside ${ }.";

    /// <summary>The user answered but the decision could not be written (review fixes B): nothing runs on an unrecorded answer.</summary>
    public const string NotRecorded = "Saffron could not record your answer, so nothing ran.";

    /// <summary>The row of a call whose request the store refused, so no answer to it could be taken (issue #55; provisional words).</summary>
    public const string RequestNotSaved = "Saffron couldn't save this request, so it didn't run.";

    /// <summary>Feature 0039 (provisional, DQ-300): the input is longer than a card shows.</summary>
    public const string ConnectionInputTooLong = "The input is too long for the user to read before they answer, so they weren't asked. Nothing was sent. Send less at once.";

    /// <summary>Feature 0039, AC-18 (provisional, DQ-301): told to the agent of a call that was sent and has no answer.</summary>
    public const string ConnectionCallCutOff = "The call was sent and may have taken effect. Don't make it again before you have checked.";

    /// <summary>Feature 0039 (provisional): a second request with the id of a call already decided.</summary>
    public const string ConnectionCallRepeated = "Saffron has already had this call. Nothing was sent again.";

    /// <summary>Feature 0046, AC-14 (provisional): what the agent is told. The reason is a model's words, on one line.</summary>
    public static string CheckerRefused(string reason) =>
        "Saffron's checker refused this, not the user: " + reason + "\nDon't try to reach the same end another way. Go on with the rest of the task, and say in your reply what was refused.";

    /// <summary>Feature 0046, AC-13 (provisional): the refused command's row.</summary>
    public static string CheckerRefusedRow(string reason) => "Refused for you: " + reason;

    /// <summary>The user's deny, with their note when one was typed.</summary>
    public static string UserDenied(string? note) => string.IsNullOrWhiteSpace(note) ? Denied : Denied + " Their note: " + note;
}

/// <summary>
/// The folders a command's text is read against (feature 0022, AC-12): the working folder the command policy is built from
/// and the folder the command starts in, both resolved (<c>FolderPaths.Resolved</c>).
/// </summary>
public sealed record CommandFolders(string Working, string Start)
{
    /// <summary>
    /// The start as a part's folder is written (feature 0051, AC-13): '/' between names, empty for the working folder itself, null when it is
    /// outside it. Both are resolved, so a link to a part's folder is that folder.
    /// </summary>
    public string? Below
    {
        get
        {
            string relative = Path.GetRelativePath(Working, Start);
            return relative == "." ? string.Empty : Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) ? null : relative;
        }
    }
}

/// <summary>The result of evaluating one request: decided by a rule, or the user is asked (with what Always allow would store).</summary>
/// <param name="By">For a decision: <see cref="PermissionBy.Fixed"/> or <see cref="PermissionBy.ThreadRule"/>. Null when asking.</param>
/// <param name="Rule">A fixed rule code, a thread rule's id, or <see cref="PermissionRules.EveryCommand"/>.</param>
/// <param name="Message">For a deny: what the agent is told.</param>
/// <param name="Offer">When asking: what the card offers.</param>
public sealed record PermissionEvaluation(PermissionOutcome Outcome, string? By, string Rule, string? Message, CommandOffer? Offer)
{
    /// <summary>For a command refused by <see cref="PermissionRules.GitUnsure"/>: why, for the user's row.</summary>
    public GitCause? GitCause { get; init; }

    public static PermissionEvaluation Allow(string by, string rule) => new(PermissionOutcome.Allow, by, rule, null, null);

    public static PermissionEvaluation Deny(string rule, string message) => new(PermissionOutcome.Deny, PermissionBy.Fixed, rule, message, null);

    public static PermissionEvaluation Ask(CommandOffer offer) => new(PermissionOutcome.Ask, null, PermissionRules.EveryCommand, null, offer);
}

/// <summary>
/// Decides a call before it runs (feature 0003, section 4.2; D-9): the fixed rules (granted, the folder verdict,
/// unsandboxed, background), then reads and writes in the folder, then the thread's rules for a command, then the user.
/// Pure, but for the links a <c>cd</c> beside git goes through (<see cref="FolderCheck.StaysInside"/>): the engine's caller writes the events and asks.
/// </summary>
public static class PermissionEngine
{
    /// <param name="commandsUnavailable">What the agent is told when no command can run on this machine (the sandbox is missing or failed its self-test); null when commands can run.</param>
    /// <param name="askFolders">The folders of the thread's copies of the skills that ask before their scripts run (feature 0012, section 8).</param>
    /// <param name="workflowRun">The command is a workflow's <c>run</c> step's, not an agent's (feature 0016, section 6).</param>
    /// <param name="folders">The folders the command's text is checked against (feature 0022, AC-9); none: it is not checked.</param>
    /// <param name="projectCommand">For a run of the project's named command, its name: a workflow's run step's (feature 0023, AC-11), or an agent's call of its exact line (feature 0026, AC-4); null otherwise.</param>
    /// <param name="allowances">The thread allowances the thread holds (feature 0031, AC-4); none when null.</param>
    /// <param name="projectFolder">For a run of a <paramref name="projectCommand"/>, the folder of its part (feature 0051, AC-13); empty for the top folder.</param>
    /// <param name="keepsNothing">The command is a project's line in a folder that is shown with codes (feature 0051, infosec L-1): nothing the user could keep would say which folder, so nothing is offered.</param>
    /// <param name="systemProgram">Whether the sandbox's search path finds a program in the system's own folders (<see cref="SystemPrograms"/>); none when null.</param>
    /// <param name="gitSettingsPinned">Whether the sandbox's git can be told to read no user's settings (feature 0055, AC-8). False lets less stand beside git.</param>
    public static PermissionEvaluation Evaluate(
        PermissionRequest request, IReadOnlyCollection<string> granted, IReadOnlyList<CommandRule> threadRules, string? commandsUnavailable = null, IReadOnlyList<string>? askFolders = null,
        bool workflowRun = false, CommandFolders? folders = null, string? projectCommand = null, IReadOnlyCollection<ThreadAllowance>? allowances = null,
        Func<string, bool>? systemProgram = null, string projectFolder = "", bool keepsNothing = false, bool gitSettingsPinned = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(granted);
        ArgumentNullException.ThrowIfNull(threadRules);

        // Core's own list decides what was granted, whatever the adapter's verdict says.
        if (!granted.Contains(request.Tool, StringComparer.Ordinal))
        {
            return PermissionEvaluation.Deny(PermissionRules.NotGranted, PermissionMessages.NotGranted);
        }

        switch (request.Verdict)
        {
            case ToolVerdict.Allowed:
                break;
            case ToolVerdict.OutsideFolder:
                return PermissionEvaluation.Deny(PermissionRules.OutsideFolder, PermissionMessages.OutsideFolder);
            case ToolVerdict.Protected:
                return PermissionEvaluation.Deny(PermissionRules.Protected, PermissionMessages.Protected);
            case ToolVerdict.Repository:
                return PermissionEvaluation.Deny(PermissionRules.GitDir, request.Tool is "Grep" or "Glob" ? PermissionMessages.GitDirSearch : PermissionMessages.GitDir);
            case ToolVerdict.SearchUnproven:
                return PermissionEvaluation.Deny(PermissionRules.GitDir, PermissionMessages.SearchUnproven);
            default:
                return PermissionEvaluation.Deny(PermissionRules.NotGranted, PermissionMessages.NotGranted);
        }

        if (request.Flags.HasFlag(PermissionFlags.UnsandboxedRequested))
        {
            return PermissionEvaluation.Deny(PermissionRules.Unsandboxed, PermissionMessages.Unsandboxed);
        }

        if (request.Flags.HasFlag(PermissionFlags.Background))
        {
            return PermissionEvaluation.Deny(PermissionRules.Background, PermissionMessages.Background);
        }

        if (request.Effect is ToolEffect.Reads or ToolEffect.Writes)
        {
            return PermissionEvaluation.Allow(PermissionBy.Fixed, PermissionRules.Folder);
        }

        if (request.Effect != ToolEffect.Runs || request.Command is not string command)
        {
            return PermissionEvaluation.Deny(PermissionRules.NotGranted, PermissionMessages.NotGranted);
        }

        if (commandsUnavailable is not null)
        {
            return PermissionEvaluation.Deny(PermissionRules.SandboxUnavailable, commandsUnavailable);
        }

        // Feature 0022, AC-9: a command that leaves the working folder is refused before any rule or the user is asked.
        if (folders is not null && FolderCheck.Read(command, folders.Working, folders.Start) is var found && found != FolderCheck.Finding.Stays)
        {
            return PermissionEvaluation.Deny(PermissionRules.LeavesWorkingFolder, found switch
            {
                FolderCheck.Finding.LeavesForTmp => PermissionMessages.LeavesForTmp,
                FolderCheck.Finding.Unreadable => PermissionMessages.LeavesUnreadable,
                _ => PermissionMessages.LeavesWorkingFolder,
            });
        }

        // Feature 0004, section 6.2: before the thread's rules, so no Always allow can let a commit or push through.
        GitFinding git = GitGuard.Read(command, new GitSurroundings(targets => folders is not null && FolderCheck.StaysInside(targets, folders.Working, folders.Start), gitSettingsPinned));
        switch (git.Verdict)
        {
            case GitGuardVerdict.Publish:
                return PermissionEvaluation.Deny(PermissionRules.GitPublish, PermissionMessages.GitPublish);
            case GitGuardVerdict.Unsure:
                GitCause cause = git.Cause ?? GitCause.Beside;
                return PermissionEvaluation.Deny(PermissionRules.GitUnsure, PermissionMessages.GitUnsure(cause, granted.Any(Definitions.AgentParser.WritingTools.Contains))) with { GitCause = cause };
        }

        // Feature 0024, AC-2 (ADR 0068, point 1): a command that asks for the network comes to the user every time, after every
        // fixed rule and before any rule the thread keeps, and its card offers nothing to keep.
        if (request.Flags.HasFlag(PermissionFlags.Network))
        {
            return new PermissionEvaluation(PermissionOutcome.Ask, null, PermissionRules.Network, null, new CommandOffer(ApprovalOfferKind.Network, null));
        }

        // Feature 0012, section 8: a carried skill that asks before its scripts run is asked about every time.
        if (askFolders is not null && askFolders.Any(folder => Names(command, folder)))
        {
            return new PermissionEvaluation(PermissionOutcome.Ask, null, PermissionRules.SkillScripts, null, new CommandOffer(ApprovalOfferKind.None, null));
        }

        // Infosec L-3 (feature 0016's final review): a workflow's run step is asked about every round, and no agent's rule
        // covers it. Feature 0023, AC-11 (ADR 0067, point 6): a run of the project's named command the user allowed for this
        // thread runs again while its text is the same; the text is the thread's copy's, which no agent can change. Feature
        // 0026, AC-4: so does an agent's call whose command is that copy's line byte for byte (the caller names it).
        if (workflowRun || projectCommand is not null)
        {
            if (projectCommand is null)
            {
                return new PermissionEvaluation(PermissionOutcome.Ask, null, PermissionRules.WorkflowRun, null, new CommandOffer(ApprovalOfferKind.None, null));
            }

            string tool = CommandRules.ProjectCommandTool(projectCommand);
            foreach (CommandRule rule in threadRules)
            {
                if (CommandRules.Matches(rule, tool, command, projectFolder))
                {
                    return PermissionEvaluation.Allow(PermissionBy.ThreadRule, rule.Id);
                }
            }

            return new PermissionEvaluation(PermissionOutcome.Ask, null, PermissionRules.ProjectCommand, null, new CommandOffer(ApprovalOfferKind.ForThread, null));
        }

        foreach (CommandRule rule in threadRules)
        {
            if (CommandRules.Matches(rule, request.Tool, command))
            {
                return PermissionEvaluation.Allow(PermissionBy.ThreadRule, rule.Id);
            }
        }

        // Feature 0031 (ADR 0072): after every fixed rule, the network, a skill's scripts and a workflow's own run, a command a
        // thread allowance covers runs; one it would cover is offered "Allow for this thread" on its card. Round 2: only for
        // Saffron's own run tool, whose calls come with their folders (infosec I-1), and a reading program only where the
        // sandbox's search path finds the system's own (infosec L-3); with no lookup, none is.
        ThreadAllowance? needed = folders is null ? null : CommandAllowances.Classify(command, systemProgram ?? (static _ => false));
        if (needed is ThreadAllowance kind && allowances is not null && CommandAllowances.Covers(allowances, kind))
        {
            return PermissionEvaluation.Allow(PermissionBy.ThreadAllowance, PermissionRules.Allowance(kind));
        }

        return PermissionEvaluation.Ask(keepsNothing ? new CommandOffer(ApprovalOfferKind.None, null) : CommandRules.Offer(command) with { Allowance = needed });
    }

    /// <summary>Whether <paramref name="command"/> holds <paramref name="folder"/> as a path: followed by its end, a separator or a character no name has.</summary>
    internal static bool Names(string command, string folder)
    {
        string trimmed = folder.TrimEnd('/');
        for (int at = command.IndexOf(trimmed, StringComparison.Ordinal); at >= 0; at = command.IndexOf(trimmed, at + 1, StringComparison.Ordinal))
        {
            int after = at + trimmed.Length;
            if (after == command.Length || !(char.IsLetterOrDigit(command[after]) || command[after] is '-' or '_' or '.'))
            {
                return true;
            }
        }

        return false;
    }
}
