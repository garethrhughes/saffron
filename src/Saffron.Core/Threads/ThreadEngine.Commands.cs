using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Threads;

/// <summary>
/// Saffron's command tool (feature 0006, section 3.3; proposal 0002, section 2; ADR 0038). The agent's runtime calls the
/// bridge's <c>run</c>; the adapter hands the call here. It is decided exactly as any call is (the fixed rules, the git
/// guard, the thread's rules, the user), with one more fixed rule before the thread's: no command where Saffron's sandbox
/// cannot run. An allowed command runs in the sandbox, in the thread's folder, starting where the last one ended. Nothing
/// of the command, its folder or its output is logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The toolchain folders from the user's own settings, bound read-only into every command (ADR 0059); none when unset.</summary>
    public Commands.ToolchainSettingsService? Toolchains { get; init; }

    /// <summary>The package registries from the user's own settings, given to every command while the switch is on (feature 0025).</summary>
    public Commands.Registry.RegistrySettingsService? Registries { get; init; }

    /// <summary>The self-test for a command under <paramref name="policy"/>: with the policy's registries, its own (feature 0025, AC-12).</summary>
    private Task<SandboxCheck> SelfTestFor(SandboxPolicy policy) =>
        commands.CheckedAsync(() => (SelfTestPolicy() with { Registries = policy.Registries, NamedHosts = policy.NamedHosts }, SelfTestHidden()), registries: policy.WantsProxy);

    /// <summary><paramref name="policy"/> with the registry list read now (review round 1, item 8): the turn's policy was built when it began.</summary>
    private SandboxPolicy? WithCurrentRegistries(SandboxPolicy? policy) =>
        policy is null || Registries is null ? policy : policy with { Registries = Registries.Current };

    private async ValueTask<CommandReply> RunCommandAsync(
        ThreadEntry entry, ActiveTurn turn, IReadOnlyList<string> granted, string stepExecutionId, PermissionRequest request, double? timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        SandboxPolicy? policy = WithCurrentRegistries(turn.CommandPolicy);
        SandboxCheck check = policy is null
            ? new SandboxCheck(string.IsNullOrEmpty(homeDirectory) ? SandboxReasons.HomeUnknown : SandboxReasons.StartFailed)
            : await SelfTestFor(policy).WaitAsync(cancellationToken).ConfigureAwait(false);
        string? unavailable = check.Reason;
        string? refusal = check.Message;
        if (unavailable is not null)
        {
            notices.SandboxRefused(unavailable);
            SayInRow(entry, request.CallId, RowWords.Of(unavailable, check.Detail));
        }

        // Review of c90393f, m3: the folder the check reads is the folder the command starts in, read once.
        string? remembered;
        lock (entry.Gate)
        {
            remembered = entry.CommandDirectory;
        }

        PermissionDecision decision = await DecideAsync(entry, turn, granted, stepExecutionId, request, cancellationToken, refusal, folders: FoldersOf(policy, remembered)).ConfigureAwait(false);
        if (decision is PermissionDenied denied)
        {
            return new CommandReply(denied.Message, IsError: true, Allowed: false);
        }

        // Feature 0024, AC-3 and AC-7: a run the user allowed with the network has a self-test of its own first; one the user
        // ran without it is told so.
        bool network = decision is PermissionAllowed { Network: true };
        IReadOnlyList<string> hosts = (decision as PermissionAllowed)?.NamedHosts ?? [];
        bool ranWithout = !network && hosts.Count == 0 && request.Flags.HasFlag(PermissionFlags.Network);
        if (network)
        {
            SandboxCheck networkCheck = await commands.CheckedAsync(() => (SelfTestPolicy(), SelfTestHidden()), network: true).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (networkCheck.Reason is string failed)
            {
                // It never ran, so its row and record do not say it had the network.
                lock (entry.Gate)
                {
                    entry.Networked.Remove(request.CallId);
                }

                notices.SandboxRefused(failed);
                SayInRow(entry, request.CallId, RowWords.Of(failed, networkCheck.Detail));
                return new CommandReply(networkCheck.Message!, IsError: true, Allowed: true);
            }
        }

        string start;
        IReadOnlyList<string> stubs;
        lock (entry.Gate)
        {
            start = remembered ?? policy!.WorkingDirectory;
            stubs = turn.RuntimeStubs;
        }

        // Issue #2: the runtime's stubs still empty now are kept out of this command's git.
        // Feature 0025, AC-9: a network run has no proxy, so no list.
        // Review round 1, item 8: the list as it is now, so access turned off or a host removed while this waited applies to it.
        policy = Commands.CommandPolicy.IgnoringRuntimeStubs(policy!, stubs) with { Network = network, Registries = network ? [] : WithCurrentRegistries(policy)!.Registries };

        // Feature 0056, AC-20a: today only the approving agent lets a run name sites, so it has both limits.
        policy = Commands.CommandPolicy.ReachingNamedHosts(policy, hosts, NamedHostsAllowedBy.ApprovingAgent, SecretFilesOf(entry));

        // Feature 0055, AC-17: the one place that asks for the /tmp the thread's agents share. A run with the network has an empty one, so it sends nothing left there;
        // so has one the checker let reach the hosts it names. A check and a run step never come here.
        bool reachesOut = network || hosts.Count > 0;
        ThreadTemporary? temporary = TemporaryOf(entry);
        policy = policy with { Temporary = reachesOut ? null : temporary };

        if (hosts.Count > 0)
        {
            NoteRegistries(entry, request.CallId, policy.Registries.Count > 0);
        }

        // Review round 2, item 3: a list turned on while this waited has its own self-test before any run is given a proxy
        // (the runner gives one only once that self-test has passed). It is cached, so it runs once a session.
        // Feature 0046, AC-6a: so has a run that the checker let reach the hosts its command names, for which nothing is stored or added to the user's list.
        if (policy.WantsProxy)
        {
            SandboxCheck proven = await SelfTestFor(policy).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (proven.Reason is string refused)
            {
                notices.SandboxRefused(refused);
                SayInRow(entry, request.CallId, RowWords.Of(refused, proven.Detail));
                return new CommandReply(proven.Message!, IsError: true, Allowed: true);
            }
        }

        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Token);
        CommandResult result;
        RunningCommand running = BeginCommand(entry, turn, request.CallId);
        using (LiveOutput live = LiveOutputFor(entry, request.CallId, running))
        {
            result = await commands.RunWatchedAsync(
                policy!, request.Command!, start, CommandRunner.TimeoutFrom(timeout),
                new CommandWatch(running.Output, live.Append, folder => CommandBegan(entry, request.CallId, running, folder)), either.Token).ConfigureAwait(false);
        }
        if (result.SandboxFailure is string reason)
        {
            notices.SandboxRefused(reason);
            SayInRow(entry, request.CallId, RowWords.Of(reason, result.Detail));
            // Logged once, by the runner (1093). The agent is told the plain reason: a program's name never goes to the provider.
            return new CommandReply(SandboxMessages.For(reason), IsError: true, Allowed: true);
        }

        KeepResult(entry, turn, request.CallId, result);
        result = await WithToolNoteAsync(policy!, request.Command!, running.Folder, result, either.Token).ConfigureAwait(false);
        string told = ranWithout ? CommandRunner.RanWithoutNetworkNote + "\n" + result.ForModel : result.ForModel;
        string? ended = NextFolder.Kept(policy.WorkingDirectory, result.Directory);
        string? before;
        lock (entry.Gate)
        {
            if (!ReferenceEquals(entry.Turn, turn))
            {
                // The turn ended while the command ran: nothing of it carries into the next (review m4).
                return new CommandReply(told, result.IsError, Allowed: true);
            }

            // Feature 0022, AC-11: the folder it ended in is kept as it is; the runner starts the next command in the working
            // folder, and says so, when it is outside it (a forged line included, infosec F-6).
            before = entry.CommandDirectory;
            entry.CommandDirectory = ended;
            entry.CommandResults[request.CallId] = result;
        }

        told = TemporaryLines(temporary, reachesOut) + told;
        if (result.StatusUnknown)
        {
            SayInRow(entry, request.CallId, EndUnknown);
        }

        if (NextFolder.Note(policy.WorkingDirectory, start, before, ended) is string next)
        {
            told = next + "\n" + told;
        }

        return new CommandReply(told, result.IsError, Allowed: true);
    }

    /// <summary>
    /// <paramref name="result"/> with what Saffron says of it when a program of the line seems not to have started for want of a tool's version (feature 0051, AC-26 and AC-27). The
    /// project's files are read only then. Its code, its output and what the agent is told stay as they are. It never throws: a look that fails, or that a Stop ends, leaves
    /// <paramref name="result"/> as it is.
    /// </summary>
    private async Task<CommandResult> WithToolNoteAsync(SandboxPolicy policy, string line, string? folder, CommandResult result, CancellationToken cancellationToken)
    {
        if (Projects.MissingTool.ProgramOf(line, result.ExitCode, CleanedEnd(result.Kept)) is not { } program)
        {
            return result;
        }

        try
        {
            // A Stop doesn't wait for a file that is slow to read.
            Projects.NamedVersions named = await Task.Run(
                () => new Projects.ToolVersionFinder(Files).Find(policy.WorkingDirectory, folder ?? string.Empty, program.Program, cancellationToken), cancellationToken)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            return result with { Note = Projects.MissingTool.Note(program, named.Versions, named.HasToolVersions) };
        }
#pragma warning disable CA1031 // Whatever ended the look, the command ran and ended: its own result stands (infosec M-1 of feature 0051).
        catch (Exception failure)
#pragma warning restore CA1031
        {
            ToolNoteLeftOut(logger, failure.GetType().Name);
            return result;
        }
    }

    /// <summary>What the command ended with is there for a call that a Stop closes while more is still found out about it.</summary>
    private static void KeepResult(ThreadEntry entry, ActiveTurn turn, string callId, CommandResult result)
    {
        lock (entry.Gate)
        {
            if (ReferenceEquals(entry.Turn, turn))
            {
                entry.CommandResults[callId] = result;
            }
        }
    }

    [LoggerMessage(EventId = 1143, Level = LogLevel.Warning, Message = "The versions a project names were not looked for: {Reason}.")]
    private static partial void ToolNoteLeftOut(ILogger logger, string reason);

    /// <summary>Its end was not read (ADR 0079): it ran, so its opened row shows its output, and its tail is what the agent is told of it.</summary>
    private static RowWords EndUnknown { get; } = new(CommandRunner.StatusUnknownNote, RefusalLines.StatusUnknown, Opened: null);

    /// <summary>The command's row says <paramref name="words"/>, in place of its tail.</summary>
    private static void SayInRow(ThreadEntry entry, string callId, RowWords words)
    {
        lock (entry.Gate)
        {
            entry.SaffronSays[callId] = words;
        }
    }

    /// <summary>
    /// The folders a command's text is checked against (feature 0022, AC-9 and AC-12): the working folder the policy is built
    /// from, and the folder the command starts in, both resolved; none when no policy could be made (nothing runs then).
    /// </summary>
    /// <param name="remembered">The folder the command starts in, as the caller read it once; null for the working folder.</param>
    private static CommandFolders? FoldersOf(SandboxPolicy? policy, string? remembered)
    {
        if (policy is null)
        {
            return null;
        }

        string working = FolderPaths.Resolved(policy.WorkingDirectory) ?? policy.WorkingDirectory;
        return new CommandFolders(working, remembered is null ? working : FolderPaths.Resolved(remembered) ?? remembered);
    }

    /// <summary>
    /// A running call's output for its row (feature 0022, AC-1 and AC-2): held in memory while it runs, handed to the
    /// thread's observers at most every 100 ms through its batched deltas, and only while the call is still open. Never an
    /// event, never logged.
    /// </summary>
    private LiveOutput LiveOutputFor(ThreadEntry entry, string callId, RunningCommand running)
    {
        long seq;
        lock (entry.Gate)
        {
            seq = entry.OpenCalls.TryGetValue(callId, out OpenToolCall? open) ? open.Seq : -1;
        }

        return new LiveOutput(time, live =>
        {
            // Review of c90393f, m4 and infosec L-2: the tail is worked out here, once, and cut; the UI only draws it.
            ToolOutputChanged changed = LiveChange(seq, live);
            using (entry.Enter())
            {
                if (seq >= 0 && entry.OpenCalls.ContainsKey(callId))
                {
                    running.Live = changed;
                    Post(entry, changed);
                }
            }
        });
    }

    /// <summary>A command let through, whose output is kept until its call closes. One of a turn that has ended is followed by nobody.</summary>
    private static RunningCommand BeginCommand(ThreadEntry entry, ActiveTurn turn, string callId, bool isOfSeveral = false)
    {
        RunningCommand running = new() { IsOfSeveral = isOfSeveral };
        lock (entry.Gate)
        {
            if (ReferenceEquals(entry.Turn, turn) && entry.OpenCalls.ContainsKey(callId))
            {
                entry.RunningCommands[callId] = running;
            }
        }

        return running;
    }

    /// <summary>Feature 0044, AC-8: the command has had its turn, so its tab opens and says it runs.</summary>
    private static void CommandBegan(ThreadEntry entry, string callId, RunningCommand running, string folder)
    {
        using (entry.Enter())
        {
            running.Folder = folder;
            if (entry.RunningCommands.GetValueOrDefault(callId) == running && entry.OpenCalls.TryGetValue(callId, out OpenToolCall? open) && open.Run is CommandRun run)
            {
                open = open with { Run = run with { State = CommandState.Running } };
                PostOpenRow(entry, open, open.Row(ToolCallStatus.Running, decision: entry.Decisions.GetValueOrDefault(callId), network: entry.Networked.Contains(callId)));
            }
        }
    }

    /// <summary>Who runs a command asked for now, as <see cref="CommandRuns.ActorOf"/> reads it from the step's start. Under the thread's lock.</summary>
    private static (CommandActor Actor, string? Name) ActorOf(ThreadEntry entry) =>
        entry.Workflow?.Current is Workflows.RunBlock step ? (CommandActor.RunStep, step.Id)
        : entry.Agent is null && entry.UnreadableCopy is null ? (CommandActor.Assistant, null)
        : (CommandActor.Agent, AgentNameOf(entry));

    /// <summary>For a command's call, what its tab needs before it begins; null for any other. Under the thread's lock.</summary>
    private static CommandRun? AskedRun(ThreadEntry entry, ToolKind kind, string input, string target)
    {
        if (kind != ToolKind.Command)
        {
            return null;
        }

        (CommandActor actor, string? name) = ActorOf(entry);
        return CommandRuns.Asked(input, target, actor, name);
    }

    /// <summary>
    /// What the record keeps of each command still open as its turn or step ends (feature 0044; ADR 0085): a stopped command keeps what it had printed, under
    /// the cap of any other's. Made before the end, outside the thread's lock, as a large output goes to a blob first. Nothing is waited for: a command that will not
    /// end is read as it is. An output that cannot be kept, whatever was thrown, is left out and said to be cut, and the turn still ends. A thread being deleted, whatever stopped its turn,
    /// keeps nothing: its output must not be written on the way out.
    /// </summary>
    private Dictionary<string, KeptCommand> KeepOpenCommands(ThreadEntry entry)
    {
        List<(string CallId, RunningCommand? Running, CommandResult? Ran)> open;
        bool stopped;
        lock (entry.Gate)
        {
            if (entry.Deleted)
            {
                return [];
            }

            stopped = WasStopped(entry);
            open = [.. entry.OpenCalls.Values.Where(call => call.Kind == ToolKind.Command)
                .Select(call => (call.CallId, entry.RunningCommands.GetValueOrDefault(call.CallId), entry.CommandResults.GetValueOrDefault(call.CallId)))];
        }

        Dictionary<string, KeptCommand> kept = new(StringComparer.Ordinal);
        foreach ((string callId, RunningCommand? running, CommandResult? ran) in open)
        {
            bool began;
            lock (entry.Gate)
            {
                began = running?.Began == true;
            }

            if (ran is null && !began)
            {
                continue;
            }

            (CommandState state, int? exitCode) = ran is not null ? CommandRuns.EndOf(ran) : (CommandRuns.CutOff(stopped), null);
            int length = (int)Math.Min(ran?.TotalCharacters ?? running!.Output.TotalCharacters, int.MaxValue);
            bool truncated = ran?.KeptTruncated ?? running!.Output.Truncated;
            string? tail = null;
            try
            {
                string text = ran?.Kept ?? running!.Output.Kept();
                tail = OutputText.TailOf(CleanedEnd(text));
                BlobWrite? blob = WriteBlob(entry, text);
                kept[callId] = new KeptCommand(state, exitCode, blob is null ? text : null, blob?.Hash, length, truncated || blob?.Truncated == true, tail);
            }
#pragma warning disable CA1031 // Issue #56: nothing here may keep the turn from ending; a thread would work for ever.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                if (failure is not StoreWriteException)
                {
                    // WriteBlob has logged its own.
                    CommandNotKept(logger, failure.GetType().Name);
                }

                kept[callId] = new KeptCommand(state, exitCode, Output: string.Empty, BlobHash: null, length, Truncated: true, tail);
            }
        }

        return kept;
    }

    /// <summary>The user stopped the turn, or Saffron is closing, so what is cut off was stopped. Under the thread's lock.</summary>
    private static bool WasStopped(ThreadEntry entry) => entry.Turn?.Reason is StopReason.Pause or StopReason.Quit or StopReason.Delete;

    private static ToolOutputChanged LiveChange(long seq, LiveText live) =>
        new(seq, live.Text, OutputText.TailOf(live.Output), live.Appended) { Lines = live.Output.Lines, FirstLine = live.Output.FirstLine };

    /// <summary>
    /// The sandbox policy of a turn's commands: the thread's folder, its git folders read-only, the home and data folders
    /// hidden. In a project the work tree's own <c>.git</c> is read-only too: a worktree's is the link file that names its
    /// git dir, which a command could otherwise rewrite for the user's own git to follow (feature 0006, live test). Null
    /// when the home folder is not known: it could not be hidden, so no command runs (review M5).
    /// </summary>
    private SandboxPolicy? CommandPolicyFor(
        ThreadEntry entry, string workingDirectory, FolderKind kind, IReadOnlyList<string> writeProtected, string? gitDirectory, string? gitWorkTree, string? commonDirectory,
        bool referencesElsewhere)
    {
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return null;
        }

        List<string> readOnly = [.. writeProtected];
        if (kind != FolderKind.Scratchpad && gitWorkTree is not null)
        {
            readOnly.Add(Path.Combine(gitWorkTree, ".git"));
        }

        // ADR 0059: the same folders for an agent's run tool call and a workflow's run step; only from the user's settings.
        // The sandbox names the folders a work tree around the thread's folder may not be, hold or sit inside, and those it may only hold.
        IReadOnlyList<string> runtimeFolders = Toolchains?.RuntimeFolders ?? [];
        SandboxPolicy policy = Commands.CommandPolicy.For(
            workingDirectory, readOnly, homeDirectory, paths.DataDirectory, gitDirectory, gitWorkTree, Toolchains?.Current ?? [], runtimeFolders, Toolchains?.WritableFolders,
            commands.NeverShownAround(homeDirectory, runtimeFolders), commands.NotInsideAround(homeDirectory)) with
        {
            // Feature 0025, AC-1 and AC-8: only from the user's settings; none while the switch is off.
            Registries = Registries?.Current ?? [],
            Repositories = KeepsRepositories(entry) ? RepositoriesOf(entry) : null,
            Refusal = referencesElsewhere ? SandboxReasons.ReferencesElsewhere : null,
        };

        // R-054 option (b), ADR 0081: commands read their repository's config only as the settings git needs, in every kind of folder.
        return commonDirectory is not null ? Commands.CommandPolicy.HidingRepositoryConfig(policy, commonDirectory) : policy;
    }

    /// <summary>
    /// ADR 0081, point 10: whether a repository a command of the thread makes in its folder stays the thread's to change. Only
    /// where the folder is Saffron's own and the thread's alone: the Scratchpad's, and a whole worktree. Not in My checkout, the user's
    /// folder, nor for a project in a subfolder of its repository.
    /// </summary>
    internal static bool KeepsRepositories(ThreadEntry entry) =>
        entry.Workspace is not Storage.WorkspaceRecord workspace
        || (workspace.Kind == WorkspaceKind.Worktree
            && string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(workspace.WorkingDirectory)), workspace.ThreadId, StringComparison.Ordinal));

    /// <summary>The <c>/tmp</c> the thread's agents share (feature 0055, AC-12); null for <c>command-finder</c>, which runs no command, and where the sandbox keeps none.</summary>
    private ThreadTemporary? TemporaryOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Agent is ThreadAgent agent && IsCommandFinder(agent) ? null : entry.Temporary ??= commands.NewTemporary(paths.TemporaryDirectory(entry.Id));
        }
    }

    /// <summary>
    /// What an agent is told of <c>/tmp</c> before its command's output (feature 0055, AC-13, AC-15 and AC-16), each on a line. A folder replaced after a command whose
    /// result nobody read, a stopped one or the last of a step, is told with the next result, whoever's it is.
    /// </summary>
    private static string TemporaryLines(ThreadTemporary? temporary, bool reachesOut)
    {
        if (temporary is null)
        {
            return string.Empty;
        }

        TemporaryNote? without = reachesOut ? TemporaryNote.Network : temporary.Without;
        return string.Concat(new[] { temporary.TakeReplaced(), without }.OfType<TemporaryNote>().Select(note => TemporaryNotes.For(note) + "\n"));
    }

    /// <summary>What finds the files that may hold secrets in the thread's folder, by the repository found when the thread began (feature 0056, AC-20a).</summary>
    private SecretFiles SecretFilesOf(ThreadEntry entry) => new(
        git,
        entry.Workspace is Storage.WorkspaceRecord { GitDirectory: string own, CommonDirectory: string common, RepositoryRoot: string root } workspace
            ? new Git.RepositoryFacts(workspace.Kind == WorkspaceKind.Worktree ? WorktreeRoot(workspace) : root, own, common, string.Empty, CurrentBranch: null, HooksInsideTree: null)
            : null);

    private ThreadRepositories? RepositoriesOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Repositories ??= commands.NewRepositories();
        }
    }

    /// <summary>
    /// The self-test's own folder in the data folder, made here, so no thread's folder can fail it (review m3). It runs with
    /// the user's toolchain folders bound, as every command does (ADR 0059 review, infosec F-9), so what it must not see is
    /// checked with them in place.
    /// </summary>
    private SandboxPolicy SelfTestPolicy()
    {
        string folder = Path.Combine(paths.DataDirectory, SelfTestFolder);
        PrivateFiles.CreateDirectory(folder);
        return Commands.CommandPolicy.For(
            folder, [], homeDirectory!, paths.DataDirectory, null, null, Toolchains?.Current ?? [], Toolchains?.RuntimeFolders, Toolchains?.WritableFolders);
    }

    /// <summary>
    /// What the self-test must not see: Saffron's database, and an entry of the home folder that exists and is not on the
    /// way to the data folder (infosec F-8; the home folder's <c>.ssh</c> is not on every machine), nor a listed toolchain
    /// folder, inside one or holding one: those are shown on purpose.
    /// </summary>
    private List<string> SelfTestHidden()
    {
        List<string> hidden = [paths.DatabaseFile];
        IReadOnlyList<string> listed = Toolchains?.Current ?? [];
        try
        {
            string data = Path.TrimEndingDirectorySeparator(paths.DataDirectory);
            if (Directory.EnumerateFileSystemEntries(homeDirectory!).FirstOrDefault(found =>
                    !string.Equals(found, data, StringComparison.Ordinal) && !data.StartsWith(found + "/", StringComparison.Ordinal)
                    && !listed.Any(folder => FolderPaths.IsInside(folder, found) || FolderPaths.IsInside(found, folder))) is string sample)
            {
                hidden.Add(sample);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // The database alone is probed.
        }

        return hidden;
    }

    private const string SelfTestFolder = "sandbox-check";

    [LoggerMessage(EventId = 1390, Level = LogLevel.Warning, Message = "What a cut-off command had printed could not be kept: {Exception}")]
    private static partial void CommandNotKept(ILogger logger, string exception);
}
