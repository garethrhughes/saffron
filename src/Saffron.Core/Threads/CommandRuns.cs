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
    /// <param name="isInputCut">The input was too long to be kept whole, so what is read from it is no command to rely on.</param>
    public static CommandRun Asked(string? input, string target, CommandActor actor, string? actorName, bool isInputCut = false)
    {
        string? command = CommandIn(input);
        (string shown, bool isCut, bool holdsCodes) = Shown(command ?? target);
        return new CommandRun(shown, CommandState.NotStarted, ExitCode: null, actor, actorName) { IsWhole = command is not null && !isCut && !isInputCut, HoldsCodes = holdsCodes };
    }

    /// <summary>The most of a command its tab is given, as many characters as are shown of a running command's output.</summary>
    internal const int MostShownCharacters = LiveOutput.Characters;

    /// <summary>The command as it is drawn; a longer one is cut, never inside a character's code, and says how much was left as a cut line does.</summary>
    private static (string Text, bool IsCut, bool HoldsCodes) Shown(string command)
    {
        // What is drawn is never shorter than what it is drawn from, so nothing past this can be in it.
        string start = command.Length <= MostShownCharacters ? command : command[..(MostShownCharacters + 1)];
        int[] shownAt = new int[start.Length + 1];
        string shown = CommandRules.ForDisplay(start, shownAt);
        if (start.Length == command.Length && shown.Length <= MostShownCharacters)
        {
            return (shown, false, HoldsCodes(command, shown));
        }

        int kept = start.Length;
        while (shownAt[kept] > MostShownCharacters)
        {
            kept--;
        }

        if (kept > 0 && shownAt[kept] == shownAt[kept - 1])
        {
            // Between the halves of a surrogate pair.
            kept--;
        }

        return (shown[..shownAt[kept]] + OutputText.CutMarker(command.Length - kept), true, HoldsCodes(command[..kept], shown[..shownAt[kept]]));

        // One that has a code's own letters in it is drawn as it is.
        static bool HoldsCodes(string command, string shown) => shown.Length != command.Length;
    }

    /// <summary>Who runs a step's commands, from its <c>step_started</c>: a <c>run</c> step names no agent, and only the assistant has no agent file.</summary>
    public static (CommandActor Actor, string? Name) ActorOf(StepStartedPayload started) =>
        started.Agent.Length == 0 && started.Step is string step ? (CommandActor.RunStep, step)
        : started.AgentHash is null && started.AgentRoot is null ? (CommandActor.Assistant, null)
        : (CommandActor.Agent, started.Agent);

    /// <summary>How a command that ran to its end, timed out or lost its status ended.</summary>
    public static (CommandState State, int? ExitCode) EndOf(CommandResult result) =>
        result.SandboxFailure is not null || result.FolderGone ? (CommandState.NotStarted, null)
        : result.TimedOut ? (CommandState.TimedOut, null)
        : result.ExitCode is int code ? (CommandState.Exited, code)
        : (CommandState.Unknown, null);

    /// <summary>How a command that Saffron cut off, or lost, before it had an end is recorded.</summary>
    public static CommandState CutOff(bool stopped) => stopped ? CommandState.Stopped : CommandState.Unknown;

    /// <summary>
    /// What the record keeps of a command as its call closes, looked at again under the thread's lock: <paramref name="kept"/>, or, for one that began or ended since
    /// that was made, how it stands now, its output left out and marked cut. Null for one that never began.
    /// </summary>
    public static KeptCommand? AtClose(KeptCommand? kept, RunningCommand? running, CommandResult? ran, bool stopped)
    {
        return kept ?? (ran is not null ? WithoutOutput(EndOf(ran), ran.TotalCharacters)
            : running is { Began: true } ? WithoutOutput((CutOff(stopped), null), running.Output.TotalCharacters)
            : null);

        static KeptCommand WithoutOutput((CommandState State, int? ExitCode) end, long length) =>
            new(end.State, end.ExitCode, Output: string.Empty, BlobHash: null, (int)Math.Min(length, int.MaxValue), Truncated: length > 0, Tail: null);
    }

    /// <summary>The run as its <c>tool_result</c> leaves it.</summary>
    /// <remarks>
    /// A result written before feature 0044 doesn't name an end. Its exit code does, and success is 0. A call that was cut off without a decision was never
    /// let through; past that nothing says whether it ran, so Saffron says it couldn't tell. One that names <c>exited</c> without its code is damaged.
    /// </remarks>
    public static CommandRun Ended(CommandRun run, ToolResultPayload result)
    {
        CommandState state = result.Ended switch
        {
            ExitedName => result.ExitCode is null ? CommandState.Unknown : CommandState.Exited,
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

    /// <summary>
    /// The folder of a command that ran, below the thread's; null for one that didn't, and for one from before feature 0045, whose folder nobody kept (AC-15a).
    /// </summary>
    public static string? RanIn(ToolResultPayload result) => result.Ended is null or NotStartedName ? null : result.Folder;

    internal static string? CommandIn(string? input)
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
    public bool Began => Folder is not null;

    /// <summary>Set as it begins: the folder it starts in, below the thread's; empty for that one itself.</summary>
    public string? Folder { get; set; }

    /// <summary>It is a check of several projects (feature 0051): no one folder and no one line, so there is nothing to run again.</summary>
    public bool IsOfSeveral { get; init; }

    /// <summary><see cref="Folder"/> as the record keeps it.</summary>
    public string? RanIn => IsOfSeveral ? null : Folder;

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
