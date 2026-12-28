namespace Saffron.Core.Workflows;

/// <summary>
/// Why a step was skipped when no <c>if</c> passed it over (ADR 0064): a code kept in the <c>skipped</c> event, and the line
/// Stages, the report and the event log say for it.
/// </summary>
public static class SkipReasons
{
    /// <summary>An optional <c>run: project.commands.&lt;name&gt;</c> whose command the project does not have.</summary>
    public const string NoCommand = "no_command";

    /// <summary>
    /// Feature 0035, AC-3: a <c>publish</c> step whose thread had nothing to commit and nothing to push (the branch not ahead of
    /// its destination, or no remote). Kept on the step's <c>step_finished</c>, since Saffron began the step to find it out.
    /// </summary>
    public const string NothingToPublish = "nothing_to_publish";

    /// <summary>The line for <see cref="NothingToPublish"/> (provisional, with DQ-243).</summary>
    public const string NothingToPublishLine = "Nothing to commit or push.";

    /// <summary>The same on the step's pill (feature 0047, DQ-485).</summary>
    private const string NothingToPublishPill = "Skipped: nothing to commit or push.";

    /// <summary>"No check command; no tests ran." for <c>check</c>; "No &lt;name&gt; command; it did not run." for any other.</summary>
    public static string Line(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command == CheckCommand ? "No check command; no tests ran." : $"No {command} command; it did not run.";
    }

    /// <summary>What a headline adds when <paramref name="command"/> was skipped: ", no tests ran" for check; ", no &lt;name&gt; command" otherwise.</summary>
    public static string HeadlineSuffix(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command == CheckCommand ? ", no tests ran" : $", no {command} command";
    }

    /// <summary>
    /// The new-thread menu's line for a workflow that will skip <paramref name="commands"/>: "No check command; no tests will
    /// run." for check, "No &lt;name&gt; command; it will not run." otherwise, joined by a space.
    /// </summary>
    public static string MenuLine(IEnumerable<string> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        return string.Join(' ', commands.Select(command => command == CheckCommand ? "No check command; no tests will run." : $"No {command} command; it will not run."));
    }

    /// <summary>
    /// The line for a skip with <paramref name="reason"/> of <paramref name="block"/>, or null for a branch not taken, a reason
    /// this build does not know, or a step that is not a project's command.
    /// </summary>
    public static string? LineFor(string? reason, WorkflowBlock? block) => (reason, block) switch
    {
        (NoCommand, RunBlock { ProjectCommand: string command }) => Line(command),
        (NothingToPublish, PublishBlock) => NothingToPublishLine,
        _ => null,
    };

    /// <summary>
    /// Why a step was skipped, on its pill in the strip (DQ-209; the words are infosec's of round E): a missing command, a <c>publish</c> with nothing to do, or a branch not taken,
    /// which has no reason. Never that a condition was false: an <c>else</c> is passed over because it was true. For a reason this build does not know, only that it was skipped.
    /// </summary>
    public static string PillLine(string? reason, WorkflowBlock? block) => (reason, block) switch
    {
        (null, _) => "Skipped: its branch wasn't taken.",
        (NoCommand, RunBlock { ProjectCommand: string command }) =>
            command == CheckCommand ? "Skipped: no check command, so no tests ran." : $"Skipped: no {command} command, so it did not run.",
        (NothingToPublish, PublishBlock) => NothingToPublishPill,
        _ => "Skipped.",
    };

    /// <summary>The command whose skip means that no tests ran.</summary>
    private const string CheckCommand = "check";
}
