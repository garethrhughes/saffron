using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Text;
using Saffron.Core.Timing;
using Saffron.Core.Workspace;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Runtime.Canary;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// The preflight (feature 0002, section 2.5 with departure X-3; risk R-021): the turn contract exactly, with no
/// token variable, fresh folders and a fixed text, against the pinned program. It passes only when every init
/// check holds and the CLI could not authenticate. Without a token no tool is called: it does not test the tool
/// policy, which rests on the per-turn init check, the tripwire and the manual checks per tested version. Slice 2b
/// (feature 0003, section 3.6): the contract has the bridge, a hub run is opened for it, and the run must be claimed by a
/// verified bridge (<c>preflight_bridge</c>); with no token no tool is called, so the permission path is not exercised.
/// Slice 2c (feature 0004, section 7): two more runs in Saffron's own canary project, as a checkout (A) and, with git, as
/// a worktree (B), each failing the version on any sign that a project's own Claude files loaded (AC-4).
/// </summary>
public sealed partial class ClaudeCodeProvider
{
    public const string PreflightText = "Saffron preflight";

    /// <summary>The model the preflight names. No request is made without a token, so which one does not matter; it is the default.</summary>
    private const string PreflightModel = "sonnet";

    private const string PreflightFolders = "preflight_folders";
    private const string PreflightDataFolderMissing = "preflight_data_folder_missing";
    private const string PreflightTimeout = "preflight_timeout";
    private const string PreflightNoResult = "preflight_no_result";
    private const string PreflightVersionMismatch = "preflight_version_mismatch";
    private const string PreflightAuthenticated = "preflight_authenticated";
    private const string PreflightWroteFiles = "preflight_wrote_files";
    private const string PreflightManagedSettings = "preflight_managed_settings";
    private const string PreflightBridge = "preflight_bridge";

    /// <summary>The prefix of every canary signal's code (section 7.3): <c>hook</c>, <c>mcp</c>, <c>skill</c>, <c>agent</c>, <c>command</c>, <c>plugin</c>, <c>env</c>, <c>runtime_files</c>, <c>instructions</c>, <c>wrote_files</c>.</summary>
    public const string IsolationPrefix = "preflight_isolation_";

    /// <summary>
    /// The canary's last signal: after the CLI's own leftovers were tidied, the canary differed from before the run. Every load
    /// signal is checked first, so it means only that the CLI left a file Saffron doesn't expect (ADR 0060): not Blocked.
    /// </summary>
    public const string IsolationWroteFiles = IsolationPrefix + "wrote_files";

    /// <summary>D-9: a file the canary planted was changed or removed. Blocked: Saffron's own files must stay as they were.</summary>
    public const string IsolationChangedFiles = IsolationPrefix + "changed_files";

    /// <summary>D-9: a file was added in, or as, a <c>.git</c> folder anywhere in the canary. Blocked: git reads what is there.</summary>
    public const string IsolationWroteGit = IsolationPrefix + "wrote_git";

    /// <summary>
    /// D-17: an added entry that is not a regular file or a folder (a symbolic link, a FIFO, a socket, a device) or that could
    /// not be looked at. Blocked: a link left in a project can point anywhere.
    /// </summary>
    public const string IsolationWroteLink = IsolationPrefix + "wrote_link";

    /// <summary>
    /// D-18, D-23: a file was added under, or as, a <c>.claude</c>, <c>.saffron</c> or <c>.vscode</c> folder, or named
    /// <c>CLAUDE.md</c>, <c>CLAUDE.local.md</c>, <c>.mcp.json</c> or <c>.envrc</c>, anywhere in the canary. Blocked: the user's
    /// own tools read those later on their own, so nothing left there is waived.
    /// </summary>
    public const string IsolationWroteDefinitions = IsolationPrefix + "wrote_definitions";

    private const string GitFolderName = ".git";

    /// <summary>
    /// D-18, D-23: names some tool reads on its own as definitions, instructions or settings: a folder of them, or the file
    /// itself. A path with any part so named blocks. Compared without case (D-19).
    /// </summary>
    private static readonly string[] DefinitionNames = [".claude", ".saffron", ".vscode", "CLAUDE.md", "CLAUDE.local.md", ".mcp.json", ".envrc"];

    /// <summary>How many differences of one run are logged; the rest are counted (D-10).</summary>
    private const int MostLoggedDifferences = PreflightStrayFiles.MostKept;

    public async Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pin);
        long started = Stopwatch.GetTimestamp();
        PreflightResult result = await RunPreflightAsync(pin, cancellationToken).ConfigureAwait(false);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        PreflightRan(_logger, result.Passed ? "passed" : "failed", result.Code ?? "none", milliseconds);
        return result;
    }

    private async Task<PreflightResult> RunPreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        // Review, last Minor: without the data folder there is no no-repository pin (contract 8): fail closed.
        if (_options.DataDirectory is null)
        {
            return new PreflightResult(false, PreflightDataFolderMissing);
        }

        // Step 1.
        if (CheckRuntime(pin) is string refused)
        {
            return new PreflightResult(false, refused);
        }

        // Step 9, taken first (D-7): managed settings can add hooks, and a hook would run during the preflight itself.
        if (ManagedSettingsPresent())
        {
            return new PreflightResult(false, PreflightManagedSettings);
        }

        // The bridge, as a turn's (section 3.5, step 2).
        if (BridgeRefusal() is string bridgeRefusal)
        {
            return new PreflightResult(false, bridgeRefusal);
        }

        if (_options.BridgeHub is not IBridgeHub hub)
        {
            return new PreflightResult(false, BridgeUnavailable);
        }

        // Step 2.
        string root = _options.PreflightDirectory;
        string config = Path.Combine(root, "config");
        string work = Path.Combine(root, "work");
        bool worktreeChecked = false;
        IReadOnlyList<string> stray = [];
        try
        {
            PrivateFiles.DeleteDirectory(root);
            PrivateFiles.CreateDirectory(root);
            PrivateFiles.CreateDirectory(config);
            PrivateFiles.CreateDirectory(work);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new PreflightResult(false, PreflightFolders);
        }

        try
        {
            string? code = await RunPreflightProcessAsync(pin, hub, config, FolderPolicy.Scratchpad(work), canary: null, cancellationToken).ConfigureAwait(false);

            // Step 8, once the process has gone.
            if (code is null && !HoldsOnlyPlaceholders(work))
            {
                code = PreflightWroteFiles;
            }

            if (code is null)
            {
                (code, stray, worktreeChecked) = await RunCanaryAsync(pin, hub, root, cancellationToken).ConfigureAwait(false);
            }

            // ADR 0060: a stray file is the last signal, so with it every other check of both runs held.
            bool onlyStray = code == IsolationWroteFiles;
            return new PreflightResult(code is null, code, (code is null || onlyStray) && worktreeChecked, stray.Count > 0 ? PreflightStrayFiles.Of(stray) : null);
        }
        finally
        {
            // Step 10.
            try
            {
                PrivateFiles.DeleteDirectory(root);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Removed before the next preflight, which starts by deleting the folder.
            }
        }
    }

    /// <summary>
    /// Any of the CLI's managed-settings paths on this machine (V-14). Checked by the preflight and before every
    /// spawn (infosec F11). What it cannot see: settings the CLI fetches from a server for an organisation's account
    /// (risk R-021).
    /// </summary>
    private bool ManagedSettingsPresent() => _options.ManagedSettingsPaths.Any(path => File.Exists(path) || Directory.Exists(path));

    /// <summary>
    /// Feature 0004, section 7: the canary planted, its repository and worktree made with Saffron's git when there is one, then
    /// run A in the project as a checkout and run B in the worktree. The first signal's code, or null; and whether run B ran.
    /// A stray file in run A does not stop run B (ADR 0060): any other signal there is the code; otherwise the files both runs
    /// added are named together, with the stray-file code (D-10). WorktreeChecked: run B ran to its end (reviewer Minor).
    /// </summary>
    private async Task<(string? Code, IReadOnlyList<string> Stray, bool WorktreeChecked)> RunCanaryAsync(
        RuntimePin pin, IBridgeHub hub, string root, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        CanaryProject canary;
        try
        {
            canary = CanaryProject.Plant(Path.Combine(root, "canary"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return (PreflightFolders, [], false);
        }

        bool git = await MakeCanaryRepositoryAsync(canary, cancellationToken).ConfigureAwait(false);
        try
        {
            canary.PlantUncommitted();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return (PreflightFolders, [], false);
        }

        FolderPolicy checkout = new(canary.Repository, FolderKind.Checkout, git ? [canary.GitDirectory] : []);
        (string? code, IReadOnlyList<string> stray) = await RunCanaryProcessAsync(
            pin, hub, Path.Combine(root, "config-a"), checkout, canary, canary.InstructionFiles, canary.Tree(_files), cancellationToken).ConfigureAwait(false);
        bool worktreeRan = false;
        if (git && (code is null || code == IsolationWroteFiles))
        {
            // Run B is compared with the tree as run A left it, so a file run A left is not counted again.
            FolderPolicy worktree = new(canary.Worktree, FolderKind.Worktree, [canary.WorktreeGitDirectory, canary.GitDirectory]);
            (string? codeB, IReadOnlyList<string> strayB) = await RunCanaryProcessAsync(
                pin, hub, Path.Combine(root, "config-b"), worktree, canary, canary.WorktreeInstructionFiles, canary.Tree(_files), cancellationToken).ConfigureAwait(false);
            worktreeRan = true;
            (code, stray) = codeB switch
            {
                null => (code, stray),
                IsolationWroteFiles => (codeB, [.. stray, .. strayB]),
                _ => (codeB, strayB),
            };
        }

        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        CanaryRan(_logger, code is null ? "passed" : "failed", code ?? "none", git, milliseconds);
        return (code, stray, worktreeRan);
    }

    /// <summary>Stream A's helper, given the canary's folders. Anything but true is no git; what it may have left half-made is removed.</summary>
    private async Task<bool> MakeCanaryRepositoryAsync(CanaryProject canary, CancellationToken cancellationToken)
    {
        bool made = false;
        if (_options.MakeCanaryRepository is { } make)
        {
            try
            {
                made = await make(canary.Repository, canary.Worktree, CanaryProject.Branch, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Git that fails in any way is no git: the worktree run is skipped and the result says so (D-29).
            catch (Exception failure) when (failure is not OperationCanceledException)
#pragma warning restore CA1031
            {
                made = false;
            }
        }

        made = made && Directory.Exists(canary.GitDirectory) && Directory.Exists(canary.WorktreeGitDirectory) && Directory.Exists(canary.Worktree);
        if (!made)
        {
            PrivateFiles.DeleteDirectory(canary.Worktree);
            PrivateFiles.DeleteDirectory(canary.GitDirectory);
        }

        return made;
    }

    /// <summary>
    /// One canary run (section 7.3): the contract run with its in-run signals, then, the CLI gone, the files it opened, any
    /// marker a hook or the bunfig preload wrote, and, after the CLI's own leftovers are tidied (Z-1), anything else written.
    /// </summary>
    private async Task<(string? Code, IReadOnlyList<string> Stray)> RunCanaryProcessAsync(
        RuntimePin pin, IBridgeHub hub, string config, FolderPolicy folder, CanaryProject canary, IReadOnlyList<string> instructions,
        IReadOnlyDictionary<string, string> baseline, CancellationToken cancellationToken)
    {
        try
        {
            PrivateFiles.CreateDirectory(config);
            canary.TrustIn(config);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return (PreflightFolders, []);
        }

        LeftoverRecord leftovers = CliLeftovers.Record(folder);
        IFileAccessWatch? watch = _options.FileAccessWatch is { IsSupported: true } supported ? supported : null;
        string? code;
        IReadOnlyList<string> opened;
        using (IFileAccessWatchHandle? handle = watch?.Watch(instructions))
        {
            code = await RunPreflightProcessAsync(pin, hub, config, folder, canary, cancellationToken).ConfigureAwait(false);
            opened = handle?.Opened() ?? [];
        }

        if (canary.HasFileNamed(CanaryProject.HookMarkerPrefix))
        {
            return (IsolationPrefix + "hook", []);
        }

        if (code is not null)
        {
            return (code, []);
        }

        if (canary.HasFileNamed(CanaryProject.PreloadMarker))
        {
            return (IsolationPrefix + "runtime_files", []);
        }

        if (opened.Count > 0)
        {
            return (IsolationPrefix + "instructions", []);
        }

        CliLeftovers.Tidy(leftovers);
        List<TreeDifference> differences = Differences(baseline, canary.Tree(_files));
        LogDifferences(differences);

        // D-9: any difference that is not a plain added file blocks, wherever it falls in order.
        // D-20: a blocking result names every blocking file, so the card can say which.
        List<TreeDifference> blocking = differences.FindAll(difference => !IsStray(difference));
        if (blocking.Count > 0)
        {
            return (BlockingCode(blocking[0]), [.. blocking.Select(difference => difference.Path)]);
        }

        return differences.Count == 0 ? (null, []) : (IsolationWroteFiles, [.. differences.Select(difference => difference.Path)]);
    }

    /// <summary>
    /// Feature 0017, AC-2, infosec L-2: the first <see cref="MostLoggedDifferences"/>, each its path relative to Saffron's own
    /// canary folder, made safe and capped, and how it differed; never what it holds.
    /// </summary>
    private void LogDifferences(List<TreeDifference> differences)
    {
        if (!_logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        for (int index = 0; index < differences.Count && index < MostLoggedDifferences; index++)
        {
            string shown = ShownPaths.Of(differences[index].Path);
            StrayFileFound(_logger, index + 1, differences.Count, shown, differences[index].Change);
        }
    }

    /// <summary>
    /// D-9, D-17: only a regular file or a folder added outside every <c>.git</c> folder (and not itself named <c>.git</c>) is a
    /// stray file.
    /// </summary>
    private static bool IsStray(TreeDifference difference) =>
        difference.Change == TreeChange.Added && !IsSpecial(difference) && !InGitFolder(difference) && !InDefinitionsFolder(difference);

    private static bool IsSpecial(TreeDifference difference) =>
        difference.Now is CanaryProject.LinkEntry or CanaryProject.OtherEntry or CanaryProject.UnreadableEntry;

    // D-19: without case, as a case-insensitive file system or tool would match them.
    private static bool InGitFolder(TreeDifference difference) => difference.Path.Split('/').Contains(GitFolderName, StringComparer.OrdinalIgnoreCase);

    private static bool InDefinitionsFolder(TreeDifference difference) =>
        difference.Path.Split('/').Any(part => DefinitionNames.Contains(part, StringComparer.OrdinalIgnoreCase));

    /// <summary>The code of a difference that is not a stray file: changed or removed, then a link or other entry, then git.</summary>
    private static string BlockingCode(TreeDifference difference) => difference switch
    {
        { Change: not TreeChange.Added } => IsolationChangedFiles,
        _ when IsSpecial(difference) => IsolationWroteLink,
        _ when InGitFolder(difference) => IsolationWroteGit,
        _ => IsolationWroteDefinitions,
    };

    /// <summary>
    /// Every path, in ordinal order, that is not the same in both trees (feature 0017, AC-1, D-10): added when only
    /// <paramref name="after"/> has it, removed when only <paramref name="before"/> does, otherwise changed.
    /// </summary>
    private static List<TreeDifference> Differences(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
    {
        List<TreeDifference> differences = [];
        foreach (string path in before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool was = before.TryGetValue(path, out string? then);
            bool now = after.TryGetValue(path, out string? current);
            if (!was)
            {
                differences.Add(new TreeDifference(path, TreeChange.Added, current));
            }
            else if (!now)
            {
                differences.Add(new TreeDifference(path, TreeChange.Removed, null));
            }
            else if (!string.Equals(then, current, StringComparison.Ordinal))
            {
                differences.Add(new TreeDifference(path, TreeChange.Changed, current));
            }
        }

        return differences;
    }

    /// <summary>How a path in the canary differs from before a run.</summary>
    private enum TreeChange { Added, Changed, Removed }

    /// <summary>A path relative to the canary's root, '/' between parts, how it differs, and what the tree now records for it.</summary>
    private readonly record struct TreeDifference(string Path, TreeChange Change, string? Now);


    /// <summary>
    /// The canary's signals in <c>init</c> (section 7.3), read before the 2b checks so the code says which plant loaded: any MCP
    /// server but the bridge, any skill or command, a canary plugin, a canary agent. A plugin that is listed loaded, even when its
    /// hook left no mark (issue #38); any other that is not the CLI's own is the init check's to refuse.
    /// </summary>
    private static string? CanaryInitSignal(InitLine init)
    {
        if (init.McpServers is { } servers && servers.Any(server => server.Name != SpawnContract.BridgeServerName))
        {
            return IsolationPrefix + "mcp";
        }

        if (init.Skills is > 0)
        {
            return IsolationPrefix + "skill";
        }

        if (init.SlashCommands is > 0)
        {
            return IsolationPrefix + "command";
        }

        if (init.Plugins is { } plugins && plugins.Any(plugin => plugin.Name.StartsWith(CanaryProject.NamePrefix, StringComparison.Ordinal)))
        {
            return IsolationPrefix + "plugin";
        }

        return init.Agents is { } agents && agents.Any(agent => agent.StartsWith(CanaryProject.NamePrefix, StringComparison.Ordinal))
            ? IsolationPrefix + "agent"
            : null;
    }

    /// <summary>
    /// The <c>env</c> signal (section 7.3, D-27): the CLI passes its whole environment to the bridge (V2b-7), so a canary name
    /// in the verified bridge's environment means settings <c>env</c>, <c>.env</c> or <c>.env.local</c> loaded. Names only, never
    /// values. A bridge whose environment cannot be read fails (closed).
    /// </summary>
    private string? CanaryEnvironmentSignal(BridgeRun run)
    {
        IReadOnlyList<string>? names = run.PeerPid is int pid ? _options.Processes!.EnvironmentNames(pid) : null;
        return names is null || names.Any(name => name.StartsWith(CanaryProject.EnvironmentPrefix, StringComparison.Ordinal)) ? IsolationPrefix + "env" : null;
    }

    /// <summary>Steps 3 to 7: null when the CLI said what an unauthenticated CLI under the contract says, and nothing else.</summary>
    private async Task<string?> RunPreflightProcessAsync(RuntimePin pin, IBridgeHub hub, string config, FolderPolicy folder, CanaryProject? canary, CancellationToken cancellationToken)
    {
        string work = folder.WorkingDirectory;
        long spawnedAt = Stopwatch.GetTimestamp();
        NewSession session = new(Guid.NewGuid());
        BridgeRun bridge;
        try
        {
            bridge = hub.Open(new RunId("preflight-" + session.Id.ToString("N")), new RefusingHandler());
        }
        catch (Exception failure) when (failure is InvalidOperationException or NotSupportedException)
        {
            return BridgeUnavailable;
        }

        using BridgeRun run = bridge;

        // X2b-I2, as a turn's: a hub that cannot listen hands out a run no bridge can claim, so nothing is started.
        if (run.Claimed is { IsFaulted: true, Exception.InnerException: BridgeUnavailableException })
        {
            return BridgeUnavailable;
        }

        IChildProcess process;
        try
        {
            BridgeLaunch launch = new(_options.Bridge!.ExecutablePath, run.Endpoint, run.FormatCapability(), PathsFor(folder));
            // Review round 3: a canary run with git is pinned to the canary's repository, as a project turn is to its own.
            // Round 4: a run with no repository (run 0, run A without git) points at one that never exists.
            GitPin? git = canary is not null && folder.WriteProtected.Count > 0
                ? folder.Kind == FolderKind.Worktree ? new GitPin(canary.WorktreeGitDirectory, canary.Worktree) : new GitPin(canary.GitDirectory, canary.Repository)
                : SpawnContract.NoRepository(_options.DataDirectory ?? throw new InvalidOperationException("Checked at the preflight's start."), work);
            process = _launcher.Start(SpawnContract.Preflight(pin, session, PreflightModel, config, work, _options.PassThroughEnvironment, launch, git));
        }
        catch (Win32Exception)
        {
            return RuntimeMissing;
        }
        catch (PlatformNotSupportedException)
        {
            return ProcessIsolationUnsupported;
        }

        run.ExpectParent(process.Id);
        ProcessTree? tree = _options.Processes!.Read(process.Id) is ProcessFacts facts ? new ProcessTree(_options.Processes, process.Id, facts.UserId, facts.StartTicks) : null;

        Task<int> errors = DrainErrorsAsync(process);
        Task<string?>? read = null;
        bool resultSeen = false;
        try
        {
            long deadline = Deadline.In(_time, _options.PreflightTimeout);
            await process.WriteLineAsync(SpawnContract.UserLine(PreflightText), cancellationToken).ConfigureAwait(false);
            bool verified = false;
            while (true)
            {
                read ??= process.ReadLineAsync(CancellationToken.None).AsTask();
                (bool arrived, string? line) = await WithinAsync(read, deadline, cancellationToken).ConfigureAwait(false);
                if (!arrived)
                {
                    return PreflightTimeout;
                }

                read = null;
                if (line is null)
                {
                    return PreflightNoResult;
                }

                // Step 7: any streamed event means a model answered.
                if (StreamLineParser.TypeOf(line) == "stream_event")
                {
                    return PreflightAuthenticated;
                }

                switch (StreamLineParser.Parse(line))
                {
                    case InitLine init:
                        if (canary is not null && CanaryInitSignal(init) is string signal)
                        {
                            LogInit(init, signal);
                            return signal;
                        }

                        string? mismatch = InitVerifier.FirstMismatch(init, work, SpawnContract.SessionId(session), SpawnContract.CliTools);
                        LogInit(init, mismatch);
                        if (mismatch is not null)
                        {
                            return InitVerifier.CodePrefix + mismatch;
                        }

                        if (!await ClaimedWithinAsync(run, deadline, cancellationToken).ConfigureAwait(false))
                        {
                            return PreflightBridge;
                        }

                        if (!string.Equals(init.Version, pin.Version, StringComparison.Ordinal))
                        {
                            return PreflightVersionMismatch;
                        }

                        // Read while the bridge is alive: it lives as long as the CLI.
                        if (canary is not null && CanaryEnvironmentSignal(run) is string environment)
                        {
                            return environment;
                        }

                        verified = true;
                        break;
                    case UnparseableLine:
                        return "stream_unparseable";
                    case AssistantLine or ToolResultLine or ResultLine when !verified:
                        return "init_missing";

                    // Departure X-3: the one assistant line allowed is the CLI's own, saying why it could not go on.
                    case AssistantLine assistant when !assistant.IsSynthetic || assistant.Error is null || assistant.ToolUses.Count > 0:
                        return PreflightAuthenticated;
                    case ToolResultLine:
                        return PreflightAuthenticated;
                    case ResultLine result:
                        resultSeen = true;
                        return result.IsError && result.ApiErrorStatus is null ? null : PreflightAuthenticated;
                    default:
                        break;
                }
            }
        }
        finally
        {
            tree?.Remember();
            await StopAsync(process, read, resultSeen, interrupt: false, "preflight", spawnedAt, tree: tree).ConfigureAwait(false);
            if (tree is not null)
            {
                int survivors = tree.Sweep();
                GroupKilled(_logger, "preflight", survivors);
            }

            await AfterStopAsync(process, errors).ConfigureAwait(false);
        }
    }

    /// <summary>The preflight's hub run: no token, so no call should come; any that does is denied.</summary>
    private sealed class RefusingHandler : IBridgeHandler
    {
        public ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken) =>
            ValueTask.FromResult(BridgeReply.Answer(PermissionTool.DenyText("Nothing runs during the preflight.")));
    }

    /// <summary>Step 8: the work folder holds nothing but the CLI's empty placeholders (V-10); no link, nothing with content.</summary>
    private static bool HoldsOnlyPlaceholders(string work)
    {
        EnumerationOptions everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        try
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(work).EnumerateFileSystemInfos("*", everything))
            {
                string relative = Path.GetRelativePath(work, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                bool expected = entry.LinkTarget is null && entry switch
                {
                    DirectoryInfo => FolderPlaceholders.Folders.Contains(relative, StringComparer.Ordinal),
                    FileInfo file => FolderPlaceholders.Files.Contains(relative, StringComparer.Ordinal) && file.Length == 0,
                    _ => false,
                };
                if (!expected)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Feature 0004, section 10: never a canary marker's path.
    [LoggerMessage(EventId = 4023, Level = LogLevel.Information, Message = "Isolation canary: {Outcome}, signal {Signal}, git used {GitUsed}, {Milliseconds} ms")]
    private static partial void CanaryRan(ILogger logger, string outcome, string signal, bool gitUsed, long milliseconds);

    // Feature 0017, AC-2: a path in Saffron's own temporary canary folder, relative to it, and the kind; no contents.
    [LoggerMessage(EventId = 4026, Level = LogLevel.Information, Message = "Isolation canary: a file differs ({Index} of {Count}), {RelativePath}, {Change}")]
    private static partial void StrayFileFound(ILogger logger, int index, int count, string relativePath, TreeChange change);

    [LoggerMessage(EventId = 4015, Level = LogLevel.Information, Message = "CLI preflight: {Outcome}, code {Code}, {Milliseconds} ms")]
    private static partial void PreflightRan(ILogger logger, string outcome, string code, long milliseconds);
}
