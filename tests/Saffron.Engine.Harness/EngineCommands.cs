using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Platform;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Notifications;
using Saffron.Platform.Linux.Processes;
using Saffron.Platform.Logging;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Storage.Sqlite;
using ThreadState = Saffron.Contracts.Threads.ThreadState;

namespace Saffron.Engine.Harness;

/// <summary>
/// The engine composed as the Linux head composes it, driven from a terminal: one turn against the real CLI,
/// and the checks around it (what the CLI was started with, what it loaded, what is left after a delete).
/// </summary>
internal static class EngineCommands
{
    private const string DummyToken = "no-token-run-placeholder";

    /// <summary>The runtime folder the hub's socket goes under, as the Linux head reads it (feature 0003, section 2.4).</summary>
    private const string RuntimeDirectoryVariable = "XDG_RUNTIME_DIR";

    public static async Task<int> RunAsync(string command, string[] arguments, Func<string, string?> environment)
    {
        string? dataParent = Option(arguments, "--data");
        if (dataParent is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        bool noToken = arguments.Contains("--no-token");
        bool existingLogin = arguments.Contains("--existing-login");
        string? token = environment(SpawnContract.TokenVariable);
        if (command == "turn" && !noToken && !existingLogin && string.IsNullOrEmpty(token))
        {
            Console.Error.WriteLine($"{SpawnContract.TokenVariable} is not set in this terminal. Export it, or pass --no-token.");
            return 2;
        }

        AppPaths paths = AppPaths.Under(Path.GetFullPath(dataParent), linuxNaming: true);
        MemorySecretStore secrets = new();
        if (command == "turn")
        {
            secrets.Put(ClaudeCredentialScheme.Token.Key, noToken || existingLogin ? DummyToken : token!);
        }

        string? record = Option(arguments, "--record");
        RecordingLauncher launcher = new(new SystemProcessLauncher(), record, noToken, existingLogin, noToken || existingLogin ? DummyToken : token);
        using ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Debug }, paths));

        // Feature 0003: the bridge, hub, inspector and notifier as the Linux head composes them (Composition/BridgeServices.cs
        // and EngineServices.cs), one hub for the adapter and the engine. The bridge's digest is taken from the file beside
        // the harness here; the head compiles it in at build time.
        StatxFileIdentityReader files = new();
        ProcFsProcessInspector processes = new();

        // Feature 0004: Saffron's git as the Linux head composes it, one for the engine's projects and the adapter's canary.
        Dictionary<string, string> gitPassThrough = new(StringComparer.Ordinal);
        foreach (string name in Saffron.Git.GitEnvironment.CapturedNames)
        {
            if (environment(name) is { Length: > 0 } value)
            {
                gitPassThrough[name] = value;
            }
        }

        Saffron.Git.GitTool git = new(new Saffron.Git.GitOptions { PassThroughEnvironment = gitPassThrough }, files, loggers.CreateLogger<Saffron.Git.GitTool>());
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        string bridgePath = Path.Combine(AppContext.BaseDirectory, "saffron-bridge");
        BridgeOptions bridge = new(bridgePath, FileDigest.Sha256(bridgePath) ?? string.Empty);
        await using BridgeHub hub = new(
            HubEndpoint.Choose(environment(RuntimeDirectoryVariable), paths.DataDirectory, files), bridge,
            new SoPeerCredReader(), processes, files, loggers.CreateLogger<BridgeHub>());
        ClaudeCodeProvider provider = new(
            new ClaudeCodeOptions
            {
                PassThroughEnvironment = SpawnContract.CapturePassThrough(environment),
                ProbeStateDirectory = Path.Combine(paths.ProviderDirectory("claude"), "probe"),
                PreflightDirectory = Path.Combine(paths.ProviderRoot, "preflight"),
                Bridge = bridge,
                BridgeHub = hub,
                Processes = processes,
                DataDirectory = paths.DataDirectory,
                FileAccessWatch = new InotifyOpenWatch(),
                MakeCanaryRepository = Saffron.Git.CanaryRepository.Maker(git),
            },
            launcher, files, TimeProvider.System, loggers.CreateLogger<ClaudeCodeProvider>());
        SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
        EngineOptions options = new(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths))
        {
            BridgeHub = hub,
            Processes = processes,
            Notifier = new GioNotifications(loggers.CreateLogger<GioNotifications>(), windowFocused: static () => false),
            HomeDirectory = home,
            SaffronRoot = EngineOptions.InstalledSaffronRoot,
            Yaml = new Saffron.Yaml.YamlDotNetReader(),
            Files = files,
            Git = git,
            RuntimeFolders = [SpawnContract.LoginDirectory(home)],
        };
        await using SaffronEngine engine = new(options, store, provider, secrets, TimeProvider.System, loggers);
        EngineStart start = await engine.StartAsync(CancellationToken.None);
        Console.WriteLine($"engine: {start.Outcome}; data {paths.DataDirectory}");
        if (start.Outcome != EngineStartOutcome.Ready)
        {
            return 1;
        }

        return command switch
        {
            "probe" => await ProbeAsync(engine),
            "threads" => await ThreadsAsync(engine),
            "show" => await ShowAsync(engine, arguments),
            "delete" => await DeleteAsync(engine, paths, arguments),
            "allow-untested" => await AllowUntestedAsync(engine),
            "project-add" => await AddProjectAsync(engine, arguments),
            "projects" => await ProjectsAsync(engine),
            "project-remove" => await RemoveProjectAsync(engine, arguments),
            "changes" => await ChangesAsync(engine, paths, arguments),
            "import" => await ImportAsync(engine, arguments),
            _ => await TurnAsync(engine, paths, arguments, launcher),
        };
    }

    private static async Task<int> ProbeAsync(SaffronEngine engine)
    {
        ProviderCard card = await FirstAsync(engine.Providers.ObserveAsync(CancellationToken.None), cards => cards[0]);
        Console.WriteLine($"provider: {card.Name}; connection {card.Connection}; runtime {card.Runtime?.Name}: {card.Runtime?.State} {card.Runtime?.Version} tested={card.Runtime?.IsTestedVersion}");
        Console.WriteLine($"runtime trust: {card.Runtime?.Trust} {card.Runtime?.ProblemCode}; found {card.Runtime?.FoundPath} -> {card.Runtime?.ResolvedPath ?? "(same)"}");
        GitCard git = await engine.Providers.CheckGitAsync(findAgain: false, CancellationToken.None);
        Console.WriteLine($"git: {git.State} {git.Version}");
        return 0;
    }

    /// <summary>"Use this version anyway" on the Providers card (ADR 0020, point 6): allows the pinned untested version and runs its preflight.</summary>
    private static async Task<int> AllowUntestedAsync(SaffronEngine engine)
    {
        Stopwatch watch = Stopwatch.StartNew();
        await engine.Providers.AllowUntestedRuntimeAsync(new ProviderId("claude"), CancellationToken.None);
        ProviderCard card = await FirstAsync(engine.Providers.ObserveAsync(CancellationToken.None), cards => cards[0]);
        Console.WriteLine($"allowed; preflight took {watch.ElapsedMilliseconds} ms; runtime trust: {card.Runtime?.Trust} {card.Runtime?.ProblemCode}");
        return 0;
    }

    /// <summary>Open folder (feature 0004, section 2.2), with the path given as the picker would hand it on.</summary>
    private static async Task<int> AddProjectAsync(SaffronEngine engine, string[] arguments)
    {
        if (Option(arguments, "--folder") is not string folder)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        AddProjectResult result = await engine.Workspace.AddProjectAsync(folder, CancellationToken.None);
        Console.WriteLine(result switch
        {
            ProjectAdded added => $"project: {added.ProjectId}",
            ProjectNotAdded refused => $"refused: {refused.Reason} existing={refused.ExistingProjectId}",
            _ => "unknown",
        });
        return result is ProjectAdded ? 0 : 1;
    }

    /// <summary>Feature 0009: the preview as the dialog would show it, then the import (unless --preview-only).</summary>
    private static async Task<int> ImportAsync(SaffronEngine engine, string[] arguments)
    {
        if (Option(arguments, "--folder") is not string folder)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        ThreadSource into = Option(arguments, "--project") is string project ? new ProjectSource(project) : new ScratchpadSource();
        ImportPreviewResult result = await engine.Threads.PreviewImportAsync(into, folder, CancellationToken.None);
        if (result is not ImportPreview preview)
        {
            Console.WriteLine($"refused: {((ImportRefused)result).Reason} {((ImportRefused)result).Detail}");
            return 1;
        }

        Console.WriteLine($"preview: from {preview.From} into {preview.Into} {preview.ProjectName}; agents [{string.Join(", ", preview.Agents)}]; skills [{string.Join(", ", preview.Skills)}]; conflicting lines {preview.ConflictLines}");
        foreach (ImportNotice notice in preview.Notices)
        {
            Console.WriteLine($"  {notice.Kind} {notice.Name} {notice.Detail}");
        }

        if (arguments.Contains("--preview-only"))
        {
            return 0;
        }

        ImportResult done = await engine.Threads.ImportAsync(preview.Id, arguments.Contains("--rewrite"), CancellationToken.None);
        Console.WriteLine(done switch
        {
            ImportDone written => $"imported: agents [{string.Join(", ", written.Agents)}]; skills [{string.Join(", ", written.Skills)}]",
            ImportFailed failed => $"failed: {failed.Reason} {failed.Detail}",
            _ => "unknown",
        });
        return done is ImportDone ? 0 : 1;
    }

    private static async Task<int> ProjectsAsync(SaffronEngine engine)
    {
        WorkspaceSnapshot snapshot = await FirstAsync(engine.Workspace.ObserveAsync(CancellationToken.None), batch => ((WorkspaceReset)batch.Deltas[0]).Snapshot);
        foreach (ProjectRow project in snapshot.Projects)
        {
            Console.WriteLine($"{project.Id}  {project.Availability} canRemove={project.CanRemove} threads={project.Threads.Count}");
            foreach (ThreadRow row in project.Threads)
            {
                Console.WriteLine($"  {row.Id.Value}  {row.State}/{row.Reason}");
            }
        }

        Console.WriteLine($"{snapshot.Projects.Count} projects");
        return 0;
    }

    private static async Task<int> RemoveProjectAsync(SaffronEngine engine, string[] arguments)
    {
        if (Option(arguments, "--project") is not string id)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        RemoveProjectResult result = await engine.Workspace.RemoveProjectAsync(id, CancellationToken.None);
        Console.WriteLine($"remove: {result}");
        return result == RemoveProjectResult.Removed ? 0 : 1;
    }

    private static async Task<int> ThreadsAsync(SaffronEngine engine)
    {
        WorkspaceSnapshot snapshot = await FirstAsync(engine.Workspace.ObserveAsync(CancellationToken.None), batch => ((WorkspaceReset)batch.Deltas[0]).Snapshot);
        foreach (ThreadRow row in snapshot.Scratchpad)
        {
            Console.WriteLine($"{row.Id.Value}  {row.State}/{row.Reason}  {row.Title}");
        }

        Console.WriteLine($"{snapshot.Scratchpad.Count} threads");
        return 0;
    }

    /// <summary>A thread's state, its failure and approval cards, and its event log, as a reopened app would show them.</summary>
    private static async Task<int> ShowAsync(SaffronEngine engine, string[] arguments)
    {
        if (Option(arguments, "--thread") is not string id)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        ThreadId thread = new(id);
        ThreadSnapshot snapshot = await FirstAsync(engine.Threads.ObserveAsync(thread, 50, CancellationToken.None), batch => ((ThreadReset)batch.Deltas[0]).Snapshot);
        Console.WriteLine($"state: {snapshot.Header.State}/{snapshot.Header.Reason}");
        ThreadLocation where = snapshot.Header.Location;
        Console.WriteLine($"location: {where.Kind} {where.Workspace} branch={where.Branch ?? "-"} base={where.BaseBranch ?? "-"}");
        Console.WriteLine($"failure card: {snapshot.Failure?.Kind.ToString() ?? "none"} canRetry={snapshot.Failure?.CanRetry} finished={snapshot.Failure?.ToolCallsFinished}");
        Console.WriteLine($"approval card: {(snapshot.Approval is null ? "none" : snapshot.Approval.Tool)}");
        foreach (ToolCallItem call in snapshot.Items.OfType<ToolCallItem>())
        {
            Console.WriteLine($"tool row {call.Seq}: {call.Tool} {call.Status}");
        }

        await PrintEventLogAsync(engine, thread);
        return 0;
    }

    private static async Task PrintEventLogAsync(SaffronEngine engine, ThreadId thread)
    {
        EventLogBatch log = await FirstAsync(engine.Threads.ObserveEventLogAsync(thread, 40, CancellationToken.None), batch => batch);
        foreach (EventLogRow row in log.Rows)
        {
            Console.WriteLine($"  {row.Seq,3} {row.Kind,-14} {string.Join(' ', row.Fields.Select(field => field.Name + "=" + field.Value))}");
        }
    }

    private static async Task<int> TurnAsync(SaffronEngine engine, AppPaths paths, string[] arguments, RecordingLauncher launcher)
    {
        string? message = Option(arguments, "--message");
        if (message is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        Stopwatch watch = Stopwatch.StartNew();
        ThreadId thread;
        if (Option(arguments, "--thread") is string existing)
        {
            thread = new ThreadId(existing);
            SendBlock block = await engine.Threads.SendAsync(thread, message, CancellationToken.None);
            if (block != SendBlock.None)
            {
                Console.WriteLine($"refused: {block}");
                return 1;
            }
        }
        else
        {
            // Feature 0004: --project <id> --place worktree|checkout [--base <branch>] starts a project thread. Feature
            // 0007: --agent <name> runs an agent file from the project's or the home .saffron/.
            string? agent = Option(arguments, "--agent");
            StartThreadResult started = Option(arguments, "--project") is string project
                ? await engine.Threads.StartAsync(
                    new ProjectSource(project), message,
                    new Placement(Option(arguments, "--place") == "checkout" ? WorkspaceKind.Checkout : WorkspaceKind.Worktree, Option(arguments, "--base")),
                    agent, CancellationToken.None)
                : await engine.Threads.StartAsync(new ScratchpadSource(), message, placement: null, agent, CancellationToken.None);
            if (started is not ThreadStarted created)
            {
                Console.WriteLine(started switch
                {
                    AgentRefused refusedAgent => $"refused: {refusedAgent.Reason}",
                    ThreadRefused refused => $"refused: {refused.Reason}",
                    _ => $"refused: {started}",
                });
                return 1;
            }

            thread = created.Id;
        }

        Console.WriteLine($"thread: {thread.Value}");
        using CancellationTokenSource interrupt = new();
        Console.CancelKeyPress += (_, pressed) =>
        {
            // Ctrl+C is Pause: the turn is stopped the way the app stops it, and the harness then ends normally.
            pressed.Cancel = true;
            _ = engine.Threads.PauseAsync(thread, CancellationToken.None);
        };
        long? firstText = null;
        int batches = 0;
        ThreadState state = ThreadState.Working;

        // Feature 0003: each approval card is answered with the next of --answers (allow, always, deny, stop, quit); a
        // deny carries --note. With none left the harness waits, as the user would.
        Queue<string> answers = new((Option(arguments, "--answers") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries));
        string? note = Option(arguments, "--note");
        bool quit = false;
        await foreach (ThreadDeltaBatch batch in engine.Threads.ObserveAsync(thread, 50, interrupt.Token))
        {
            batches++;
            foreach (ThreadDelta delta in batch.Deltas)
            {
                switch (delta)
                {
                    case ThreadReset reset:
                        state = reset.Snapshot.Header.State;
                        break;
                    case HeaderChanged header:
                        state = header.Header.State;
                        break;
                    case TailTextAppended text:
                        firstText ??= watch.ElapsedMilliseconds;
                        Console.Write(text.Text);
                        break;
                    case BlockClosed:
                        Console.WriteLine();
                        break;
                    case ItemsAppended appended:
                        foreach (RunErrorItem error in appended.Items.OfType<RunErrorItem>())
                        {
                            Console.WriteLine($"error row: {error.Kind} retryable={error.Retryable} retryAfter={error.RetryAfter:O}");
                        }

                        foreach (ToolCallItem call in appended.Items.OfType<ToolCallItem>())
                        {
                            Console.WriteLine($"tool row {call.Seq}: {call.Tool} {call.Target} {call.Status}");
                        }

                        foreach (ConnectionLeftOutItem left in appended.Items.OfType<ConnectionLeftOutItem>())
                        {
                            Console.WriteLine($"left out: {left.Text}");
                        }

                        // Feature 0008: what an agent returned, and a reply asked for again. A manual check's own output.
                        foreach (ThreadItem item in appended.Items.Where(item => item is AskedAgainItem or ReturnedItem))
                        {
                            Console.WriteLine(item is ReturnedItem returned
                                ? "returned: " + string.Join("; ", returned.Fields.Select(field => $"{field.Name} ({field.Kind}) = {string.Join(" | ", field.Lines)}"))
                                : "asked again: the reply did not match the declared fields");
                        }

                        break;
                    case ItemReplaced { Item: ToolCallItem call }:
                        Console.WriteLine($"tool row {call.Seq}: {call.Tool} {call.Status}{(call.Tail is null ? string.Empty : " | " + call.Tail.Replace('\n', ' '))}");
                        break;
                    case FailureChanged failure:
                        Console.WriteLine($"failure card: {failure.Card?.Kind} canRetry={failure.Card?.CanRetry} finished={failure.Card?.ToolCallsFinished}");
                        break;
                    case ApprovalChanged { Card: ApprovalCard card }:
                        Console.WriteLine($"approval card {card.RequestSeq}: {card.Tool} {card.Kind} offer={card.Offer} label={card.OfferLabel} more={card.MoreWaiting}");
                        Console.WriteLine($"  command: {card.Input}");
                        Console.WriteLine($"  reason: {card.Reason}");
                        Console.WriteLine($"  rule: {card.RuleSentence}");
                        quit = await AnswerAsync(engine, thread, card, answers, note);
                        break;
                    case ApprovalChanged:
                        Console.WriteLine("approval card: gone");
                        break;
                    default:
                        break;
                }
            }

            if (quit || state is not (ThreadState.Working or ThreadState.NeedsYou))
            {
                break;
            }
        }

        if (quit)
        {
            // Quit with a request waiting (section 9): the engine stops as the app's quit stops it, then the harness ends.
            await engine.StopAsync(CancellationToken.None);
            Console.WriteLine("quit: engine stopped with the request waiting");
            launcher.Report();
            return 0;
        }

        Console.WriteLine();
        Console.WriteLine($"state: {state}; {batches} batches; first text after {(firstText?.ToString(CultureInfo.InvariantCulture) ?? "-")} ms; turn took {watch.ElapsedMilliseconds} ms");

        // Feature 0005: the snapshot of the turn's end is taken after the turn, and waited for by nobody but the next turn.
        // The harness ends when the turn does, so it waits here; were it not to, the next run of it would catch up at start.
        Console.WriteLine($"snapshot of the turn's end: {await WaitForSnapshotAsync(engine, thread, watch)}");
        await PrintEventLogAsync(engine, thread);
        launcher.Report();
        string configFolder = paths.ProviderStateDirectory("claude", thread.Value);
        Console.WriteLine($"config folder: {FolderSize(configFolder)} bytes in {FileCount(configFolder)} files");
        Console.WriteLine($"temp folders naming the thread: {TempFolders(thread.Value).Count}");
        return state is ThreadState.Done or ThreadState.Stopped ? 0 : 1;
    }

    /// <summary>
    /// Waits, for a project thread, until the event log's newest <c>snapshot</c> event is after its newest
    /// <c>step_finished</c> (feature 0005, section 6.1), at most two minutes. Says what it saw.
    /// </summary>
    private static async Task<string> WaitForSnapshotAsync(SaffronEngine engine, ThreadId thread, Stopwatch watch)
    {
        ThreadSnapshot snapshot = await FirstAsync(engine.Threads.ObserveAsync(thread, 1, CancellationToken.None), batch => ((ThreadReset)batch.Deltas[0]).Snapshot);
        if (snapshot.Header.Location.Kind == ThreadLocationKind.Scratchpad)
        {
            return "none (the Scratchpad has no repository)";
        }

        // The event log as it grows, batch by batch: each new event is looked at as it is written, never on a timer (feature 0014).
        long started = watch.ElapsedMilliseconds;
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(120));
        EventLogRow? end = null;
        try
        {
            await foreach (EventLogBatch log in engine.Threads.ObserveEventLogAsync(thread, 40, limit.Token))
            {
                if (log.IsReset)
                {
                    end = null;
                }

                foreach (EventLogRow row in log.Rows)
                {
                    if (row.Kind == "step_finished")
                    {
                        end = row;
                    }
                    else if (row.Kind == "snapshot" && end is not null && row.Seq > end.Seq)
                    {
                        return $"{string.Join(' ', row.Fields.Select(field => field.Name + "=" + field.Value))}, {watch.ElapsedMilliseconds - started} ms after the turn's end was seen";
                    }
                }
            }
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            // Not seen within the limit: said below.
        }

        return "NOT SEEN within 120 s";
    }

    /// <summary>
    /// Feature 0005: what the Changes panel would be told for a thread, read through <see cref="IChangesService"/> as the
    /// panel reads it: both scopes' lists, and with <c>--open N</c> the Nth file of <c>--scope</c> (round, the default, or
    /// whole) with its lines. Waits first for a snapshot that is being taken or caught up. A file's lines are file
    /// content: use a throwaway repository.
    /// </summary>
    private static async Task<int> ChangesAsync(SaffronEngine engine, AppPaths paths, string[] arguments)
    {
        if (Option(arguments, "--thread") is not string id)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        ThreadId thread = new(id);
        ThreadSnapshot header = await FirstAsync(engine.Threads.ObserveAsync(thread, 1, CancellationToken.None), batch => ((ThreadReset)batch.Deltas[0]).Snapshot);
        Console.WriteLine($"state: {header.Header.State}/{header.Header.Reason}; changes not recorded: {header.ChangesNotRecorded}");
        string folder = paths.SnapshotDirectory(id);
        Console.WriteLine($"snapshot folder: {(Directory.Exists(folder) ? $"{FolderSize(folder)} bytes in {FileCount(folder)} files" : "none")}");
        ChangesScope open = Option(arguments, "--scope") == "whole" ? ChangesScope.WholeThread : ChangesScope.ThisRound;
        foreach (ChangesScope scope in (ChangesScope[])[ChangesScope.ThisRound, ChangesScope.WholeThread])
        {
            Stopwatch watch = Stopwatch.StartNew();
            ChangesSnapshot? listed = null;
            using CancellationTokenSource patience = new(TimeSpan.FromSeconds(150));
            await foreach (ChangesBatch batch in engine.Changes.ObserveAsync(thread, scope, patience.Token))
            {
                listed = batch.Deltas.OfType<ChangesReset>().LastOrDefault()?.Snapshot ?? listed;
                RecordingState recording = batch.Deltas.OfType<RecordingChanged>().LastOrDefault()?.Recording ?? listed?.Recording ?? RecordingState.Idle;
                if (listed is not null && recording != RecordingState.Recording)
                {
                    break;
                }
            }

            if (listed is null)
            {
                Console.WriteLine($"{scope}: no answer (no such thread)");
                return 1;
            }

            ChangesNotes notes = listed.Notes;
            Console.WriteLine(
                $"{scope}: {(listed.Empty == ChangesEmpty.None ? $"{listed.Files.Count} files" : listed.Empty.ToString())}, {listed.MoreFiles} more; recording {listed.Recording}; "
                + $"working {listed.ThreadIsWorking}; shared folder {listed.SharedFolder}; {watch.ElapsedMilliseconds} ms");
            Console.WriteLine(
                $"  notes: recorded from {notes.RecordedFrom?.ToString("O", CultureInfo.InvariantCulture) ?? "-"}; outside changes {notes.OutsideChanges}; gap {notes.Gap}; "
                + $"skipped {notes.SkippedLarge} too large, {notes.SkippedNested} nested, {notes.SkippedOther} other");
            for (int index = 0; index < listed.Files.Count; index++)
            {
                Console.WriteLine($"  {index,3} {Mark(listed.Files[index].Kind)} {listed.Files[index].Path}");
            }

            if (scope == open && Option(arguments, "--open") is string chosen && int.TryParse(chosen, NumberStyles.None, CultureInfo.InvariantCulture, out int ordinal) && ordinal < listed.Files.Count)
            {
                await PrintFileAsync(engine, thread, scope, listed.Files[ordinal]);
            }
        }

        return 0;

        static char Mark(ChangeKind kind) => kind switch { ChangeKind.Added => 'A', ChangeKind.Deleted => 'D', _ => 'M' };
    }

    private static async Task PrintFileAsync(SaffronEngine engine, ThreadId thread, ChangesScope scope, ChangedFile file)
    {
        Stopwatch watch = Stopwatch.StartNew();
        long? first = null;
        int batches = 0;
        await foreach (FileDiffBatch batch in engine.Changes.ObserveFileAsync(thread, scope, file.Id, CancellationToken.None))
        {
            foreach (FileDiffDelta delta in batch.Deltas)
            {
                switch (delta)
                {
                    case FileDiffOpened opened:
                        FileDiffHeader header = opened.Header;
                        Console.WriteLine(
                            $"  file: {header.Path} {header.Change} {header.Kind}; {header.OldBytes?.ToString(CultureInfo.InvariantCulture) ?? "-"} to "
                            + $"{header.NewBytes?.ToString(CultureInfo.InvariantCulture) ?? "-"} bytes; link {header.IsLink}; mode {header.OldMode ?? "-"} to {header.NewMode ?? "-"}");
                        break;
                    case DiffLinesAppended appended:
                        first ??= watch.ElapsedMilliseconds;
                        batches++;
                        foreach (DiffLine line in appended.Lines)
                        {
                            string marker = line.Kind switch { DiffLineKind.Added => "+ ", DiffLineKind.Removed => "- ", DiffLineKind.Hunk => string.Empty, DiffLineKind.Note => "\\ ", _ => "  " };
                            Console.WriteLine("    " + marker + line.Text);
                        }

                        break;
                    case FileDiffCompleted completed:
                        Console.WriteLine(
                            $"  {completed.ShownLines} lines in {batches} batches, {completed.OmittedLines} omitted (at least: {completed.OmittedAtLeast}); line endings only {completed.LineEndingsOnly}; "
                            + $"first lines after {first?.ToString(CultureInfo.InvariantCulture) ?? "-"} ms, all after {watch.ElapsedMilliseconds} ms");
                        break;
                    default:
                        break;
                }
            }
        }
    }

    /// <summary>Answers <paramref name="card"/> with the next scripted answer. True when the answer is to quit.</summary>
    private static async Task<bool> AnswerAsync(SaffronEngine engine, ThreadId thread, ApprovalCard card, Queue<string> answers, string? note)
    {
        if (!answers.TryDequeue(out string? next))
        {
            Console.WriteLine("  (no scripted answer left: waiting)");
            return false;
        }

        Console.WriteLine($"  answer: {next}");
        // stopN and quitN wait N seconds first, so the process tree can be looked at while the request waits.
        string verb = next.TrimEnd("0123456789".ToCharArray());
        if (int.TryParse(next.AsSpan(verb.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
        {
            Console.WriteLine($"  (waiting {seconds} s first)");

            // Pacing for the person running the harness, not a wait for the engine (feature 0014): the time to look at
            // the process tree while the request waits.
            await Task.Delay(TimeSpan.FromSeconds(seconds));
        }

        switch (verb)
        {
            case "quit":
                return true;
            case "stop":
                await engine.Threads.PauseAsync(thread, CancellationToken.None);
                Console.WriteLine("  paused");
                return false;
            default:
                ApprovalAnswer answer = verb switch
                {
                    "allow" => ApprovalAnswer.AllowOnce,
                    "always" => ApprovalAnswer.AlwaysAllow,
                    _ => ApprovalAnswer.Deny,
                };
                AnswerResult result = await engine.Threads.AnswerAsync(thread, card.RequestSeq, answer, answer == ApprovalAnswer.Deny ? note : null, CancellationToken.None);
                Console.WriteLine($"  answer result: {result}");
                return false;
        }
    }

    /// <summary>Manual check M4: delete the thread, then count what is left of it. Only counts are printed.</summary>
    private static async Task<int> DeleteAsync(SaffronEngine engine, AppPaths paths, string[] arguments)
    {
        string? id = Option(arguments, "--thread");
        if (id is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        string state = paths.ProviderStateDirectory("claude", id);
        List<string> sessions = Directory.Exists(state)
            ? [.. Directory.EnumerateFiles(state, "*.jsonl", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(name => Guid.TryParse(name, out _)).Distinct()]
            : [];
        // Feature 0004, section 4.5: the prompt's facts, then --remove (Delete thread and worktree) or Keep.
        DeletionPrompt prompt = await engine.Threads.DescribeDeletionAsync(new ThreadId(id), CancellationToken.None);
        Console.WriteLine($"prompt: worktree={prompt.HasWorktree} changes={prompt.UncommittedChanges} ahead={prompt.CommitsAhead} reachable={prompt.RepositoryReachable}");
        WorkspaceRemoval removal = arguments.Contains("--remove") ? WorkspaceRemoval.Remove : WorkspaceRemoval.Keep;
        await engine.Threads.DeleteAsync(new ThreadId(id), removal, CancellationToken.None);
        Console.WriteLine($"deleted with {removal}");
        await engine.StopAsync(CancellationToken.None);

        string logs = Path.Combine(paths.DataDirectory, new LoggingOptions().DirectoryName);
        List<string> needles = [id, .. sessions];
        if (Option(arguments, "--canary") is string canary)
        {
            needles.Add(canary);
        }

        int left = 0;
        foreach (string needle in needles)
        {
            int outsideLogs = FilesContaining(paths.DataDirectory, needle).Count(file => !file.StartsWith(logs, StringComparison.Ordinal));
            int inLogs = FilesContaining(logs, needle).Count;
            string label = needle == id ? "thread id" : sessions.Contains(needle) ? "session id" : "canary";
            Console.WriteLine($"{label}: {outsideLogs} files outside logs, {inLogs} log files");
            left += outsideLogs + (needle == id ? 0 : inLogs);
        }

        int temp = TempFolders(id).Count;
        Console.WriteLine($"temp folders naming the thread: {temp}");
        Console.WriteLine($"scratch folder exists: {Directory.Exists(paths.ScratchDirectory(id))}; config folder exists: {Directory.Exists(state)}");
        Console.WriteLine(left + temp == 0 ? "M4: nothing left" : "M4: SOMETHING IS LEFT");
        return left + temp == 0 ? 0 : 1;
    }

    private static List<string> TempFolders(string threadId)
    {
        List<string> found = [];
        foreach (string root in (string[])["/tmp", Path.TrimEndingDirectorySeparator(Path.GetTempPath())])
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string owner in Directory.GetDirectories(root, "claude-*"))
            {
                try
                {
                    found.AddRange(Directory.GetDirectories(owner, "*" + threadId + "*"));
                }
                catch (UnauthorizedAccessException)
                {
                    // Another account's folder.
                }
            }
        }

        return [.. found.Distinct()];
    }

    private static List<string> FilesContaining(string folder, string needle)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(needle);
        return Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf(bytes) >= 0)]
            : [];
    }

    private static long FolderSize(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;

    private static int FileCount(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count() : 0;

    private static string? Option(string[] arguments, string name)
    {
        int index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private static async Task<TResult> FirstAsync<T, TResult>(IAsyncEnumerable<T> stream, Func<T, TResult> select)
    {
        await foreach (T value in stream)
        {
            return select(value);
        }

        throw new InvalidOperationException("The stream was empty.");
    }

    /// <summary>The token of this run, in memory. Nothing is read from or written to a keychain.</summary>
    private sealed class MemorySecretStore : ISecretStore
    {
        private readonly Dictionary<SecretKey, string> _items = [];

        public void Put(SecretKey key, string value) => _items[key] = value;

        public Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
            Task.FromResult<SecretPresence>(_items.ContainsKey(key) ? new SecretPresent() : new SecretAbsent());

        public Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
            Task.FromResult<SecretReadResult>(_items.TryGetValue(key, out string? value) ? new SecretFound(new SecretText(value)) : new SecretNotFound());

        public Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken)
        {
            _items[key] = value.Reveal();
            return Task.FromResult(SecretStoreProblem.None);
        }

        public Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
        {
            _items.Remove(key);
            return Task.FromResult(SecretStoreProblem.None);
        }
    }

    /// <summary>
    /// Stands between the adapter and the real launcher to see what a test cannot: what the CLI was started with
    /// (argument list and the names of its variables, never a value) and what its init said. With a record file
    /// it also keeps every line the CLI wrote, with the token's value replaced should it ever appear.
    /// </summary>
    /// <param name="existingLogin">
    /// For a turn (a start that carries the token variable): the token and the per-thread configuration folder are
    /// removed, so the CLI signs in with its own existing login in its default folder, as the V2a and V2b checks did. No
    /// credential is read or copied by the harness. The preflight (no token) is left as built.
    /// </param>
    private sealed class RecordingLauncher(IProcessLauncher inner, string? recordFile, bool stripToken, bool existingLogin, string? token) : IProcessLauncher
    {
        private readonly List<string> _report = [];

        public IChildProcess Start(ProcessStart start)
        {
            if (stripToken)
            {
                Dictionary<string, string> environment = new(start.Environment);
                environment.Remove(SpawnContract.TokenVariable);
                start = start with { Environment = environment };
            }

            if (existingLogin && start.Environment.ContainsKey(SpawnContract.TokenVariable))
            {
                Dictionary<string, string> environment = new(start.Environment);
                environment.Remove(SpawnContract.TokenVariable);
                environment.Remove(SpawnContract.ConfigDirectoryVariable);
                start = start with { Environment = environment };
            }

            if (start.Arguments.Count > 1)
            {
                _report.Add("arguments: " + string.Join(' ', start.Arguments.Select(argument => argument.Length == 0 ? "\"\"" : argument)));
                _report.Add("environment names: " + string.Join(' ', start.Environment.Keys.Order(StringComparer.Ordinal)));
            }

            return new Recorded(inner.Start(start), this);
        }

        public void Report()
        {
            foreach (string line in _report)
            {
                Console.WriteLine(line);
            }
        }

        private void Saw(string line)
        {
            string safe = string.IsNullOrEmpty(token) ? line : line.Replace(token, "[redacted]", StringComparison.Ordinal);
            if (recordFile is not null)
            {
                File.AppendAllText(recordFile, safe + "\n");
            }

            if (!safe.Contains("\"subtype\":\"init\"", StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(safe);
                JsonElement root = document.RootElement;
                List<string> facts = [];
                foreach (string name in (string[])["claude_code_version", "tools", "mcp_servers", "skills", "slash_commands", "agents", "plugins", "memory_paths", "apiKeySource", "analytics_disabled", "product_feedback_disabled", "sandbox_enabled"])
                {
                    facts.Add(name + "=" + (root.TryGetProperty(name, out JsonElement value) ? Short(value) : "<absent>"));
                }

                _report.Add("init: " + string.Join("; ", facts));
            }
            catch (JsonException)
            {
                _report.Add("init: not JSON");
            }
        }

        private static string Short(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Array when value.GetArrayLength() == 0 => "[]",
            JsonValueKind.Array => "[" + string.Join(',', value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out JsonElement name) ? name.ToString() : item.ToString())) + "]",
            JsonValueKind.Object => "{" + string.Join(',', value.EnumerateObject().Select(property => property.Name)) + "}",
            _ => value.ToString(),
        };

        private sealed class Recorded(IChildProcess child, RecordingLauncher owner) : IChildProcess
        {
            public bool HasExited => child.HasExited;

            public int Id => child.Id;

            public ValueTask WriteLineAsync(string line, CancellationToken cancellationToken) => child.WriteLineAsync(line, cancellationToken);

            public void CloseInput() => child.CloseInput();

            public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
            {
                string? line = await child.ReadLineAsync(cancellationToken);
                if (line is not null)
                {
                    owner.Saw(line);
                }

                return line;
            }

            public ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken) => child.ReadErrorLineAsync(cancellationToken);

            public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => child.WaitForExitAsync(cancellationToken);

            public void KillTree() => child.KillTree();

            public ValueTask DisposeAsync() => child.DisposeAsync();
        }
    }
}
