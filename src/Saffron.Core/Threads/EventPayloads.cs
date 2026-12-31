using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>The event kinds slices 1 and 2a write (ADR 0011; feature brief 0001, section 3.2; feature 0002, section 4.2).</summary>
public static class EventKinds
{
    public const string Message = "message";
    public const string StepStarted = "step_started";
    public const string StepFinished = "step_finished";
    public const string Usage = "usage";
    public const string StateChanged = "state_changed";
    public const string Error = "error";
    public const string ToolCall = "tool_call";

    /// <summary>Completes a <see cref="ToolCall"/>, named by its <c>ref_seq</c>. Not an item: it sets its call's status.</summary>
    public const string ToolResult = "tool_result";

    /// <summary>The user was asked about a call (feature 0003, section 5.2). Names its <c>tool_call</c> by <c>ref_seq</c>.</summary>
    public const string Request = "request";

    /// <summary>A call was decided, by a rule or the user (section 5.2). Names its <c>tool_call</c> by <c>ref_seq</c>.</summary>
    public const string Decision = "decision";

    /// <summary>
    /// Where a project thread runs, written with the thread (feature 0004, sections 9.3 and 14; X2c-I9): its kind, and for a
    /// worktree the branch, base ref and base commit. No path. The event log shows its kind alone.
    /// </summary>
    public const string Workspace = "workspace";

    /// <summary>
    /// A snapshot of the thread's files was written, or could not be (feature 0005, section 7.2). Not an item: the thread view
    /// draws no row for it. No path, no file name and no count of files.
    /// </summary>
    public const string Snapshot = "snapshot";

    /// <summary>One workflow step handed over to the next (feature 0013, section 4.2): the two step ids, nothing else.</summary>
    public const string Handoff = "handoff";

    /// <summary>
    /// An <c>if</c> or a loop's <c>until</c> was evaluated (feature 0016, sections 3 and 4): the block's path, the kind, the
    /// result and for <c>until</c> the round that ended. Never a value the condition read (AC-12).
    /// </summary>
    public const string Condition = "condition";

    /// <summary>A step in an if's branch not taken (feature 0016, section 3): its id and path. A skip is an execution (ADR 0058, point 2).</summary>
    public const string Skipped = "skipped";

    /// <summary>A workflow's <c>report</c> was written (feature 0016, section 8; ADR 0058, point 8): its path in the working folder, nothing else.</summary>
    public const string ReportWritten = "report_written";

    /// <summary>
    /// The user committed the thread's files (feature 0020, AC-6): the commit, the snapshot tree it holds, the branch, the reviews
    /// that covered it or that it was made without review, and the message as the user gave it. The message is the user's text:
    /// shown in the thread, never logged; the event log shows its length only.
    /// </summary>
    public const string CommitMade = "commit_made";

    /// <summary>The user chose "Commit without review" (feature 0020, AC-5): the tree it was for. Written only with its <c>commit_made</c>.</summary>
    public const string ReviewWaived = "review_waived";

    /// <summary>The user gave the thread an allowance on a command's card (feature 0031, AC-7): its name only.</summary>
    public const string AllowanceGiven = "allowance_given";

    /// <summary>The user withdrew a thread allowance (feature 0031, AC-7): its name only.</summary>
    public const string AllowanceWithdrawn = "allowance_withdrawn";

    /// <summary>Feature 0046, AC-1: the user turned the checker on or off (<see cref="CheckerSwitchedPayload"/>).</summary>
    public const string CheckerSwitched = "checker_switched";

    /// <summary>
    /// The user pushed the thread's branch from the panel (feature 0035, AC-11): the remote's name (never its URL), the branch,
    /// its destination, the commit, whether hooks ran and whether the push set the upstream. Written once git reported success.
    /// </summary>
    public const string BranchPushed = "branch_pushed";

    /// <summary>
    /// The thread's pull request was opened, or found already open with its head and taken as the thread's (feature 0036, AC-8): its
    /// host, number, draft flag, head commit and whether it was already open. Never its title, body, repository or address.
    /// </summary>
    public const string PullRequestOpened = "pull_request_opened";

    /// <summary>The wait for the pull request's checks ended (feature 0036, AC-10): the conclusion and the counts. Never a check's name.</summary>
    public const string ChecksFinished = "checks_finished";

    /// <summary>The pull request merged and Saffron removed the thread's worktree (feature 0036, AC-12): whether the local branch went too.</summary>
    public const string WorktreeRemovedAfterMerge = "worktree_removed_after_merge";

    /// <summary>The merge watch ended and kept everything (feature 0036, AC-11 and AC-12): one of <see cref="WorktreeKeptReasons"/>.</summary>
    public const string WorktreeKept = "worktree_kept";

    /// <summary>
    /// A connection, or some of its tools, a turn went without (feature 0039, AC-6): the user's name for it, a code of Saffron's and how
    /// many tools. Never anything its server wrote.
    /// </summary>
    public const string ConnectionLeftOut = "connection_left_out";

    /// <summary>
    /// The kinds the thread view draws a row for: a commit's row too (feature 0020, AC-7), a push's (feature 0035, AC-11), and a pull
    /// request's opening and its merge watch's end (feature 0036, AC-8 and AC-12), and a connection a turn went without (feature 0039, AC-6).
    /// </summary>
    public static IReadOnlyList<string> Items { get; } = [Message, Error, ToolCall, CommitMade, BranchPushed, PullRequestOpened, WorktreeRemovedAfterMerge, WorktreeKept, ConnectionLeftOut];
}

/// <summary>A <c>tool_result</c>'s outcome. <see cref="Interrupted"/> is written by Core for a call still open when its turn ended.</summary>
public static class ToolOutcomes
{
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Denied = "denied";
    public const string Interrupted = "interrupted";

    /// <summary>A fixed rule said no, such as the git guard (delta 2026-12-01, DQ-58). Written by Core for a call the runtime reports denied.</summary>
    public const string Refused = "refused";
}

/// <summary>A <c>tool_result</c>'s <c>decision</c>: who decided a call the user was asked about, or a rule the user made (DQ-41).</summary>
public static class ToolDecisions
{
    public const string AllowedOnce = "allowed_once";
    public const string AlwaysAllowed = "always_allowed";
    public const string DeniedByYou = "denied_by_you";

    /// <summary>Feature 0023, AC-11: a project's named command allowed for the thread.</summary>
    public const string AllowedForThread = "allowed_for_thread";

    /// <summary>Feature 0031, AC-4: a command a thread allowance covered, or the user gave one for.</summary>
    public const string AllowedByThreadAllowance = "allowed_by_thread_allowance";

    /// <summary>Feature 0056, AC-11: a command nobody was asked about, as the approving agent was on.</summary>
    public const string RanUnasked = "ran_unasked";

    public static string? Of(ToolCallDecision decision) => decision switch
    {
        ToolCallDecision.RanUnasked => RanUnasked,
        ToolCallDecision.AllowedOnce => AllowedOnce,
        ToolCallDecision.AlwaysAllowed => AlwaysAllowed,
        ToolCallDecision.AllowedForThread => AllowedForThread,
        ToolCallDecision.AllowedByThreadAllowance => AllowedByThreadAllowance,
        ToolCallDecision.DeniedByYou => DeniedByYou,
        _ => null,
    };

    /// <summary>A name this build does not know, or none, is <see cref="ToolCallDecision.None"/>.</summary>
    public static ToolCallDecision Parse(string? name) => name switch
    {
        RanUnasked => ToolCallDecision.RanUnasked,
        AllowedOnce => ToolCallDecision.AllowedOnce,
        AlwaysAllowed => ToolCallDecision.AlwaysAllowed,
        AllowedForThread => ToolCallDecision.AllowedForThread,
        AllowedByThreadAllowance => ToolCallDecision.AllowedByThreadAllowance,
        DeniedByYou => ToolCallDecision.DeniedByYou,
        _ => ToolCallDecision.None,
    };
}

/// <summary>Where a user <c>message</c> came from, when not typed and sent (feature 0002, section 5.3).</summary>
public static class MessageOrigins
{
    public const string Retry = "retry";

    /// <summary>Saffron's own message asking an agent again for the JSON it declares (feature 0008, section 3). Not drawn as the user's.</summary>
    public const string AskedAgain = "asked_again";
}

public static class MessageRoles
{
    public const string User = "user";
    public const string Agent = "agent";
}

public static class StepOutcomes
{
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Interrupted = "interrupted";

    /// <summary>The reply did not return the declared JSON and the agent is asked again (feature 0008, section 3).</summary>
    public const string OutputInvalid = "output_invalid";
}

/// <param name="Interrupted">Only on an agent message that was cut off.</param>
/// <param name="Origin">Only on a user message a Retry sent: <c>retry</c>.</param>
/// <param name="Note">Only on a Retry's message: the user's note, empty when there was none (DQ-33). The text may hold more.</param>
/// <param name="Model">Only on the first agent message of a reply: the model alias, for its model line (DQ-17).</param>
public sealed record MessagePayload(string Role, string Text, bool? Interrupted = null, string? Origin = null, string? Note = null, string? Model = null)
{
    /// <summary>
    /// Feature 0044, AC-16: the terminal lines the user attached, an array of <see cref="AttachmentPayload"/>; absent for none. Kept as JSON, so that
    /// damage to one is that attachment's alone (AC-17): <see cref="Said"/> reads it.
    /// </summary>
    public JsonElement? Attachments { get; init; }

    /// <summary>What the user said: a Retry's note, or a typed message, with what was attached.</summary>
    internal UserWords Said() => UserWords.Read(Origin == MessageOrigins.Retry ? Note : Text, Attachments);

    /// <summary>Its name alone: a log or an exception must never hold what was said.</summary>
    public override string ToString() => nameof(MessagePayload);
}

/// <summary>A <c>tool_call</c> (feature 0002, section 4.2). Flushed when it arrives (D-10).</summary>
/// <param name="Effect">The adapter's ToolEffect in snake case: <c>reads</c>, <c>writes</c>, <c>runs</c>, <c>network</c>, <c>other</c>.</param>
/// <param name="Verdict">The adapter's own check: <c>allowed</c>, <c>not_granted</c>, <c>outside_folder</c>, <c>protected</c>.</param>
/// <param name="Input">The call's input JSON, or null when it is in the blob the event's <c>blob_ref</c> names.</param>
/// <param name="Source">
/// Feature 0034, AC-9: for a workflow's run of a project command, where its line came from (<c>detected</c>, <c>agent</c>,
/// <c>repository</c> or <c>user</c>); left out for any other call, and on every call written before it.
/// </param>
public sealed record ToolCallPayload(string CallId, string Tool, string Effect, string Target, string Verdict, int InputChars, string? Input, bool InputTruncated, string? Source = null)
{
    /// <summary>Feature 0039: for a call of a connection's tool, the connection's id; left out for any other.</summary>
    public string? Connection { get; init; }

    /// <summary>Feature 0040, AC-22: for a project's connection, whose it is (<c>ConnectionScope.Of</c>). Without it the connection is the user's.</summary>
    public string? Scope { get; init; }

    /// <summary>Feature 0047, DQ-276: for a search, where its filter begins in <paramref name="Target"/>, or its end without one (since DQ-432); left out for any other call, and on every call written before it.</summary>
    public int? FilterAt { get; init; }

    /// <summary>How many characters at the target's end Saffron added to leave git folders out; left out when none.</summary>
    public int? FilterAdded { get; init; }

    /// <summary>Feature 0047, DQ-238: with <paramref name="Source"/>, the project command's name; left out for any other call, and on every call written before it.</summary>
    public string? Name { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold a command, a file's contents or a path.</summary>
    public override string ToString() => nameof(ToolCallPayload);
}

/// <summary>Feature 0034, AC-7: one line the acceptance card showed, in its request (review round 2, Major 1).</summary>
public sealed record AskedCommandPayload(string Name, string Line, string Source, string? ShadowedBy);

/// <summary>A <c>tool_result</c>; its event's <c>ref_seq</c> is the call's seq.</summary>
/// <param name="Output">The result's text, or null when it is in the blob the event's <c>blob_ref</c> names.</param>
/// <param name="Tail">Only for failed and denied, and an interrupted call of a connection's tool: the last two non-empty lines, at most 200 characters.</param>
/// <param name="ExitCode">Null from an adapter that reports no exit codes.</param>
/// <param name="Decision">One of <see cref="ToolDecisions"/> when the user decided the call, or a rule they made allowed it; else null (DQ-41).</param>
/// <param name="Network">Feature 0024, AC-6: true when the run had the network, which the user allowed; else left out.</param>
/// <param name="Reached">Feature 0025, AC-10: the first registries the run's proxy reached, for the user's row; else left out.</param>
/// <param name="ReachedMore">How many more it reached; left out when none.</param>
/// <param name="Refused">The first hosts it refused; else left out.</param>
/// <param name="RefusedMore">How many more it refused; left out when none.</param>
public sealed record ToolResultPayload(
    string CallId, string Outcome, int OutputChars, string? Output, bool OutputTruncated, int OmittedBlocks, string? Tail = null, int? ExitCode = null, string? Decision = null,
    bool? Network = null, string[]? Reached = null, int? ReachedMore = null, string[]? Refused = null, int? RefusedMore = null, string? Source = null)
{
    /// <summary>Feature 0047, DQ-238: with <paramref name="Source"/>, the project command's name.</summary>
    public string? Name { get; init; }

    /// <summary>Feature 0038, AC-10: for a check of one of Saffron's own files, <c>loads</c> or <c>does_not_load</c>; left out for any other call, and when it gave no answer.</summary>
    public string? Check { get; init; }

    /// <summary>
    /// Feature 0044, AC-8: for a command, how it ended: <c>exited</c>, <c>stopped</c>, <c>timed_out</c>, <c>unknown</c> or <c>not_started</c>. Left out for
    /// any other call, and on every result written before it.
    /// </summary>
    public string? Ended { get; init; }

    /// <summary>
    /// Feature 0045, AC-15: for a command that ran, the folder it started in, below the thread's own; empty for that one itself. Left out for any other call, and on every result
    /// written before it. A path of the user's (confidential).
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>Feature 0046, AC-13: what the checker answered for the command, for its row; left out for any other call.</summary>
    public CheckedPayload? Checker { get; init; }

    /// <summary>
    /// Feature 0047: the one or two lines Saffron says under the row (<see cref="WhyLines"/>); left out when it says none, and on every result written before it. The
    /// second can hold a path of the user's (confidential). Like <c>Tail</c> it is the user's only: nothing that builds a prompt reads either (D-S24).
    /// </summary>
    public string[]? Why { get; init; }

    /// <summary>
    /// Feature 0051, AC-26: for a command that seems not to have started for want of a tool's version, what Saffron says of it (<see cref="ToolCallItem.Note"/>); left out for any
    /// other. It can hold a program, a version and a CI file's name of the project's (confidential).
    /// </summary>
    public string? Note { get; init; }

    /// <summary>
    /// Feature 0051, AC-20: for a check of a repository with more than one project, what it covered and what it didn't (<see cref="CheckCovered"/>), with folders' names in them (confidential);
    /// left out for any other.
    /// </summary>
    public string[]? Covered { get; init; }

    /// <summary>With <see cref="Covered"/>.</summary>
    public string[]? NotCovered { get; init; }

    /// <summary>Feature 0047, DQ-534: with <see cref="Why"/>, the text the agent was told; left out for a command that ran, and on every result written before it.</summary>
    public string? Told { get; init; }

    /// <summary>With <see cref="Told"/>, what the user alone is told: like <see cref="Why"/>, nothing that builds a prompt reads it.</summary>
    public string? Apart { get; init; }

    /// <summary>How it ended alone: a log or an exception must never hold output, a path or a reason.</summary>
    public override string ToString() => $"{nameof(ToolResultPayload)} {Outcome}";
}

/// <summary>One folder and the line that runs in it, as a check of several projects asks (feature 0051, AC-13). Confidential: never logged.</summary>
/// <param name="Allowed">The thread's rules allowed it before, so the user isn't asked about it.</param>
public sealed record CheckLinePayload(string Folder, string Kind, string Line, bool Allowed)
{
    public override string ToString() => nameof(CheckLinePayload);
}

/// <summary>What the checker answered for a command (feature 0046).</summary>
/// <param name="Allowed">False when it refused.</param>
/// <param name="Reason">Its words, cleaned (confidential): never the user's note, never logged.</param>
/// <param name="Network">True when the command asked for the network: for <see cref="Sites"/>, never for all of it.</param>
/// <param name="Registries">With <paramref name="Network"/>: true when the run had the user's package registries besides. A <c>decision</c> holds what was so then, a <c>tool_result</c> what the run was given.</param>
public sealed record CheckedPayload(bool Allowed, string Reason, bool? Network = null, bool? Registries = null)
{
    /// <summary>
    /// Feature 0056, AC-1: the exact model that answered, as the provider's metadata names it (every one, if it names several), hidden characters as codes; empty when it named
    /// none. Left out on every event written before it.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>
    /// Feature 0056, AC-3: with <paramref name="Network"/>, the sites the command asked for, in canonical ASCII form and sorted, which are the ones opened when it was allowed
    /// (confidential). Left out on every event written before it: they are then read from the command's own text.
    /// </summary>
    public IReadOnlyList<string>? Sites { get; init; }

    /// <summary>Which way alone: a log or an exception must never hold the reason or a site.</summary>
    public override string ToString() => $"{nameof(CheckedPayload)} {(Allowed ? "allowed" : "refused")}";
}

/// <summary>A <c>request</c> (feature 0003, section 5.2): written only when the user is asked; its event's <c>ref_seq</c> is the call's seq.</summary>
/// <param name="Reason">Why the thread needs the user: <c>approval</c>.</param>
/// <param name="Rule">The catching rule, <c>ask:every_command</c>.</param>
/// <param name="Offer">What Always allow would store: <c>prefix</c>, <c>exact</c> or <c>none</c>.</param>
/// <param name="OfferWords">The prefix's words, or null. Confidential, like the command: never logged.</param>
/// <param name="Kind">
/// Null for a tool call's request. <c>gate</c> for a workflow's sign-off (feature 0016, section 5), which names its step in
/// <paramref name="Step"/> and has no call, tool, rule or offer (each empty). <c>rounds_exhausted</c> for a loop that asks
/// when its rounds ran out (section 4), with no step either.
/// </param>
public sealed record RequestPayload(
    string CallId, string Tool, string Reason, string Rule, string Offer, IReadOnlyList<string>? OfferWords, string? Kind = null, string? Step = null)
{
    /// <summary>A gate's request (feature 0016, section 5).</summary>
    public static RequestPayload ForGate(string step) => new(string.Empty, string.Empty, WorkflowDecisions.Gate, string.Empty, string.Empty, OfferWords: null, WorkflowDecisions.Gate, step);

    /// <summary>
    /// Feature 0034, AC-7: Saffron's question whether the project's commands from its file or an agent are accepted, with the
    /// content it asks about: the file's SHA-256 and the agent-named set's, each null when that part is not asked about.
    /// </summary>
    public static RequestPayload ForProjectCommands(Projects.CommandsAsked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return new(string.Empty, string.Empty, WorkflowDecisions.ProjectCommands, string.Empty, string.Empty, OfferWords: null, WorkflowDecisions.ProjectCommands)
        {
            FileSha256 = asked.FileSha256,
            AgentSha256 = asked.AgentSha256,
            Commands = [.. asked.Lines.Select(line => new AskedCommandPayload(line.Name, line.Line, SourceName(line.Source), line.ShadowedBy is Projects.ProjectCommandSource by ? SourceName(by) : null))],
        };
    }

    /// <summary>
    /// Feature 0034, AC-7 (review round 2, Major 1): the lines the card showed, so a restart shows the same card and Accept
    /// accepts what was shown. Null on every other request.
    /// </summary>
    public IReadOnlyList<AskedCommandPayload>? Commands { get; init; }

    /// <summary>Feature 0051, AC-13: for a check of several projects, every folder and line that would run: the user's answer counts only for these. Null on every other request.</summary>
    public IReadOnlyList<CheckLinePayload>? Lines { get; init; }

    /// <summary>What the card asked, read back from its request; null when it is not the card's or its lines cannot be read.</summary>
    public Projects.CommandsAsked? AskedCommands()
    {
        if (Kind != WorkflowDecisions.ProjectCommands || Commands is null)
        {
            return null;
        }

        List<Projects.CommandAsked> lines = [];
        foreach (AskedCommandPayload line in Commands)
        {
            if (SourceNamed(line.Source) is not Projects.ProjectCommandSource source)
            {
                return null;
            }

            lines.Add(new Projects.CommandAsked(line.Name, line.Line, source, line.ShadowedBy is null ? null : SourceNamed(line.ShadowedBy)));
        }

        return new Projects.CommandsAsked(FileSha256, AgentSha256, lines);
    }

    private static string SourceName(Projects.ProjectCommandSource source) => source switch
    {
        Projects.ProjectCommandSource.Detected => "detected",
        Projects.ProjectCommandSource.Agent => "agent",
        Projects.ProjectCommandSource.User => "user",
        _ => "repository",
    };

    private static Projects.ProjectCommandSource? SourceNamed(string name) => name switch
    {
        "detected" => Projects.ProjectCommandSource.Detected,
        "agent" => Projects.ProjectCommandSource.Agent,
        "user" => Projects.ProjectCommandSource.User,
        "repository" => Projects.ProjectCommandSource.Repository,
        _ => null,
    };

    /// <summary>Feature 0034, AC-7: the project commands file's SHA-256 the question asks to accept; null for none.</summary>
    public string? FileSha256 { get; init; }

    /// <summary>Feature 0034, AC-7: the agent-named set's SHA-256 the question asks to accept; null for none.</summary>
    public string? AgentSha256 { get; init; }

    /// <summary>A loop's request when its rounds ran out with <c>on_exhausted: ask</c> (feature 0016, section 4): no step, call, tool, rule or offer.</summary>
    /// <remarks>
    /// Feature 0028: with why the loop ended (<paramref name="ended"/>; none for rounds used, as before) and the blocked step,
    /// so the question is asked the same way after a restart.
    /// </remarks>
    public static RequestPayload ForRoundsExhausted(string? ended = null, string? step = null) =>
        new(string.Empty, string.Empty, WorkflowDecisions.RoundsExhausted, string.Empty, string.Empty, OfferWords: null, WorkflowDecisions.RoundsExhausted, step)
        {
            Ended = ended,
        };

    /// <summary>Feature 0028: a loop's request, why the loop ended: <c>unchanged</c> or <c>blocked</c>; null for its rounds used.</summary>
    public string? Ended { get; init; }

    /// <summary>Feature 0028, AC-5: a loop's request, true when the blocked step is outside any loop.</summary>
    public bool? Held { get; init; }

    /// <summary>ADR 0069, amendment 2: a loop's request, true when the blocked agent's round changed the folder and ran to its end.</summary>
    public bool? RoundRan { get; init; }

    /// <summary>ADR 0069, amendment 2: a loop's request, true when that round also met the loop's condition.</summary>
    public bool? Met { get; init; }

    /// <summary>Feature 0031, AC-3: the thread allowance the card offers (<c>reading</c>, <c>builds_and_tests</c>); null for none.</summary>
    public string? Allowance { get; init; }

    /// <summary>Feature 0046: where the checker answers, why this is the user's: one of the closed set of codes the log has (<see cref="CheckerOutcomes"/>).</summary>
    public string? Checker { get; init; }

    /// <summary>
    /// Feature 0056, AC-2: with <see cref="Checker"/>, the model's words when it left the request to the user or refused a workflow's step, as the card has them (confidential).
    /// Left out when it gave no answer that counts, and on every request written before it.
    /// </summary>
    public string? CheckerReason { get; init; }

    /// <summary>
    /// With <see cref="CheckerReason"/>, the model that gave it, as <see cref="CheckedPayload.Model"/>. Where the card asks for a yes to another model or says that one failed Saffron's
    /// test, that model, as the card names it; left out when it has no name.
    /// </summary>
    public string? CheckerModel { get; init; }

    /// <summary>
    /// Feature 0056, AC-3: for a command that asks for the network, the sites it asks for, as <see cref="CheckedPayload.Sites"/> are; never empty: <see cref="NoSites"/> says why there are none.
    /// Left out for any other, and on every request written before it.
    /// </summary>
    public IReadOnlyList<string>? Sites { get; init; }

    /// <summary>For a command that asks for the network and has no <see cref="Sites"/>, why: one of <see cref="NoSitesCodes"/>.</summary>
    public string? NoSites { get; init; }

    /// <summary>Its rule alone: a log or an exception must never hold a command's words, a reason or a site.</summary>
    public override string ToString() => $"{nameof(RequestPayload)} {Rule}";
}

/// <summary>Why a request for the network has no sites (feature 0056, AC-3).</summary>
public static class NoSitesCodes
{
    /// <summary>Saffron could take the command apart, and it names no site in a form Saffron reads.</summary>
    public const string NoneRead = "none_read";

    /// <summary>Saffron couldn't read the command, or it is longer than Saffron reads: it may name some.</summary>
    public const string NotRead = "not_read";
}

/// <summary>A <c>checker_switched</c> (feature 0046, AC-1): the user turned the checker on or off for the thread, or confirmed another model.</summary>
/// <param name="Model">The model as its provider lists it; null when off.</param>
/// <param name="Untested">True when the user turned it on after the warning that the model hasn't passed Saffron's test.</param>
public sealed record CheckerSwitchedPayload(bool On, string? Model = null, bool? Untested = null)
{
    /// <summary>Feature 0056, AC-14: which words the user turned it on under, one of <see cref="CheckerExplanations"/>; left out for the first, when it is off, and on every event written before it.</summary>
    public int? Explanation { get; init; }
}

/// <summary>An <c>allowance_given</c> or <c>allowance_withdrawn</c> (feature 0031, AC-7): the allowance's name and nothing else.</summary>
public sealed record AllowancePayload(string Allowance)
{
    /// <summary>Feature 0039, AC-8: for a connection's tool, the user's name for the connection. The tool is the call's, which the decision before it names.</summary>
    public string? Connection { get; init; }

    /// <inheritdoc cref="ToolCallPayload.Scope"/>
    public string? Scope { get; init; }
}

/// <summary>
/// A <c>decision</c> (section 5.2): every answer the hub returns; its event's <c>ref_seq</c> is the call's seq. A workflow's
/// own question (feature 0016, section 4) has no call: <paramref name="Kind"/> names it (<c>rounds_exhausted</c>) and
/// <paramref name="Outcome"/> is the answer's word.
/// </summary>
/// <param name="RequestSeq">The <c>request</c> it answers, when the user was asked.</param>
/// <param name="Outcome"><c>allow</c> or <c>deny</c>.</param>
/// <param name="By">One of <see cref="Permissions.PermissionBy"/>.</param>
/// <param name="Rule">A fixed rule's code or a thread rule's id, or null.</param>
/// <param name="Scope">For the user's allow: <c>once</c> or <c>always</c>; else null.</param>
/// <param name="Note">The user's deny note, or null: the user's own words (confidential).</param>
/// <param name="Kind">Null for a tool call's decision; <c>rounds_exhausted</c> for a loop's.</param>
/// <param name="Network">
/// Feature 0024, AC-6: for the user's answer to a command that asked for the network, whether they granted it (Allow with
/// network) or not (Run without network, Deny); left out for any other. Granted, it was the whole network, and <c>true</c> keeps
/// that meaning: a yes to anything less is never written so, but in a field of its own.
/// </param>
public sealed record DecisionPayload(string? CallId, long? RequestSeq, string Outcome, string By, string? Rule, string? Scope, int NoteChars, string? Note, string? Kind = null, bool? Network = null)
{
    /// <summary>Feature 0046: true for the user's own answer to a command's card, from which the checker's counts begin again (AC-15); left out for any other.</summary>
    public bool? Command { get; init; }

    /// <summary>Feature 0046, AC-12: for a decision <c>by</c> the checker, its answer.</summary>
    public CheckedPayload? Checker { get; init; }

    /// <summary>
    /// Feature 0046, AC-15: a digest of the command and the folder it starts in, by which the same one is known again, its text kept elsewhere or not. For a refusal of the checker's and
    /// for the user's own answer to a command's card; left out for any other.
    /// </summary>
    public string? CommandKey { get; init; }

    /// <summary>As <see cref="CommandKey"/>, for the user's answer to a check of several projects: one for each folder and line they were asked about (feature 0051, AC-13).</summary>
    public IReadOnlyList<string>? CommandKeys { get; init; }

    /// <summary>Feature 0056, AC-8: true for the user's answer to the card of a workflow's own <c>run</c> step; left out for an agent's command, and in what was stored before.</summary>
    public bool? Step { get; init; }

    /// <summary>Who and which way alone: a log or an exception must never hold the user's note, a reason or a site.</summary>
    public override string ToString() => $"{nameof(DecisionPayload)} {By} {Outcome}";
}

/// <summary>What a workflow's own decision answers, and its answers' words (feature 0016, section 4).</summary>
public static class WorkflowDecisions
{
    public const string RoundsExhausted = "rounds_exhausted";

    /// <summary>What a gate's request and decision answer (feature 0016, section 5); the decision's outcome is the answer's word.</summary>
    public const string Gate = "gate";

    /// <summary>Feature 0034, AC-7: what the acceptance card's request and decision answer; the decision's outcome is the answer's word.</summary>
    public const string ProjectCommands = "project_commands";

    public const string OneMoreRound = "one_more_round";
    public const string Accept = "accept";
    public const string Stop = "stop";
}

/// <param name="AgentHash">The SHA-256 of the thread's copy of its agent file (feature 0007, AC-11); null for the built-in assistant.</param>
/// <param name="Attempt">Feature 0008, section 5: 2 for the step that asks an agent again; absent is 1.</param>
/// <param name="Step">Feature 0013, section 4.2: the workflow step's id; null for a one-agent thread and a message after a workflow's end.</param>
/// <param name="Path">With <paramref name="Step"/>: where the step is in the workflow, an index per level.</param>
/// <param name="Begins">True when this starts a new execution of <paramref name="Step"/> (the thread's start or a handoff); a retry or resume does not.</param>
/// <param name="Given">With <paramref name="Begins"/>: the size in characters of the message the step was sent. The message itself is not stored (feature 0013, section 4.2).</param>
/// <param name="Round">Feature 0016, section 4: the round of the innermost loop the step runs in; null outside a loop.</param>
/// <param name="Number">Feature 0016: the step's number in file order, its header's "Step N"; absent on 4a's events, whose number is the path's first index plus one.</param>
/// <param name="Frames">Feature 0016, section 2: the cursor the step runs at, so that a step begun again in a later round is told apart.</param>
/// <param name="AgentRoot">
/// ADR 0063, point 11: the root the step's agent was copied from (<c>project</c>, <c>home</c> or <c>saffron</c>); null for the
/// built-in assistant, a gate, a run or a report, and on events written before it. A review counts only from a trusted root.
/// </param>
/// <param name="WorkflowRoot">The root the thread's workflow was copied from; null for a one-agent thread.</param>
/// <param name="Resumed">
/// ADR 0065, point 4: on an agent step that starts again without <paramref name="Begins"/>: true when it went on in its session, sent only
/// words; false when it was sent all it is given again. True beside <paramref name="Begins"/> too, were a step to begin with only words. Null on any other, and in a log written before it: then what it was sent is not known.
/// </param>
public sealed record StepStartedPayload(
    string Agent, string Model, string RunId, string? AgentHash = null, int? Attempt = null, string? Step = null, IReadOnlyList<int>? Path = null, bool? Begins = null,
    int? Given = null, int? Round = null, int? Number = null, IReadOnlyList<CursorFrame>? Frames = null, string? AgentRoot = null, string? WorkflowRoot = null,
    bool? Resumed = null);

/// <param name="Output">Feature 0008, section 5: on a completed agent step, the JSON it returned, its fields in declaration order. Confidential: never logged.</param>
/// <param name="Types">With <paramref name="Output"/>: each top-level field's declared type (<c>text</c>, <c>one_of</c>, ...), for the thread's returned block.</param>
/// <param name="Problems">On <c>output_invalid</c>, and on the failure that follows a second miss: Saffron's reasons, naming fields, never a value.</param>
/// <param name="Step">Feature 0013: the workflow step's id, as on its <c>step_started</c>; null otherwise.</param>
/// <param name="Diff">
/// Feature 0018, DQ-195: for an agent step given <c>thread.diff</c>, the characters of the diff it was sent. Written at its
/// end: the diff is read from the snapshot taken after <c>step_started</c>. A size only, never the diff.
/// </param>
/// <param name="DiffNone">
/// Feature 0018, DQ-195: true when such a step was sent no diff ("(none)": nothing changed, or the thread takes no snapshot).
/// Both this and <paramref name="Diff"/> are null in a log written before either was, and on a step not given the diff.
/// </param>
/// <param name="Skipped">
/// Feature 0035, AC-3: a step Saffron began and then passed over, with the reason as a code (<c>nothing_to_publish</c>); its
/// output is what it returns when it does nothing. Stages draws it as a skip. Null for a step that ran.
/// </param>
/// <param name="SessionBegan">
/// Issue #80: false when the agent's turn ended before its session began, so the agent never had what it was sent; true when it began and
/// a workflow's step did not complete (ADR 0065, point 4). Null on any other that began, when it is not known (a kill, a refused start-up check, a log
/// written before this), and on a step of Saffron's own.
/// </param>
/// <param name="Stopped">Issue #80: true beside it when it was the user who stopped the turn, not Saffron closing: Retry never sends its words again.</param>
public sealed record StepFinishedPayload(
    string Outcome, JsonElement? Output = null, IReadOnlyDictionary<string, string>? Types = null, IReadOnlyList<string>? Problems = null, string? Step = null,
    int? Diff = null, bool? DiffNone = null, string? Skipped = null, bool? SessionBegan = null, bool? Stopped = null)
{
    /// <summary>Feature 0047, DQ-239: for <c>command-finder</c>, how many commands it found; left out when it gave no answer, and on any other step.</summary>
    public int? Found { get; init; }

    /// <summary>This payload with what <paramref name="given"/> says the step was sent for <c>thread.diff</c>; unchanged when null.</summary>
    internal StepFinishedPayload WithDiff(GivenDiff? given) =>
        given is null ? this : this with { Diff = given.Characters, DiffNone = given.Characters is null ? true : null };
}

/// <summary>What a step given <c>thread.diff</c> was sent: the diff's characters, or null when it was sent "(none)".</summary>
internal sealed record GivenDiff(int? Characters);

/// <summary>
/// A <c>report_written</c> (feature 0016, section 8; ADR 0063, point 10): the report's file name in the thread's reports folder
/// (<c>&lt;data&gt;/reports/&lt;thread&gt;/</c>). It is also the step's returned <c>path</c>, so agents and the provider never see the
/// data folder's path (infosec re-review of stream A, L-3). Older events hold a path relative to the working folder.
/// </summary>
public sealed record ReportWrittenPayload(string Path);

/// <summary>A <c>commit_made</c> (feature 0020, AC-6).</summary>
/// <param name="Commit">The commit's full id, in the user's repository.</param>
/// <param name="Tree">
/// The tree the commit holds, as git made it, hooks' changes included (re-review of stream A). Before <paramref name="ReviewedTree"/>
/// was written, the snapshot tree that was reviewed.
/// </param>
/// <param name="Reviews">The reviewer executions that covered the tree, one per requirement of the rule; null without review.</param>
/// <param name="WithoutReview">True when the user chose "Commit without review".</param>
/// <param name="Message">The message Saffron gave git (a hook may have added to it). Confidential: never logged.</param>
/// <param name="HooksRan">True when the user's hooks were allowed to run; false when every hook was skipped (ADR 0063, point 9).</param>
/// <param name="ChangedByHooks">True when the commit's tree is not the one staged for it: a hook changed or staged files (R-073).</param>
/// <param name="ReviewedTree">
/// The snapshot tree, in the thread's store, that the commit was checked against: the next commit's files are counted from it,
/// less those a hook settled. Null on events written before it; <paramref name="Tree"/> is then that tree.
/// </param>
/// <param name="WithoutHooks">True when the user pressed "Commit without hooks" (ADR 0075, amendment 8).</param>
public sealed record CommitMadePayload(
    string Commit, string Tree, string Branch, string Message, IReadOnlyList<CommitReviewPayload>? Reviews = null, bool? WithoutReview = null,
    bool? HooksRan = null, bool? ChangedByHooks = null, string? ReviewedTree = null, IReadOnlyList<CommitStepPayload>? Steps = null, bool? WithoutHooks = null);

/// <summary>One step of the steps-ran summary a commit was made with: its name and how it ran (feature 0020, AC-7).</summary>
public sealed record CommitStepPayload(string Name, Contracts.Commits.StepRanStatus Status);

/// <summary>A <c>branch_pushed</c> (feature 0035, AC-11; PIA 0004). Never a URL, a credential or git's words.</summary>
/// <param name="Remote">The remote's name, as the user's configuration names it.</param>
/// <param name="Branch">The local branch pushed, without <c>refs/heads/</c>.</param>
/// <param name="Destination">The branch it went to on the remote, without <c>refs/heads/</c>.</param>
/// <param name="Commit">The commit pushed.</param>
/// <param name="HooksRan">The user's <c>pre-push</c> hooks were allowed to run.</param>
/// <param name="SetUpstream">The push set the branch's upstream.</param>
/// <param name="WithoutHooks">True when the user pressed "Push without hooks" (ADR 0075, amendment 8).</param>
public sealed record BranchPushedPayload(string Remote, string Branch, string Destination, string Commit, bool HooksRan, bool SetUpstream, bool? WithoutHooks = null);

/// <summary>A <c>pull_request_opened</c> (feature 0036, AC-8; PIA 0005). Never the title, body, repository or address.</summary>
/// <param name="Host">The host's name, such as <c>github.com</c>.</param>
/// <param name="HeadCommit">The commit the pull request's head was at, as the host reported it.</param>
/// <param name="AlreadyOpen">It was open before Saffron asked: Saffron opened nothing.</param>
public sealed record PullRequestOpenedPayload(string Host, int Number, bool Draft, string HeadCommit, bool AlreadyOpen);

/// <summary>A <c>checks_finished</c> (feature 0036, AC-10): one of <see cref="ChecksConclusions"/>, the counts and how long Saffron waited.</summary>
public sealed record ChecksFinishedPayload(string Conclusion, int Total, int Passed, int Failed, int Running, long WaitedMs);

/// <summary>A <c>worktree_removed_after_merge</c> (feature 0036, AC-12): whether the local branch was deleted too. Never the remote's.</summary>
public sealed record WorktreeRemovedPayload(bool BranchDeleted);

/// <summary>A <c>worktree_kept</c> (feature 0036, AC-11 and AC-12): why the merge watch kept everything.</summary>
public sealed record WorktreeKeptPayload(string Reason);

/// <summary>How a wait for checks ended (feature 0036, AC-10).</summary>
public static class ChecksConclusions
{
    public const string Passed = "passed";

    public const string Failed = "failed";

    /// <summary>No check appeared in the first 5 minutes.</summary>
    public const string None = "none";

    /// <summary>60 minutes passed.</summary>
    public const string StoppedWaiting = "stopped_waiting";
}

/// <summary>Why the merge watch kept the worktree and the branch (feature 0036, AC-11 and AC-12).</summary>
public static class WorktreeKeptReasons
{
    /// <summary>The branch is not at the commit Saffron last pushed for the thread.</summary>
    public const string BranchMoved = "branch_moved";

    /// <summary>The work tree has uncommitted changes, or untracked files that are not ignored.</summary>
    public const string WorkTreeChanged = "work_tree_changed";

    /// <summary>The pull request was closed without merging.</summary>
    public const string ClosedUnmerged = "closed_unmerged";

    /// <summary>14 days passed since the pull request opened.</summary>
    public const string WatchExpired = "watch_expired";

    /// <summary>Git could not remove the worktree.</summary>
    public const string RemovalFailed = "removal_failed";

    /// <summary>Issue #48: git was not asked to, as a hook in git's configuration is set in, or reaches into, a folder an agent can write.</summary>
    public const string HooksReachTree = Git.WorktreeCodes.HooksReachTree;

    /// <summary>The worktree was not checked for changes, as a filter of the user's configuration is where an agent can change it.</summary>
    public const string FiltersReachTree = Git.WorktreeCodes.FiltersReachTree;

    /// <summary>The worktree was not checked for changes, as the user's git settings file is in the project.</summary>
    public const string SettingsInProject = Git.WorktreeCodes.SettingsInProject;

    /// <summary>The worktree's <c>HEAD</c> has commits its branch lacks (feature 0057, AC-3).</summary>
    public const string HeadElsewhere = Git.WorktreeCodes.HeadElsewhere;
}

/// <summary>A review that covered a commit: the agent and its execution.</summary>
public sealed record CommitReviewPayload(string Agent, string StepExecutionId, string? Step = null);

/// <summary>A <c>review_waived</c> (feature 0020, AC-5): the tree the user committed without review.</summary>
public sealed record ReviewWaivedPayload(string Tree);

/// <summary>A <c>handoff</c> (feature 0013, section 4.2): from one step id to the next.</summary>
public sealed record HandoffPayload(string From, string To);

/// <summary>
/// A workflow thread's cursor (feature 0016, section 2; ADR 0058, point 1): <see cref="Frames"/> where the workflow is, a
/// frame per nested block; <see cref="LastRan"/> the step that ran last, written while no step is at the cursor (after the
/// end, at a gate, and at a loop whose rounds ran out), for a message then; absent there while no agent step has run (issue
/// #76). 4a wrote <see cref="Path"/> (one index) and
/// <see cref="Last"/>: such a cursor is read as one frame, and is never written again. <see cref="Baseline"/> is true when
/// the frames count Saffron's check before the change and its question before the workflow's blocks (feature 0023, AC-8); a
/// cursor written before it is read without them, as it was written.
/// </summary>
/// <remarks>
/// Feature 0028, AC-5: <c>held</c> when the step at the cursor ran and said it is blocked, outside any loop. Feature 0034,
/// AC-8: <c>finder</c> when the frames count Saffron's <c>command-finder</c> step first, and with <c>baseline</c> the check
/// before the change after it, skipped when it found none. Issue #36 (ADR 0069, amendment 5): <c>notes</c>, the seqs of the user's
/// messages the next agent step to run is sent after what it is given, until that step completes, and <c>notes_given</c> once its
/// session holds them. Never their text. Feature 0051, AC-15: <c>check_again</c> while the check at the cursor runs again before its
/// loop ends, for the projects that haven't passed on the files as they are.
/// </remarks>
public sealed record WorkflowCursor(
    IReadOnlyList<int>? Path = null, IReadOnlyList<int>? Last = null, IReadOnlyList<CursorFrame>? Frames = null, IReadOnlyList<CursorFrame>? LastRan = null,
    bool? Baseline = null, bool? Held = null, bool? Finder = null, IReadOnlyList<long>? Notes = null, bool? NotesGiven = null,
    bool? CheckAgain = null);

/// <summary>One frame of a cursor or a path as stored: <c>i</c>, and <c>round</c> or <c>branch</c> (<c>then</c>, <c>else</c>) when the cursor is inside the block.</summary>
public sealed record CursorFrame(int I, int? Round = null, string? Branch = null);

/// <summary>A <c>condition</c> (feature 0016, sections 3 and 4). Never a value.</summary>
/// <param name="Kind"><c>if</c> or <c>until</c>.</param>
/// <param name="Round">For <c>until</c>: the round that ended.</param>
public sealed record ConditionPayload(IReadOnlyList<CursorFrame> Path, string Kind, bool Result, int? Round = null)
{
    /// <summary>Feature 0028, AC-1: an <c>until</c> that was false, the round's fingerprint (a hash, never a value); null when not judged.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Feature 0028: an <c>until</c> that ended its loop, why: <c>rounds</c>, <c>unchanged</c> or <c>blocked</c>; null when it went round again.</summary>
    public string? Ended { get; init; }

    /// <summary>Feature 0051, AC-15: an <c>until</c> that was true, true when the loop's check runs again before the loop ends; null otherwise.</summary>
    public bool? CheckAgain { get; init; }

    /// <summary>Feature 0051, AC-15: an <c>until</c> that ended its loop with projects not checked as they are, the id of the check step the round passed over; null otherwise.</summary>
    public string? CheckPassedOver { get; init; }
}

/// <summary>A <c>skipped</c> (feature 0016, section 3): the step passed over and its path.</summary>
public sealed record SkippedPayload(string Step, IReadOnlyList<CursorFrame> Path, string? Reason = null);

public sealed record UsagePayload(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, long DurationMs, long ProviderDurationMs);

public sealed record StateChangedPayload(string From, string To, string? Reason = null);

/// <param name="RetryAfter">Unix milliseconds, when the provider said when to try again.</param>
public sealed record ErrorPayload(string Kind, bool Retryable, long? RetryAfter, string Code);

/// <param name="Kind"><c>worktree</c> or <c>checkout</c>.</param>
public sealed record WorkspacePayload(string Kind, string? Branch = null, string? BaseRef = null, string? BaseCommit = null);

/// <summary>A <c>snapshot</c> (feature 0005, section 7.2). Its event's <c>step_execution_id</c> is the turn's.</summary>
/// <param name="Kind">One of <see cref="Git.SnapshotKinds"/>: <c>baseline</c>, <c>late_baseline</c>, <c>before_turn</c> or <c>after_turn</c>.</param>
/// <param name="Outcome">One of <see cref="SnapshotOutcomes"/>: <c>written</c> or <c>failed</c>.</param>
/// <param name="N">The snapshot's number; null when it failed.</param>
/// <param name="Commit">The snapshot commit in the thread's store; null when it failed.</param>
/// <param name="Changed">The tree differs from the snapshot before it.</param>
/// <param name="Code">Why it failed: one of <see cref="Git.SnapshotCodes"/>. Null when written.</param>
/// <param name="Gap">An attempt failed since the snapshot before this one.</param>
/// <param name="Hooks">
/// On a written <c>baseline</c>: the fingerprint of a hooks folder inside the work tree as the thread started (ADR 0063, point 9),
/// or <c>outside</c>. A commit runs such a folder's hooks only while it is the same. Null when not read.
/// </param>
public sealed record SnapshotPayload(
    string Kind, string Outcome, int? N = null, string? Commit = null, bool? Changed = null, string? Code = null,
    bool? Gap = null, int? SkippedLarge = null, int? SkippedNested = null, int? SkippedOther = null, string? Hooks = null);

/// <summary>A <c>snapshot</c> event's outcome.</summary>
public static class SnapshotOutcomes
{
    public const string Written = "written";
    public const string Failed = "failed";
}

/// <summary>
/// The value of a <c>deletion.pending.&lt;threadId&gt;</c> setting: a thread whose rows are deleted and whose
/// folders may not be yet. Written with the row delete and removed when the folders are gone.
/// </summary>
/// <param name="Worktree">A New worktree thread's worktree (feature 0004, section 4.5), so a cut-short deletion is finished with the same choice.</param>
/// <param name="RemoveWorktree">True: the user chose to remove the worktree and its branch. False: Keep, which only unlocks.</param>
/// <param name="WorkingDirectory">A project thread's working folder, for the runtime's files named after it; null for a Scratchpad thread.</param>
/// <param name="WorkingDirectoryShared">A My checkout thread: the runtime's per-folder files are shared and left (R-041, Z-5).</param>
public sealed record PendingDeletion(
    string ProviderId, string? Session, long At, Git.WorktreeRecord? Worktree = null, bool RemoveWorktree = false, string? WorkingDirectory = null,
    bool WorkingDirectoryShared = false);

/// <summary>
/// The value of a <c>workspace.pending.&lt;threadId&gt;</c> setting (feature 0004, section 4.1): a worktree being made for a
/// thread that is not yet written. Removed in the transaction that writes the thread; one left at start is tidied.
/// </summary>
public sealed record PendingWorkspace(string ProjectId, string CommonDirectory, string Path, string Branch);

/// <summary>A <c>connection_left_out</c> event (feature 0039, AC-6).</summary>
/// <param name="Connection">The user's name for the connection; null when the whole file has a problem.</param>
/// <param name="Code">One of <c>ConnectionCodes</c>, or <c>tools_left_out</c>.</param>
/// <param name="Tools">How many tools; null when that is not what was left out, or not known.</param>
/// <param name="Scope">Feature 0040, AC-22: for a project's connection or file, whose it is (<c>ConnectionScope.Of</c>). Without it, the user's.</param>
/// <param name="Project">With <paramref name="Scope"/>, the project's name as it was then.</param>
public sealed record ConnectionLeftOutPayload(string? Connection, string Code, int? Tools = null, string? Scope = null, string? Project = null);

/// <summary>The value of a <c>provider.&lt;id&gt;.auth</c> setting.</summary>
public sealed record AuthSetting(string Status, long At);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MessagePayload))]
[JsonSerializable(typeof(AttachmentPayload))]
[JsonSerializable(typeof(IReadOnlyList<AttachmentPayload>))]
[JsonSerializable(typeof(StepStartedPayload))]
[JsonSerializable(typeof(StepFinishedPayload))]
[JsonSerializable(typeof(HandoffPayload))]
[JsonSerializable(typeof(ReportWrittenPayload))]
[JsonSerializable(typeof(CommitMadePayload))]
[JsonSerializable(typeof(BranchPushedPayload))]
[JsonSerializable(typeof(PullRequestOpenedPayload))]
[JsonSerializable(typeof(ChecksFinishedPayload))]
[JsonSerializable(typeof(WorktreeRemovedPayload))]
[JsonSerializable(typeof(WorktreeKeptPayload))]
[JsonSerializable(typeof(ReviewWaivedPayload))]
[JsonSerializable(typeof(ConnectionLeftOutPayload))]
[JsonSerializable(typeof(WorkflowCursor))]
[JsonSerializable(typeof(ConditionPayload))]
[JsonSerializable(typeof(SkippedPayload))]
[JsonSerializable(typeof(UsagePayload))]
[JsonSerializable(typeof(StateChangedPayload))]
[JsonSerializable(typeof(ErrorPayload))]
[JsonSerializable(typeof(ToolCallPayload))]
[JsonSerializable(typeof(ToolResultPayload))]
[JsonSerializable(typeof(RequestPayload))]
[JsonSerializable(typeof(AllowancePayload))]
[JsonSerializable(typeof(CheckerSwitchedPayload))]
[JsonSerializable(typeof(DecisionPayload))]
[JsonSerializable(typeof(WorkspacePayload))]
[JsonSerializable(typeof(SnapshotPayload))]
[JsonSerializable(typeof(AuthSetting))]
[JsonSerializable(typeof(PendingDeletion))]
[JsonSerializable(typeof(PendingWorkspace))]
[JsonSerializable(typeof(RuntimeSetting))]
[JsonSerializable(typeof(CheckerModelSetting))]
[JsonSerializable(typeof(Git.GitConsent))]
[JsonSerializable(typeof(string))]
public sealed partial class EventJson : JsonSerializerContext;

/// <summary>The names error kinds have in an <c>error</c> event: the enum's name in snake case.</summary>
public static class RunErrorNames
{
    private static readonly Dictionary<RunErrorKind, string> Names = Enum.GetValues<RunErrorKind>()
        .ToDictionary(kind => kind, kind => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()));

    public static string Of(RunErrorKind kind) => Names[kind];

    /// <summary>A name this build does not know reads as a provider error: the row is still an error row.</summary>
    public static RunErrorKind Parse(string name)
    {
        foreach ((RunErrorKind kind, string known) in Names)
        {
            if (string.Equals(known, name, StringComparison.Ordinal))
            {
                return kind;
            }
        }

        return RunErrorKind.ProviderError;
    }
}
