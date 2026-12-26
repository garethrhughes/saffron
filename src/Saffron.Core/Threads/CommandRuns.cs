using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;

namespace Saffron.Core.Threads;

/// <summary>
/// What a command's tab needs besides its output (feature 0044, AC-5, AC-7 and AC-8), worked out in one place for the live row and for the record: the
/// whole command from its call's input, and how it ended from its result.
/// </summary>
internal static class CommandRuns
{
    /// <summary>The run tool's field that holds the command, and a run step's own input's.</summary>
    internal const string CommandField = "command";

    private const string ExitedName = "exited";
    private const string StoppedName = "stopped";
    private const string TimedOutName = "timed_out";
    private const string UnknownName = "unknown";
    private const string NotStartedName = "not_started";

    /// <summary>A command that was asked for and has not begun.</summary>
    /// <param name="input">The call's input, whole; null when it isn't to hand.</param>
    /// <param name="target">What the row shows, for an input that holds no command that can be read.</param>
    public static CommandRun Asked(string? input, string target, CommandActor actor, string? actorName) =>
        new(CommandRules.ForDisplay(CommandIn(input) ?? target), CommandState.NotStarted, ExitCode: null, actor, actorName);

    /// <summary>Who runs a step's commands, from its <c>step_started</c>: a <c>run</c> step names no agent, and only the assistant has no agent file.</summary>
    public static (CommandActor Actor, string? Name) ActorOf(StepStartedPayload started) =>
        started.Agent.Length == 0 && started.Step is string step ? (CommandActor.RunStep, step)
        : started.AgentHash is null && started.AgentRoot is null ? (CommandActor.Assistant, null)
        : (CommandActor.Agent, started.Agent);

    /// <summary>How a command that ran to its end, timed out or lost its status ended.</summary>
    public static (CommandState State, int? ExitCode) EndOf(CommandResult result) =>
        result.SandboxFailure is not null ? (CommandState.NotStarted, null)
        : result.TimedOut ? (CommandState.TimedOut, null)
        : result.ExitCode is int code ? (CommandState.Exited, code)
        : (CommandState.Unknown, null);

    /// <summary>The run as its <c>tool_result</c> leaves it.</summary>
    /// <remarks>
    /// A result written before feature 0044 doesn't name an end. Its exit code does, and success is 0. A call that was cut off without a decision was never
    /// let through; past that nothing says whether it ran, so Saffron says it couldn't tell.
    /// </remarks>
    public static CommandRun Ended(CommandRun run, ToolResultPayload result)
    {
        CommandState state = result.Ended switch
        {
            ExitedName => CommandState.Exited,
            StoppedName => CommandState.Stopped,
            TimedOutName => CommandState.TimedOut,
            NotStartedName => CommandState.NotStarted,
            null => result switch
            {
                { ExitCode: not null } or { Outcome: ToolOutcomes.Succeeded } => CommandState.Exited,
                { Outcome: ToolOutcomes.Denied or ToolOutcomes.Refused } => CommandState.NotStarted,
                { Outcome: ToolOutcomes.Interrupted } when ToolDecisions.Parse(result.Decision) is ToolCallDecision.None or ToolCallDecision.DeniedByYou => CommandState.NotStarted,
                _ => CommandState.Unknown,
            },
            _ => CommandState.Unknown,
        };
        return run with { State = state, ExitCode = state == CommandState.Exited ? result.ExitCode ?? 0 : null };
    }

    /// <summary>An end as a <c>tool_result</c> names it.</summary>
    public static string NameOf(CommandState state) => state switch
    {
        CommandState.Exited => ExitedName,
        CommandState.Stopped => StoppedName,
        CommandState.TimedOut => TimedOutName,
        CommandState.NotStarted => NotStartedName,
        CommandState.Unknown => UnknownName,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not an end."),
    };

    private static string? CommandIn(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return null;
        }

        try
        {
            using JsonDocument parsed = JsonDocument.Parse(input);
            return parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.TryGetProperty(CommandField, out JsonElement command)
                && command.ValueKind == JsonValueKind.String ? command.GetString() : null;
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException)
        {
            // Cut at the blob's cap, or damaged (a lone surrogate): the row's own words stand in for it.
            return null;
        }
    }
}

/// <summary>A command that was let through, until its call's result is written (feature 0044). Its members but <see cref="Output"/> are under the thread's lock.</summary>
internal sealed class RunningCommand
{
    /// <summary>What it has printed, for the record; a stopped command's record is what is here when its turn ends.</summary>
    public CommandOutput Output { get; } = new();

    /// <summary>It has had its turn and runs, or ran.</summary>
    public bool Began { get; set; }

    /// <summary>The output its row was last given, for a view opened meanwhile.</summary>
    public ToolOutputChanged? Live { get; set; }
}

/// <summary>What the record keeps of a command whose call closed: how it ended, and its output, inline or in a blob written before the event that names it.</summary>
/// <param name="Length">Every character it wrote, kept or not.</param>
internal sealed record KeptCommand(CommandState State, int? ExitCode, string? Output, string? BlobHash, int Length, bool Truncated, string? Tail)
{
    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(KeptCommand);
}
