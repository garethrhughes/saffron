using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS. What the <c>terminal-engine</c> fixture changes in the real composition
/// (feature 0044, scripts/fidelity/check-terminal-engine.sh), and the <c>live</c> one in a rehearsal (feature 0046, REHEARSE of
/// scripts/fidelity/check-live.sh). Read by <see cref="Composition.EngineServices"/> in a hooks build.
/// </summary>
/// <param name="Folder">The run's own folder, outside the project and the data folder: the scripts, and what the provider was sent.</param>
/// <param name="Approval">The answer given to every command's approval: <c>allow</c>, <c>deny</c> or <c>ask_user</c>. Null: the provider can answer none.</param>
public sealed record ScriptedTurns(string Folder, string? Approval = null)
{
    /// <summary>Names the folder; without it the fixture has no provider to run and the app doesn't start.</summary>
    public const string FolderVariable = "SAFFRON_SCRIPTED_TURNS";

    public const string ApprovalVariable = "SAFFRON_SCRIPTED_APPROVAL";
}

/// <summary>Starts nothing: with the scripted provider, the CLI adapter's own starts (the version probe, the preflight, a turn) are a fault of the fixture.</summary>
public sealed class NoCliLauncher : IProcessLauncher
{
    public IChildProcess Start(ProcessStart start) => throw new InvalidOperationException("With scripted turns the CLI is never started.");
}

/// <summary>
/// Stands where the CLI adapter does, with no model: a turn runs the commands of a script, one after another, through the real way in: the shipped
/// <c>saffron-bridge</c> as a process, Core's hub on its socket, and the adapter's own <see cref="PermissionTool"/>. So the decision, the card, the runner
/// and the sandbox are Saffron's. The adapter lends its names and its credential's shape; nothing here calls what would start a program of its own.
/// A message whose last line is <c>do &lt;name&gt;</c> runs <c>&lt;folder&gt;/&lt;name&gt;.commands</c>, one command on each line. One that holds
/// <see cref="ExactlyWords"/>, as drive_live.py words its tasks, runs what follows, up to the last bracket. Any other is answered at once.
/// Each message is kept as it came in <c>&lt;folder&gt;/prompts/&lt;launch&gt;-&lt;number&gt;.txt</c>.
/// </summary>
public sealed class BridgeScriptProvider(IProvider names, ScriptedTurns turns, BridgeOptions bridge, IProcessInspector processes, ILogger logger) : IProvider
{
    private const string Reply = "Done.";
    private const string DoWord = "do ";
    private const string ExactlyWords = "with exactly this command: ";
    private const string NoteStart = " (";
    private const double CommandTimeoutMilliseconds = 600_000;
    private const string Version = "0.0.0";

    private readonly long _started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private int _prompts;

    public ProviderId Id => names.Id;

    public string DisplayName => names.DisplayName;

    public ProviderCapabilities Capabilities => names.Capabilities;

    public ICredentialScheme Credentials => names.Credentials;

    public string RuntimeName => "Scripted turns";

    public string ModelFamilyName => names.ModelFamilyName;

    public string AccountName => names.AccountName;

    public IReadOnlyCollection<string> KnownToolNames => names.KnownToolNames;

    public int RuntimeContractVersion => names.RuntimeContractVersion;

    public Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken) => names.ModelsAsync(cancellationToken);

    public bool IsTestedVersion(string version) => version == Version;

    /// <summary>A program that isn't there: a start of it would fail.</summary>
    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(turns.Folder, "no-program");
        return Task.FromResult(new RuntimeResolution(new RuntimePin(path, path, 1, 1, 1, 1, Version, 1, 1), RefusedCode: null, path, path, Version));
    }

    public string? CheckRuntime(RuntimePin pin) => null;

    // No program, so nothing of it to name, verify or tidy up; and no title, so a thread keeps its first line, which the drivers look for.
    public string? TestedVersion => null;

    public string? RuntimeProjectFiles => null;

    public string? SmallModelAlias => names.SmallModelAlias;

    public bool PreflightBlocks(string code) => false;

    public bool PreflightLeftUnexpectedFile(string code) => false;

    public string? VerifyRuntime(RuntimePin pin) => CheckRuntime(pin);

    public Task TidyAsync(SessionDataRef data, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<TitleReply?> TitleAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken) => Task.FromResult<TitleReply?>(null);

    /// <summary>The adapter's own, so the same models count as tested, but for the version, which is the stand-in's.</summary>
    public CheckerSupport? Checker => turns.Approval is null || names.Checker is not CheckerSupport support ? null : support with { CheckedRuntimeVersions = [Version] };

    /// <summary>The same answer to every command, whatever it is: no model is asked. It names the model that a real one would have been.</summary>
    public async Task<CheckReply?> CheckAsync(CheckRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (turns.Approval is not string approval)
        {
            return null;
        }

        string alias = request.ModelAlias ?? ClaudeCodeProvider.AliasOf(request.Size);
        IReadOnlyList<ModelInfo> models = await names.ModelsAsync(cancellationToken).ConfigureAwait(false);
        JsonObject answer = new() { ["does"] = "Whatever it does. No model was asked.", ["answer"] = approval, ["reason"] = "This is a rehearsal and no model was asked." };
        return new CheckReply(answer.ToJsonString()) { Model = models.FirstOrDefault(model => model.Alias == alias)?.Model };
    }

    public Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken) =>
        Task.FromResult(new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: true));

    public Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Directory.Exists(data.ProviderStateDirectory))
        {
            Directory.Delete(data.ProviderStateDirectory, recursive: true);
        }

        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        await KeepPromptAsync(request.UserMessage, cancellationToken).ConfigureAwait(false);
        if (await host.ReadCredentialAsync(request.Credential, cancellationToken).ConfigureAwait(false) is not SecretFound)
        {
            yield return Failed("credential_missing");
            yield break;
        }

        yield return new SessionStarted(request.Session is ResumeSession resumed ? resumed.Handle : ((NewSession)request.Session).Id.ToString(), Version);
        string[] commands = await CommandsAsync(request.UserMessage, cancellationToken).ConfigureAwait(false);
        if (commands.Length > 0)
        {
            PermissionTool tool = new(host, request, new TurnClock(TimeProvider.System), logger, cancellationToken);
            using BridgeRun run = host.OpenBridge(request.RunId, tool);
            using BridgeClient client = await BridgeClient.StartAsync(bridge, run, request.RunId, host, processes, cancellationToken).ConfigureAwait(false);
            foreach (string command in commands)
            {
                string callId = "toolu_" + Guid.NewGuid().ToString("N");
                JsonObject arguments = new() { ["command"] = command, ["description"] = "Print as it is told", ["timeout"] = CommandTimeoutMilliseconds };
                JsonObject meta = new() { [PermissionTool.ToolUseIdKey] = callId };

                // The row's words are the adapter's own, read from the same call.
                (PermissionRequest asked, _) = PermissionTool.ParseCommand(new BridgeCall(McpResults.RunTool, Element(arguments), Element(meta)), FolderPolicy.For(request), request.GrantedTools)
                    ?? throw new InvalidOperationException("The adapter can't read the script's command.");
                yield return new ToolCallStarted(callId, asked.Tool, asked.Effect, asked.Target, asked.InputJson, asked.Verdict);
                (string text, bool isError) = await client.CallAsync(McpResults.RunTool, arguments, meta, cancellationToken).ConfigureAwait(false);
                ToolOutcome outcome = tool.TakeAnswer(callId) != true ? ToolOutcome.Denied : isError ? ToolOutcome.Failed : ToolOutcome.Succeeded;
                yield return new ToolResult(callId, outcome, text, OmittedBlocks: 0);
            }
        }

        yield return new MessageStarted();
        yield return new TextDelta(Reply);
        yield return new MessageCompleted(Reply);
        yield return new TurnCompleted();
    }

    private static TurnFailed Failed(string code) => new(RunErrorKind.ProviderError, Retryable: false, RetryAfter: null, code);

    private static JsonElement Element(JsonObject node)
    {
        using JsonDocument document = JsonDocument.Parse(node.ToJsonString());
        return document.RootElement.Clone();
    }

    private async Task<string[]> CommandsAsync(string message, CancellationToken cancellationToken)
    {
        string last = message.TrimEnd().Split('\n')[^1];
        if (last.IndexOf(ExactlyWords, StringComparison.Ordinal) is >= 0 and int at)
        {
            string command = last[(at + ExactlyWords.Length)..];
            return [command.LastIndexOf(NoteStart, StringComparison.Ordinal) is > 0 and int note ? command[..note] : command];
        }

        return last.StartsWith(DoWord, StringComparison.Ordinal)
            ? await File.ReadAllLinesAsync(Path.Combine(turns.Folder, last[DoWord.Length..] + ".commands"), cancellationToken).ConfigureAwait(false)
            : [];
    }

    /// <summary>Under its own name once it is whole, so whoever waits for it never reads half.</summary>
    private async Task KeepPromptAsync(string message, CancellationToken cancellationToken)
    {
        // The launch first: the next one, on the same folder, never writes over what this one was sent.
        string name = string.Create(CultureInfo.InvariantCulture, $"{_started}-{Interlocked.Increment(ref _prompts):D3}.txt");
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(turns.Folder, "prompts")).FullName, name);
        await File.WriteAllTextAsync(file + ".part", message, cancellationToken).ConfigureAwait(false);
        File.Move(file + ".part", file, overwrite: true);
    }

    /// <summary>The runtime's side of the bridge: the shipped program, started as the leader of its own session, and one call at a time over its two pipes.</summary>
    private sealed class BridgeClient : IDisposable
    {
        private readonly Process _process;
        private int _calls;

        private BridgeClient(Process process) => _process = process;

        public static async Task<BridgeClient> StartAsync(BridgeOptions bridge, BridgeRun run, RunId id, ITurnHost host, IProcessInspector processes, CancellationToken cancellationToken)
        {
            ProcessStartInfo start = new(bridge.ExecutablePath, ["serve"]) { StartDetached = true, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
            start.Environment.Clear();
            start.Environment[SpawnContract.BridgeEndpointVariable] = run.Endpoint;
            start.Environment[SpawnContract.BridgeCapabilityVariable] = run.FormatCapability();
            run.ExpectParent(Environment.ProcessId);
            BridgeClient client = new(Process.Start(start) ?? throw new InvalidOperationException("The bridge did not start."));
            try
            {
                // As the adapter does for the CLI: were Saffron killed, its next start ends what is left.
                int pid = client._process.Id;
                ProcessFacts facts = processes.Read(pid) ?? throw new InvalidOperationException("The bridge ended at once.");
                await host.NoteProcessAsync(new ProcessMark(id, pid, pid, facts.StartTicks, processes.BootId ?? string.Empty), cancellationToken).ConfigureAwait(false);
                Task ended = client._process.WaitForExitAsync(cancellationToken);
                if (await Task.WhenAny(run.Claimed, ended).ConfigureAwait(false) == ended)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("The bridge ended before it claimed its run.");
                }

                await run.Claimed.ConfigureAwait(false);
                return client;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        public async Task<(string Text, bool IsError)> CallAsync(string tool, JsonObject arguments, JsonObject meta, CancellationToken cancellationToken)
        {
            JsonObject call = new()
            {
                ["jsonrpc"] = "2.0",
                ["id"] = ++_calls,
                ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments, ["_meta"] = meta },
            };
            await _process.StandardInput.WriteLineAsync(call.ToJsonString().AsMemory(), cancellationToken).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            string line = await _process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("The bridge closed its output.");
            JsonNode result = JsonNode.Parse(line)?["result"] ?? throw new InvalidOperationException("The bridge answered with an error.");
            return (result["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty, result["isError"]?.GetValue<bool>() ?? false);
        }

        public void Dispose()
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit();
            }

            _process.Dispose();
        }
    }
}
