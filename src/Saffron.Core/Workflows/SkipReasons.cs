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

    /// <summary>The command whose skip means that no tests ran.</summary>
    private const string CheckCommand = "check";
}
