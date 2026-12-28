using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0034, AC-8 (ADR 0074 point 6): Saffron's own <c>command-finder</c> step, put first in a workflow that needs the
/// project's check when the project has none. It runs as any agent step does, under the thread's provider and model, with
/// reading tools only. Once it completes, what it named is checked, stored as named by an agent and taken into this thread's
/// copy; then <see cref="AfterAgentNamedCommandsAsync"/>, then the check before the change. Its output and every line are
/// never logged: only the outcome, the names and the counts (AC-12).
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The error event's code when a workflow whose check is required still has none after <c>command-finder</c> ran.</summary>
    private const string NoCheckFoundCode = "no_check_found";

    /// <summary>
    /// The workflow with <c>command-finder</c>'s step first (and with <paramref name="baseline"/> the check before the change
    /// after it), and its agent among the thread's agents under a key no definition file can take.
    /// </summary>
    private static ThreadWorkflow WithCommandFinder(
        string threadId, WorkflowDefinition definition, Dictionary<string, ThreadAgent> agents, string task, IReadOnlyDictionary<string, string> commands, AgentOrigin from,
        bool baseline)
    {
        agents[CommandFinder.AgentKey] = CommandFinderAgent(threadId);
        return new ThreadWorkflow(CommandFinder.Before(definition, baseline), agents, task) { Commands = commands, From = from, HasBaseline = baseline, FindsCommands = true };
    }

    /// <summary>The agent, from Saffron's own text: never a file, never in a thread's stored copy of its workflow, never listed.</summary>
    private static ThreadAgent CommandFinderAgent(string threadId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(CommandFinder.Instructions);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        ThreadCopyRecord copy = new(threadId, CommandFinder.AgentName, RootSaffron, new DefinitionFileCopy(CommandFinder.AgentName + ".md", hash, bytes), []);
        return new ThreadAgent(CommandFinder.AgentName, hash, CommandFinder.Tools, CommandFinder.Instructions, copy, [], CommandFinder.Returns);
    }

    /// <summary>Whether <paramref name="agent"/> is <c>command-finder</c>, which has no file to open.</summary>
    private static bool IsCommandFinder(ThreadAgent agent) => agent.Name == CommandFinder.AgentName && agent.Copy.AgentRoot == RootSaffron;

    /// <summary>Whether the step at the cursor is <c>command-finder</c>'s.</summary>
    private static bool AtCommandFinder(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Workflow is { Current: AgentBlock { Own: true } };
        }
    }

    /// <summary>
    /// How <c>command-finder</c>'s turn ends: <see cref="End"/>, and when the thread waits on the acceptance card,
    /// <see cref="Asks"/>, whose writes the turn's end carries (nothing of them is written yet).
    /// </summary>
    private sealed record FinderEnd(TurnEnd End, CardAsked? Asks = null);

    /// <summary>
    /// <c>command-finder</c> completed with <paramref name="returned"/>: its usable commands are stored as the project's agent-named
    /// set, and this thread's copy takes them, unaccepted unless the user accepted this exact set before; the project is marked
    /// as tried under its marker files' fingerprint, found or not. When the copy then has commands to accept and the walk goes
    /// on to a step, <see cref="AfterAgentNamedCommands"/> asks: the writes go with the turn's end, which hands off to that step
    /// and waits on the card (AC-7). Otherwise they are written here. A workflow whose required commands are still missing fails
    /// closed here, before any step of its own runs; anything else carries on, with no check when none was found (ADR 0064).
    /// </summary>
    private async Task<FinderEnd> TakeFoundCommandsAsync(ThreadEntry entry, Completed completed, JsonElement returned, string stepExecutionId)
    {
        if (entry.ProjectId is not string projectId)
        {
            // Not reached: the step is put only before a project thread's workflow.
            return new FinderEnd(completed);
        }

        FoundCommands found = CommandFinder.Found(returned);
        StoredProjectCommands stored = await store.ReadProjectCommandsAsync(projectId, CancellationToken.None).ConfigureAwait(false);
        List<WriteOp> ops = [new RecordCommandFinderRan(projectId, CommandFinder.RanUnder(stored.State))];
        ProjectCommandSet before;
        bool missing;
        bool asks = false;
        lock (entry.Gate)
        {
            before = entry.CommandSet;
            // What it named; the check Saffron joins from those is none of its finds.
            SayFound(entry, found.Commands.Count(command => command.Name != StartingCheck.Command));
            if (found.Commands.Count > 0)
            {
                bool accepted = string.Equals(ProjectCommandSets.AgentSetSha256(found.Commands), stored.State.AcceptedAgentSha256, StringComparison.Ordinal);
                ops.Add(new SetAgentProjectCommands(projectId, found.Commands));
                ReplaceFoundCommandCopy(entry, ProjectCommandSets.WithAgentNamed(before, found.Commands, accepted), ops);
            }

            missing = entry.Workflow!.Definition.RequiredProjectCommands().Any(name => !entry.CommandSet.Lines.ContainsKey(name));
            if (!missing && found.Commands.Count > 0)
            {
                asks = AfterAgentNamedCommands(entry, returned, stepExecutionId, ops);

                // Its card is shown once the turn's end has stored it, not to a view opened before then.
                entry.QuestionUnsaved = asks;
            }
        }

        string outcome = found.Blocked ? "blocked" : found.HasCheck ? "found" : found.Commands.Count > 0 ? "no_check" : "none";
        string names = string.Join(',', found.Commands.Select(command => command.Name));
        CommandsFound(logger, outcome, names, found.Commands.Count, found.Dropped);
        if (asks)
        {
            return new FinderEnd(completed, new CardAsked(ops, PutBack));
        }

        try
        {
            await Queue(new WriteCommand(ops, Flush: true)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or ChannelClosedException)
        {
            // Memory goes back to what the store holds.
            lock (entry.Gate)
            {
                PutBack();
            }

            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
            lock (entry.Gate)
            {
                SayFound(entry, null);
            }

            return new FinderEnd(new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode));
        }

        await AfterFoundCommandsStoredAsync(entry).ConfigureAwait(false);

        // Not retryable: it would look at the same files again. The user names the check, then starts a new thread.
        return new FinderEnd(missing ? new Failed(RunErrorKind.RunFailed, Retryable: false, RetryAfter: null, NoCheckFoundCode) : completed);

        void PutBack()
        {
            entry.CommandSet = before;
            entry.CommandsAsked = null;
            entry.Workflow!.Commands = before.Lines;
        }
    }

    /// <summary>Feature 0047, DQ-239: how many it found, for its header and its <c>step_finished</c>, which the step's end shows and writes. Under the thread's lock.</summary>
    private static void SayFound(ThreadEntry entry, int? found)
    {
        if (entry.Workflow is { Header: { Search: not null } header } workflow)
        {
            workflow.Header = header with { Search = new CommandSearch(found) };
        }
    }

    /// <summary>The project's commands as stored, read again for the next thread's start and the listings.</summary>
    private async Task AfterFoundCommandsStoredAsync(ThreadEntry entry)
    {
        if (entry.ProjectId is string projectId)
        {
            _ = await projects.ReadCommandsAsync(projectId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The thread's copy becomes <paramref name="set"/>, in memory and in the caller's command (<see cref="ReplaceCommandCopy"/>),
    /// and the workflow's walker and run steps read it (the review of stream B's deferred Major). Under the thread's lock.
    /// </summary>
    private static void ReplaceFoundCommandCopy(ThreadEntry entry, ProjectCommandSet set, List<WriteOp> ops)
    {
        // A set whose agent commands wait for acceptance holds the set its hash covers, or the card could never ask (AC-7).
        Debug.Assert(
            !set.ToAccept.Any(command => command.Source == ProjectCommandSource.Agent) || set.AgentSet.Count > 0,
            "Agent commands to accept with no agent set: the acceptance card would not ask.");
        ReplaceCommandCopy(entry, set, ops);
        entry.Workflow!.Commands = set.Lines;
    }

    /// <summary>
    /// Feature 0034, AC-8 and AC-7: the one place between <c>command-finder</c>'s commands being in this thread's copy (its
    /// agent-named commands unaccepted unless this exact set was accepted before) and the check before the change. When the walk
    /// from <paramref name="returned"/> goes on to a step and the copy has something to ask, asks the acceptance card about the
    /// agent set only, since the thread's start card asked about the repository's file (<see cref="AskToAcceptCommands"/>), in <paramref name="ops"/>, and returns true: the caller's turn end hands off to that
    /// step without beginning it and waits at <c>needs_you</c> (<c>gate</c>). Under the thread's lock.
    /// </summary>
    private bool AfterAgentNamedCommands(ThreadEntry entry, JsonElement returned, string stepExecutionId, List<WriteOp> ops) =>
        entry.Workflow is { Current: not null } workflow && workflow.AfterStep(returned).Stop == WalkStop.Step && AskToAcceptCommands(entry, stepExecutionId, ops, askFile: false);

    // AC-12: the outcome, the names and the counts; never a line, nor what the agent wrote.
    [LoggerMessage(EventId = 1270, Level = LogLevel.Information, Message = "command-finder: {Outcome}; commands {Names}; {Kept} kept, {Dropped} dropped")]
    private static partial void CommandsFound(ILogger logger, string outcome, string names, int kept, int dropped);
}
