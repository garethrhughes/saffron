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
    /// <c>command-finder</c> completed with <paramref name="returned"/>: its usable commands are stored as the project's agent-named
    /// set, and this thread's copy takes them, unaccepted unless the user accepted this exact set before; the project is marked
    /// as tried under its marker files' fingerprint, found or not. <see cref="AfterAgentNamedCommands"/> adds to the same command.
    /// A workflow whose required commands are still missing fails closed here, before any step of its own runs; anything else
    /// carries on, with no check when none was found (ADR 0064).
    /// </summary>
    private async Task<TurnEnd> TakeFoundCommandsAsync(ThreadEntry entry, Completed completed, JsonElement returned)
    {
        if (entry.ProjectId is not string projectId)
        {
            // Not reached: the step is put only before a project thread's workflow.
            return completed;
        }

        FoundCommands found = CommandFinder.Found(returned);
        StoredProjectCommands stored = await store.ReadProjectCommandsAsync(projectId, CancellationToken.None).ConfigureAwait(false);

        List<WriteOp> ops = [new RecordCommandFinderRan(projectId, CommandFinder.RanUnder(stored.State))];
        ProjectCommandSet before;
        bool missing;
        lock (entry.Gate)
        {
            before = entry.CommandSet;
            if (found.Commands.Count > 0)
            {
                bool accepted = string.Equals(ProjectCommandSets.AgentSetSha256(found.Commands), stored.State.AcceptedAgentSha256, StringComparison.Ordinal);
                ops.Add(new SetAgentProjectCommands(projectId, found.Commands));
                ReplaceFoundCommandCopy(entry, ProjectCommandSets.WithAgentNamed(before, found.Commands, accepted), ops);
                AfterAgentNamedCommands(entry, ops);
            }

            missing = entry.Workflow!.Definition.RequiredProjectCommands().Any(name => !entry.CommandSet.Lines.ContainsKey(name));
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
                entry.CommandSet = before;
                entry.Workflow!.Commands = before.Lines;
            }

            StoreWriteFailed(logger, (failure as StoreWriteException)?.ResultCode ?? 0);
            return new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode);
        }

        _ = await projects.ReadCommandsAsync(projectId, CancellationToken.None).ConfigureAwait(false);
        string outcome = found.Blocked ? "blocked" : found.HasCheck ? "found" : found.Commands.Count > 0 ? "no_check" : "none";
        string names = string.Join(',', found.Commands.Select(command => command.Name));
        CommandsFound(logger, outcome, names, found.Commands.Count, found.Dropped);

        // Not retryable: it would look at the same files again. The user names the check, then starts a new thread.
        return missing ? new Failed(RunErrorKind.RunFailed, Retryable: false, RetryAfter: null, NoCheckFoundCode) : completed;
    }

    /// <summary>
    /// The thread's copy becomes <paramref name="set"/>, in memory and in the caller's command, and the workflow's run steps
    /// read it. Under the thread's lock. The shape of stream B's <c>ReplaceCommandCopy</c>, which this becomes at the merge, with
    /// the workflow's commands set after it.
    /// </summary>
    private static void ReplaceFoundCommandCopy(ThreadEntry entry, ProjectCommandSet set, List<WriteOp> ops)
    {
        entry.CommandSet = set;
        entry.Workflow!.Commands = set.Lines;
        ops.Add(new ReplaceThreadProjectCommands(entry.Id, set.All));
    }

    /// <summary>
    /// Feature 0034, AC-8 and AC-7: the one place between <c>command-finder</c>'s commands being in this thread's copy (its
    /// agent-named commands unaccepted unless this exact set was accepted before) and the check before the change. Under the
    /// thread's lock, adding to the command that stores them. Returns whether the thread is held for the user: false until the
    /// acceptance card (stream B's <c>AskToAcceptCommands</c>) is called here.
    /// </summary>
    /// <remarks>
    /// At the merge: when the card is asked, the same command moves the cursor to the next step without its
    /// <c>step_started</c> and rests the thread at <c>needs_you</c> (<c>gate</c>); the card is shown once the store holds it.
    /// </remarks>
    private static bool AfterAgentNamedCommands(ThreadEntry entry, List<WriteOp> ops)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(ops);
        return false;
    }

    // AC-12: the outcome, the names and the counts; never a line, nor what the agent wrote.
    [LoggerMessage(EventId = 1270, Level = LogLevel.Information, Message = "command-finder: {Outcome}; commands {Names}; {Kept} kept, {Dropped} dropped")]
    private static partial void CommandsFound(ILogger logger, string outcome, string names, int kept, int dropped);
}
