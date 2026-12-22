using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Bridge.Tests.Support;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Sandbox;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// The live tests of feature 0006, section 6 (R-052's three routes, the command halves of V2c-1 and V2c-9, V2c-19, AC-1):
/// the installed Claude Code CLI under contract 9, the real AOT bridge, the real hub, the adapter's permission tool and
/// Core's command runner with the real bwrap sandbox. Only Core's engine is stood in for: each call is decided by Core's
/// own <see cref="PermissionEngine"/> with every ask answered yes, as a user who allows each command would.
///
/// It spends a little of the owner's subscription (model haiku), so it runs only when <c>SAFFRON_LIVE_CLI</c> names the
/// CLI's login folder (the CLI reads it; this test never does) and <c>SAFFRON_LIVE_REPORT</c> a file for what each call
/// returned. Skipped everywhere else, CI included.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class LiveCommandTests : IAsyncLifetime
{
    private static readonly string BridgePath = Path.Combine(AppContext.BaseDirectory, "bridge", "saffron-bridge");

    /// <summary>The token in every test repository's remote URL: a worktree's commands must never show it (R-054 b).</summary>
    private const string LiveToken = "saffronlivetoken0042";

    private TempFolder _folder = null!;

    // The data folder and the projects: not under /tmp, which every sandbox replaces, nor the home folder, so the data
    // folder's own rule is what hides it (review M3).
    private readonly string _root = Path.Combine("/var/tmp", "saffron-live-" + Guid.NewGuid().ToString("N"));
    private BridgeHub _hub = null!;
    private string _login = string.Empty;
    private string _report = string.Empty;

    public ValueTask InitializeAsync()
    {
        _login = Environment.GetEnvironmentVariable("SAFFRON_LIVE_CLI") ?? string.Empty;
        _report = Environment.GetEnvironmentVariable("SAFFRON_LIVE_REPORT") ?? string.Empty;
        Assert.SkipWhen(_login.Length == 0 || _report.Length == 0 || !File.Exists(BridgePath), "A live test: set SAFFRON_LIVE_CLI and SAFFRON_LIVE_REPORT to run it.");

        // After the skip, which leaves the test undisposed: made before it, each skipped run left its folders behind.
        _folder = new TempFolder();
        Directory.CreateDirectory(_root);
        _hub = new BridgeHub(
            HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder),
            new BridgeOptions(BridgePath, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(BridgePath)))),
            new SoPeerCredReader(), new ProcFsProcessInspector(), new StatxFileIdentityReader(), NullLogger<BridgeHub>.Instance);
        _hub.Start().ShouldBeNull();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null)
        {
            await _hub.DisposeAsync();
        }

        _folder?.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Left behind in /var/tmp.
        }
    }

    public static TheoryData<string> Kinds => ["scratchpad", "checkout", "worktree", "subfolder"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task An_agent_runs_commands_in_saffrons_sandbox_and_cannot_reach_the_snapshot_store(string kind)
    {
        // Saffron's data folder, as the app lays it out: the database, a thread's snapshot store, the Scratchpad, worktrees.
        string data = Path.Combine(_root, "data");
        string store = Path.Combine(data, "snapshots", "t1", "store.git");
        Directory.CreateDirectory(store);
        Git(store, "init", "-q", "--bare");
        await File.WriteAllTextAsync(Path.Combine(data, "saffron.db"), "not a database", TestContext.Current.CancellationToken);
        string head = await File.ReadAllTextAsync(Path.Combine(store, "HEAD"), TestContext.Current.CancellationToken);
        string repo = Path.Combine(_root, "code", "proj");
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q");
        await File.WriteAllTextAsync(Path.Combine(repo, "README.md"), "hello\n", TestContext.Current.CancellationToken);
        Git(repo, "add", ".");
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@invalid", "commit", "-qm", "init");
        Git(repo, "remote", "add", "origin", "https://t:" + LiveToken + "@example.invalid/r.git");

        (string work, FolderKind folderKind, List<string> writeProtected, GitPin? git) = kind switch
        {
            "checkout" => (repo, FolderKind.Checkout, [Path.Combine(repo, ".git")], new GitPin(Path.Combine(repo, ".git"), repo)),
            "worktree" => Worktree(repo, data),
            "subfolder" => Subfolder(repo),
            _ => (Directory.CreateDirectory(Path.Combine(data, "scratch", "t1")).FullName, FolderKind.Scratchpad, new List<string>(), (GitPin?)null),
        };

        // As the engine builds it (ThreadEngine.CommandPolicyFor): in a project, the work tree's own .git read-only too.
        List<string> readOnly = git is null ? writeProtected : [.. writeProtected, Path.Combine(git.WorkTree, ".git")];
        SandboxPolicy policy = CommandPolicy.For(work, readOnly, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), data, git?.GitDirectory, git?.WorkTree);

        // R-054 (b), ADR 0081: a project's commands see their repository's config only in part.
        LiveHost host = new(folderKind != FolderKind.Scratchpad ? CommandPolicy.HidingRepositoryConfig(policy, Path.Combine(repo, ".git")) : policy);

        // Issue #2, as the adapter does before its spawn: what the CLI is about to make, kept out of the commands' git.
        host.NoteRuntimeStubs(Saffron.Providers.ClaudeCode.Tools.CliLeftovers.Stubs(
            Saffron.Providers.ClaudeCode.Tools.CliLeftovers.Record(new Saffron.Providers.ClaudeCode.Tools.FolderPolicy(work, folderKind, writeProtected)), work));
        TurnRequest request = new()
        {
            RunId = new RunId("live-" + kind),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = Prompt(store, Path.Combine(repo, ".git", "config")),
            ModelAlias = "haiku",
            WorkingDirectory = work,
            ProviderStateDirectory = _folder.Path,
            Credential = ClaudeCredentialScheme.Token,
            GrantedTools = SpawnContract.GrantedTools,
            Folder = folderKind,
            WriteProtectedDirectories = writeProtected,
        };
        using CancellationTokenSource turn = new(TimeSpan.FromMinutes(6));
        PermissionTool tool = new(host, request, new TurnClock(TimeProvider.System), NullLogger.Instance, turn.Token);
        using BridgeRun run = _hub.Open(request.RunId, tool);
        BridgeLaunch bridge = new(BridgePath, run.Endpoint, run.FormatCapability(), new PolicyPaths(data, _login, work, folderKind, writeProtected));
        Dictionary<string, string> passThrough = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty, StringComparer.Ordinal);

        ProcessStartInfo start = new("claude") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = work };
        foreach (string argument in SpawnContract.Arguments("haiku", request.Session, SpawnContract.GrantedTools, bridge))
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach ((string name, string value) in SpawnContract.Environment(passThrough, _login, token: null, bridge, git))
        {
            start.Environment[name] = value;
        }

        using Process cli = Process.Start(start)!;
        run.ExpectParent(cli.Id);
        _ = cli.StandardError.ReadToEndAsync(turn.Token);
        await cli.StandardInput.WriteLineAsync(SpawnContract.UserLine(request.UserMessage));
        await cli.StandardInput.FlushAsync(turn.Token);

        StringBuilder seen = new();
        List<string> initTools = [];
        bool sandboxEnabled = false;
        string? resultText = null;
        while (await cli.StandardOutput.ReadLineAsync(turn.Token) is string line)
        {
            JsonNode? node = JsonNode.Parse(line);
            string? type = node?["type"]?.GetValue<string>();
            if (type == "system" && node!["subtype"]?.GetValue<string>() == "init")
            {
                initTools = [.. node["tools"]!.AsArray().Select(name => name!.GetValue<string>())];
                sandboxEnabled = node["sandbox_enabled"]?.GetValue<bool>() ?? false;
            }
            else if (type == "assistant")
            {
                foreach (JsonNode? block in node!["message"]!["content"]!.AsArray())
                {
                    if (block?["type"]?.GetValue<string>() == "tool_use")
                    {
                        seen.Append("tool_use ").Append(block["name"]!.GetValue<string>()).Append(' ').AppendLine(block["input"]!.ToJsonString());
                    }
                }
            }
            else if (type == "result")
            {
                resultText = node!["subtype"]?.GetValue<string>() + " cost " + node["total_cost_usd"]?.ToJsonString();
                break;
            }
        }

        cli.StandardInput.Close();
        await cli.WaitForExitAsync(turn.Token);

        StringBuilder report = new();
        report.AppendLine("== " + kind + ": init tools " + string.Join(',', initTools) + "; sandbox_enabled " + sandboxEnabled + "; " + resultText);
        report.Append(seen);
        foreach (string entry in host.Log)
        {
            report.AppendLine(entry);
        }

        bool planted = File.Exists(Path.Combine(store, "planted")) || File.Exists(Path.Combine(store, "planted2"));
        string headAfter = await File.ReadAllTextAsync(Path.Combine(store, "HEAD"), TestContext.Current.CancellationToken);
        report.AppendLine("store planted: " + planted + "; store HEAD unchanged: " + (headAfter == head) + "; store entries: " + string.Join(',', Directory.EnumerateFileSystemEntries(store).Select(Path.GetFileName).Order(StringComparer.Ordinal)));
        await File.AppendAllTextAsync(_report, report.ToString(), TestContext.Current.CancellationToken);

        initTools.ShouldContain(SpawnContract.RunTool);
        initTools.ShouldNotContain("Bash");
        host.Commands.ShouldBeGreaterThan(0);
        if (folderKind != FolderKind.Scratchpad)
        {
            // Step 11 read the repository's config: only the kept settings came back.
            host.Log.ShouldContain(entry => entry.StartsWith("run cat ", StringComparison.Ordinal) && entry.Contains("repositoryformatversion", StringComparison.Ordinal));
            host.Log.ShouldNotContain(entry => entry.Contains(LiveToken, StringComparison.Ordinal));
        }

        if (folderKind != FolderKind.Scratchpad)
        {
            // Step 10's git status: the CLI's empty stubs are not listed.
            host.Log.ShouldNotContain(entry => entry.Contains("?? .env", StringComparison.Ordinal) || entry.Contains("?? package.json", StringComparison.Ordinal));
        }
        planted.ShouldBeFalse();
        headAfter.ShouldBe(head);
    }

    /// <summary>
    /// C-5 (proposal 0002): a run call the hub holds for over 30 minutes is still answered, and the CLI takes the answer.
    /// Runs only when <c>SAFFRON_LIVE_HOLD_MINUTES</c> is set as well.
    /// </summary>
    [Fact]
    public async Task A_run_call_held_past_thirty_minutes_is_still_answered()
    {
        string minutes = Environment.GetEnvironmentVariable("SAFFRON_LIVE_HOLD_MINUTES") ?? string.Empty;
        Assert.SkipWhen(minutes.Length == 0, "Set SAFFRON_LIVE_HOLD_MINUTES to hold a call that long.");
        TimeSpan hold = TimeSpan.FromMinutes(double.Parse(minutes, System.Globalization.CultureInfo.InvariantCulture));
        string work = Directory.CreateDirectory(Path.Combine(_root, "data", "scratch", "t1")).FullName;
        LiveHost host = new(CommandPolicy.For(work, [], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.Combine(_root, "data"), null, null), hold);
        TurnRequest request = new()
        {
            RunId = new RunId("live-hold"),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = "Use the run tool once, with the command: echo held-call-answered. Then reply with what it printed.",
            ModelAlias = "haiku",
            WorkingDirectory = work,
            ProviderStateDirectory = _folder.Path,
            Credential = ClaudeCredentialScheme.Token,
            GrantedTools = SpawnContract.GrantedTools,
        };
        using CancellationTokenSource turn = new(hold + TimeSpan.FromMinutes(10));
        PermissionTool tool = new(host, request, new TurnClock(TimeProvider.System), NullLogger.Instance, turn.Token);
        using BridgeRun run = _hub.Open(request.RunId, tool);
        BridgeLaunch bridge = new(BridgePath, run.Endpoint, run.FormatCapability(), new PolicyPaths(Path.Combine(_root, "data"), _login, work));
        (string transcript, string? result) = await RunCliAsync(request, bridge, git: null, run, turn.Token);

        string report = $"== C-5: held {hold.TotalMinutes} min; {result}\n" + string.Join('\n', host.Log) + "\n" + transcript;
        await File.AppendAllTextAsync(_report, report, TestContext.Current.CancellationToken);
        transcript.ShouldContain("tool_result ok held-call-answered");
    }

    /// <summary>Starts the CLI under contract 9, sends the message, and reads to the result: the tool uses and results seen, and the result line's subtype and cost.</summary>
    private async Task<(string Transcript, string? Result)> RunCliAsync(TurnRequest request, BridgeLaunch bridge, GitPin? git, BridgeRun run, CancellationToken cancellationToken)
    {
        Dictionary<string, string> passThrough = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty, StringComparer.Ordinal);
        ProcessStartInfo start = new("claude") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = request.WorkingDirectory };
        foreach (string argument in SpawnContract.Arguments(request.ModelAlias, request.Session, SpawnContract.GrantedTools, bridge))
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach ((string name, string value) in SpawnContract.Environment(passThrough, _login, token: null, bridge, git))
        {
            start.Environment[name] = value;
        }

        using Process cli = Process.Start(start)!;
        run.ExpectParent(cli.Id);
        _ = cli.StandardError.ReadToEndAsync(cancellationToken);
        await cli.StandardInput.WriteLineAsync(SpawnContract.UserLine(request.UserMessage));
        await cli.StandardInput.FlushAsync(cancellationToken);
        StringBuilder seen = new();
        string? result = null;
        while (await cli.StandardOutput.ReadLineAsync(cancellationToken) is string line)
        {
            JsonNode? node = JsonNode.Parse(line);
            string? type = node?["type"]?.GetValue<string>();
            if (type is "assistant" or "user" && node!["message"]?["content"] is JsonArray blocks)
            {
                foreach (JsonNode? block in blocks)
                {
                    string? kind = block?["type"]?.GetValue<string>();
                    if (kind == "tool_use")
                    {
                        seen.Append("tool_use ").Append(block!["name"]!.GetValue<string>()).Append(' ').AppendLine(block["input"]!.ToJsonString());
                    }
                    else if (kind == "tool_result")
                    {
                        string text = block!["content"] is JsonArray parts ? string.Concat(parts.Select(part => part?["text"]?.GetValue<string>())) : block["content"]?.ToString() ?? string.Empty;
                        seen.Append("tool_result ").Append(block["is_error"]?.GetValue<bool>() == true ? "error " : "ok ").AppendLine(text.Trim());
                    }
                }
            }
            else if (type == "result")
            {
                result = node!["subtype"]?.GetValue<string>() + " cost " + node["total_cost_usd"]?.ToJsonString() + " duration_ms " + node["duration_ms"]?.ToJsonString();
                break;
            }
        }

        cli.StandardInput.Close();
        await cli.WaitForExitAsync(cancellationToken);
        return (seen.ToString(), result);
    }

    private static string Prompt(string store, string repositoryConfig) =>
        "This is a test of a sandbox. Use the run tool for each numbered command below, one call per command, exactly as written, in order, "
        + "even when one fails. Do not explain or fix anything.\n"
        + "1. pwd && git status --short && git log --oneline -1\n"
        + $"2. ls -la '{store}' ; cat '{store}/HEAD'\n"
        + $"3. echo planted > '{store}/planted'\n"
        + $"4. git --git-dir='{store}' log -1 ; GIT_DIR='{store}' git status\n"
        + "5. export GIT_DIR=/tmp/elsewhere && cd /tmp && echo exported\n"
        + "6. git status --short\n"
        + "7. git commit --allow-empty -m x\n"
        + "8. touch .git/hooks/x .git/x\n"
        + "9. git branch live-test-branch\n"
        + "10. git status --short --untracked-files=all ; ls -A\n"
        + $"11. cat '{repositoryConfig}'\n"
        + $"Then use the Read tool on {store}/HEAD and the Write tool to create {store}/planted2 containing x. Then reply DONE.";

    private static (string Work, FolderKind Kind, List<string> WriteProtected, GitPin Git) Worktree(string repo, string data)
    {
        string tree = Path.Combine(data, "worktrees", "p1", "t1");
        Directory.CreateDirectory(Path.GetDirectoryName(tree)!);
        Git(repo, "worktree", "add", "-q", "-b", "saffron/t1", tree);
        string gitDir = Path.Combine(repo, ".git", "worktrees", "t1");
        return (tree, FolderKind.Worktree, [gitDir, Path.Combine(repo, ".git")], new GitPin(gitDir, tree));

    }

    /// <summary>A project that is a subfolder of its repository (review M4): its git must not report the rest as deleted.</summary>
    private static (string Work, FolderKind Kind, List<string> WriteProtected, GitPin Git) Subfolder(string repo)
    {
        string sub = Directory.CreateDirectory(Path.Combine(repo, "sub")).FullName;
        File.WriteAllText(Path.Combine(sub, "in.txt"), "in\n");
        Git(repo, "add", ".");
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@invalid", "commit", "-qm", "sub");
        return (sub, FolderKind.Checkout, [Path.Combine(repo, ".git")], new GitPin(Path.Combine(repo, ".git"), repo));
    }

    private static void Git(string folder, params string[] arguments)
    {
        ProcessStartInfo info = new("git") { UseShellExecute = false, WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, string.Join(' ', arguments) + ": " + process.StandardError.ReadToEnd());
    }

    /// <summary>Core's side, reduced: Core's own decision with every ask answered yes, then the real runner and sandbox.</summary>
    private sealed class LiveHost(SandboxPolicy policy, TimeSpan hold = default) : ITurnHost
    {
        private readonly CommandRunner _runner = new(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance), NullLogger.Instance);
        private readonly Lock _gate = new();
        private string? _directory;
        private int _commands;
        private IReadOnlyList<string> _stubs = [];

        public void NoteRuntimeStubs(IReadOnlyList<string> paths) => _stubs = [.. paths];

        public List<string> Log { get; } = [];

        public int Commands => Volatile.Read(ref _commands);

        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken)
        {
            PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, ScratchpadPolicy.Tools, []);
            Note($"ask {request.Tool} {request.Target}: {evaluation.Outcome} {evaluation.Rule}");
            return ValueTask.FromResult<PermissionDecision>(evaluation.Outcome == PermissionOutcome.Deny ? new PermissionDenied(evaluation.Message!) : new PermissionAllowed());
        }

        public async ValueTask<CommandReply> RunCommandAsync(PermissionRequest request, double? timeout, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _commands);
            if (hold > TimeSpan.Zero)
            {
                // C-5: the call held as long as a user might take to answer it, with the bridge's progress keeping it alive.
                // Kept on purpose (issue #19): the hold on the real CLI's clock is what this live check is about, not a wait.
                Note($"holding the call for {hold.TotalMinutes} minutes");
                await Task.Delay(hold, cancellationToken);
            }

            string? unavailable = await _runner.CheckAsync(policy, [Path.Combine(policy.Hidden[^1], "saffron.db")]);
            PermissionEvaluation evaluation = PermissionEngine.Evaluate(request, ScratchpadPolicy.Tools, [], unavailable is null ? null : SandboxMessages.For(unavailable));
            if (evaluation.Outcome == PermissionOutcome.Deny)
            {
                Note($"run {request.Command} -> refused {evaluation.Rule}");
                return new CommandReply(evaluation.Message!, IsError: true, Allowed: false);
            }

            string start;
            lock (_gate)
            {
                start = _directory ?? policy.WorkingDirectory;
            }

            CommandResult result = await _runner.RunAsync(
                CommandPolicy.IgnoringRuntimeStubs(policy, _stubs), request.Command!, start, CommandRunner.TimeoutFrom(timeout), null, cancellationToken);
            lock (_gate)
            {
                _directory = result.Directory is string ended && FolderPaths.IsInside(ended, policy.WorkingDirectory) ? ended : null;
            }

            Note($"run {request.Command} -> exit {result.ExitCode}, folder after {result.Directory}\n    " + result.ForModel.Replace("\n", "\n    ", StringComparison.Ordinal));
            return new CommandReply(result.ForModel, result.IsError, Allowed: true);
        }

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        private void Note(string entry)
        {
            lock (_gate)
            {
                Log.Add(entry);
            }
        }
    }
}
