using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The adapter with a fake process, a clock moved by hand, a log that is kept, and a pinned CLI made of fake file
/// identities laid out as the owner's install is (V-1): a link in a <c>bin</c> folder to a versioned file in a
/// group-writable folder of the user's private group. From slice 2b: a hub in memory, processes in memory, the CLI's
/// running image and the bridge's file with known digests, and a stand-in CLI that asks the hub before each call.
/// </summary>
public sealed class AdapterFixture : IDisposable
{
    public const string BinFolder = "/opt/saffron-fixture/bin";
    public const string VersionsFolder = "/opt/saffron-fixture/versions";

    /// <summary>Where the CLI is found on PATH: a link.</summary>
    public const string Found = BinFolder + "/claude";

    /// <summary>The link's final target, which is what is started.</summary>
    public const string Executable = VersionsFolder + "/2.1.332";

    /// <summary>Where the head put <c>saffron-bridge</c>.</summary>
    public const string BridgeExecutable = "/opt/saffron-fixture/app/saffron-bridge";

    /// <summary>The digest the build recorded for the bridge.</summary>
    public const string BridgeSha256 = "b1d9e0c2a3f4b5c6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c0";

    public const string ThreadKey = "0193a6f0c0de7000a000000000000001";

    /// <summary>The user the fake processes run as.</summary>
    public const uint User = 1000;

    public static readonly byte[] ElfStart = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    /// <summary>The bytes of the CLI's running image, as /proc/pid/exe would give them.</summary>
    public static readonly byte[] CliImage = [.. ElfStart, .. "fixture CLI 2.1.332"u8];

    /// <summary>The content hash of <see cref="CliImage"/>, which the pin records.</summary>
    public static readonly string CliSha256 = Convert.ToHexStringLower(SHA256.HashData(CliImage));

    public AdapterFixture()
    {
        Root = Directory.CreateTempSubdirectory("saffron-adapter-").FullName;
        StateDirectory = Path.Combine(Root, "provider", "claude", "threads", ThreadKey);
        TempRoot = Path.Combine(Root, "tmp");
        Directory.CreateDirectory(TempRoot);
        Files.Folder(BinFolder);
        Files.Link(Found, Executable);
        Files.Folder(VersionsFolder, mode: 0x1FD /* 0775 */);
        Files.File(Executable);
        Files.Ancestors(BinFolder);
        Hashes[Executable] = CliSha256;
        Hashes[BridgeExecutable] = BridgeSha256;
        Host = new StubTurnHost { Hub = Hub, Decision = new PermissionAllowed() };
        Launcher.Started = (process, start) =>
        {
            if (start.OwnSession)
            {
                // A session leader, as StartDetached makes it: its group and session are its pid.
                Processes.Add(new ProcessFacts(process.Id, Environment.ProcessId, process.Id, process.Id, User, StartTicks: 7_700), RunningImage);
            }
        };
        Options = new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/opt/saffron-fixture/bin:/usr/bin", ["HOME"] = "/home/someone", ["LANG"] = "en_AU.UTF-8" },
            ProbeStateDirectory = Path.Combine(Root, "provider", "claude", "probe"),
            PreflightDirectory = Path.Combine(Root, "provider", "preflight"),
            ManagedSettingsPaths = [Path.Combine(Root, "etc", "managed-settings.json"), Path.Combine(Root, "etc", "managed-settings.d")],
            TempRoots = [TempRoot],
            CacheRoots = [CacheRoot],
            FindExecutable = (name, path) =>
            {
                PathSearches++;
                return ExecutableIsOnPath ? Found : null;
            },
            ReadLinkTarget = Files.ReadLink,
            ReadFirstBytes = path => FirstBytes.GetValueOrDefault(path, ElfStart),
            HashFile = path => Hashes.GetValueOrDefault(path),
            Bridge = new BridgeOptions(BridgeExecutable, BridgeSha256),
            BridgeHub = Hub,
            Processes = Processes,
            DataDirectory = DataDirectory,
        };
    }

    public string Root { get; }

    public string StateDirectory { get; }

    public string TempRoot { get; }

    /// <summary>Stands for <c>~/.cache/claude-cli-nodejs</c> (Z-5).</summary>
    public string CacheRoot => Path.Combine(Root, "cache", "claude-cli-nodejs");

    /// <summary>Saffron's data folder as the policy names it.</summary>
    public static string DataDirectory => "/home/someone/.local/share/saffron";

    public bool ExecutableIsOnPath { get; set; } = true;

    /// <summary>How many times the adapter looked on PATH.</summary>
    public int PathSearches { get; private set; }

    public ClaudeCodeOptions Options { get; set; }

    public FakeFileIdentityReader Files { get; } = new();

    /// <summary>A file's first bytes, where they are not an ELF header.</summary>
    public Dictionary<string, byte[]> FirstBytes { get; } = new(StringComparer.Ordinal);

    /// <summary>Each file's content hash, as <see cref="ClaudeCodeOptions.HashFile"/> answers; a path not here cannot be read.</summary>
    public Dictionary<string, string> Hashes { get; } = new(StringComparer.Ordinal);

    /// <summary>What /proc/pid/exe of the next started CLI holds. Set to something else to stand for a binary swapped at the start.</summary>
    public byte[] RunningImage { get; set; } = CliImage;

    public FakeProcessLauncher Launcher { get; } = new();

    public FakeBridgeHub Hub { get; } = new();

    public FakeProcessInspector Processes { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public CapturingLogger<ClaudeCodeProvider> Log { get; } = new();

    public StubTurnHost Host { get; set; }

    /// <summary>What each forwarded call was answered, in order, across every bridged process.</summary>
    public List<BridgeReply> Replies { get; } = [];

    /// <summary>A stand-in CLI that failed while it played its part: a test that sees one has a broken script.</summary>
    public List<Exception> PumpFailures { get; } = [];

    public ClaudeCodeProvider Provider => new(Options, Launcher, Files, Time, Log);

    /// <summary>The pin of the fixture's CLI as the files now are.</summary>
    public RuntimePin Pin(string version = "2.1.332")
    {
        FileIdentity target = Files.Identities[Executable];
        return new RuntimePin(Found, Executable, target.Device, target.Inode, target.Size, target.ModifiedUnixMs, version, ResolvedAt: 1_796_000_000_000, target.ChangedUnixMs, CliSha256);
    }

    public TurnRequest Request(SessionRef? session = null, string message = "Hello", IReadOnlyList<string>? tools = null) => new()
    {
        RunId = new RunId("run-1"),
        Session = session ?? new NewSession(Guid.Parse(Recorded.Session)),
        UserMessage = message,
        ModelAlias = "sonnet",
        WorkingDirectory = Recorded.WorkingDirectory,
        ProviderStateDirectory = StateDirectory,
        Credential = ClaudeCredentialScheme.Token,
        GrantedTools = tools ?? [],
        Runtime = Pin(),
    };

    /// <summary>A turn with the six Scratchpad tools granted (slice 2b).</summary>
    public TurnRequest ToolRequest(SessionRef? session = null) => Request(session, tools: SpawnContract.GrantedTools);

    /// <summary>
    /// The next process is a CLI that, once given the message, claims the run as a verified bridge would, writes
    /// <paramref name="script"/> with its init showing the bridge connected and the six tools, and after each line that
    /// calls a tool asks the hub about the call and waits for the answer before it goes on (as the CLI does, V2b-2).
    /// </summary>
    /// <param name="claim">False for a run no verified bridge claims.</param>
    /// <param name="ask">False for a CLI that runs calls without asking.</param>
    /// <param name="asBridged">False to keep the script's init as recorded.</param>
    /// <param name="exitCode">When set, the process exits with it once the script is written (a CLI killed part-way).</param>
    public FakeChildProcess EnqueueBridged(IEnumerable<string> script, bool claim = true, bool ask = true, bool asBridged = true, int? exitCode = null)
    {
        List<string> lines = [.. script.Select(line => asBridged ? WithBridge(line) : line)];
        FakeChildProcess process = new();
        Launcher.EnqueueProcess(process);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.WhenAny(process.FirstInput, process.WaitForExitAsync(CancellationToken.None));
                if (!process.FirstInput.IsCompleted)
                {
                    return;
                }

                FakeBridgeRun run = Hub.Runs[^1];
                if (claim)
                {
                    run.Claim();
                }

                foreach (string line in lines)
                {
                    process.Emit(line);
                    if (!ask)
                    {
                        continue;
                    }

                    foreach ((string tool, string arguments, string? meta) in BridgeCalls(line))
                    {
                        BridgeReply reply = await run.CallAsync(tool, arguments, meta, CancellationToken.None);
                        lock (Replies)
                        {
                            Replies.Add(reply);
                        }
                    }
                }

                if (exitCode is int code)
                {
                    process.Exit(code);
                }
            }
            catch (Exception failure)
            {
                PumpFailures.Add(failure);
            }
        });
        return process;
    }

    /// <summary>
    /// A recorded 2b line made into what the CLI writes under contract 9 (feature 0006, section 3.6; C-3 recorded the shape
    /// with CLI 2.1.334): the bridge's <c>run</c> where the CLI's own Bash was, in the init's list and in each tool use; and, from contract 13, its file check.
    /// </summary>
    public static string AsContract9(string line)
    {
        if (StreamLineParser.Parse(line) is not InitLine)
        {
            // The model's Bash call, made the bridge's run: the same input, as the CLI names the tool.
            return line.Replace("\"name\":\"Bash\"", "\"name\":\"" + SpawnContract.RunTool + "\"", StringComparison.Ordinal);
        }

        JsonObject init = JsonNode.Parse(line)!.AsObject();
        init["tools"] = new JsonArray([.. init["tools"]!.AsArray().Select(tool => (JsonNode)JsonValue.Create(tool!.GetValue<string>() == "Bash" ? SpawnContract.RunTool : tool.GetValue<string>())!), JsonValue.Create(SpawnContract.CheckTool)!]);
        return init.ToJsonString();
    }

    /// <summary>A recorded 2a init made into what the CLI writes with tools: the bridge connected, the five file tools and the bridge's run.</summary>
    public static string WithBridge(string line)
    {
        if (StreamLineParser.Parse(line) is not InitLine)
        {
            return line;
        }

        JsonObject init = JsonNode.Parse(line)!.AsObject();
        init["mcp_servers"] = new JsonArray(new JsonObject { ["name"] = "saffron-bridge", ["status"] = "connected", ["source"] = "dynamic" });
        init["tools"] = new JsonArray([.. SpawnContract.CliTools.Select(tool => (JsonNode)JsonValue.Create(tool)!)]);
        init["sandbox_enabled"] = true;
        return init.ToJsonString();
    }

    /// <summary>The permission-tool arguments for each call on an assistant line, as the CLI sends them (V2b-1).</summary>
    /// <summary>
    /// The bridge calls the CLI makes for an assistant line's tool uses: <c>run</c> for the bridge's command tool, with its
    /// input and the tool-use id in <c>_meta</c> (C-3); <c>approve</c> for every other tool.
    /// </summary>
    public static IEnumerable<(string Tool, string Arguments, string? Meta)> BridgeCalls(string line)
    {
        if (StreamLineParser.Parse(line) is not AssistantLine assistant)
        {
            yield break;
        }

        foreach (ToolUseBlock use in assistant.ToolUses)
        {
            // Half a surrogate pair stays in the CLI's own output, but the bridge is sent U+FFFD (issue #59; seen on 2.1.355).
            string input = use.InputJson.Replace("\\ud83d", "\\uFFFD", StringComparison.Ordinal);
            yield return use.Name == SpawnContract.RunTool
                ? ("run", input, $$"""{"claudecode/toolUseId":{{JsonSerializer.Serialize(use.Id)}}}""")
                : use.Name == SpawnContract.CheckTool ? ("check_saffron_file", input, $$"""{"claudecode/toolUseId":{{JsonSerializer.Serialize(use.Id)}}}""")
                : use.Name.StartsWith(SpawnContract.BridgeToolPrefix, StringComparison.Ordinal) ? (use.Name[SpawnContract.BridgeToolPrefix.Length..], input, $$"""{"claudecode/toolUseId":{{JsonSerializer.Serialize(use.Id)}}}""")
                : ("approve", $$"""{"tool_name":{{JsonSerializer.Serialize(use.Name)}},"input":{{input}},"tool_use_id":{{JsonSerializer.Serialize(use.Id)}}}""", null);
        }
    }

    public static IEnumerable<string> Calls(string line)
    {
        if (StreamLineParser.Parse(line) is not AssistantLine assistant)
        {
            yield break;
        }

        foreach (ToolUseBlock use in assistant.ToolUses)
        {
            yield return $$"""{"tool_name":{{JsonSerializer.Serialize(use.Name)}},"input":{{use.InputJson}},"tool_use_id":{{JsonSerializer.Serialize(use.Id)}}}""";
        }
    }

    /// <summary>Runs a turn to its end and returns every event.</summary>
    public async Task<List<ProviderEvent>> RunAsync(TurnRequest? request = null)
    {
        List<ProviderEvent> events = [];
        await foreach (ProviderEvent providerEvent in Provider.StreamAsync(request ?? Request(), Host, Xunit.TestContext.Current.CancellationToken))
        {
            events.Add(providerEvent);
        }

        return events;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
