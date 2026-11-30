using Saffron.Core.Providers;
using Saffron.Engine.Testing;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The adapter with a fake process, a clock moved by hand, a log that is kept, and a pinned CLI made of fake file
/// identities laid out as the owner's install is (V-1): a link in a <c>bin</c> folder to a versioned file in a
/// group-writable folder of the user's private group.
/// </summary>
public sealed class AdapterFixture : IDisposable
{
    public const string BinFolder = "/opt/saffron-fixture/bin";
    public const string VersionsFolder = "/opt/saffron-fixture/versions";

    /// <summary>Where the CLI is found on PATH: a link.</summary>
    public const string Found = BinFolder + "/claude";

    /// <summary>The link's final target, which is what is started.</summary>
    public const string Executable = VersionsFolder + "/2.1.332";

    public const string ThreadKey = "0193a6f0c0de7000a000000000000001";

    public static readonly byte[] ElfStart = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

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
        Options = new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/opt/saffron-fixture/bin:/usr/bin", ["HOME"] = "/home/someone", ["LANG"] = "en_AU.UTF-8" },
            ProbeStateDirectory = Path.Combine(Root, "provider", "claude", "probe"),
            PreflightDirectory = Path.Combine(Root, "provider", "preflight"),
            ManagedSettingsPaths = [Path.Combine(Root, "etc", "managed-settings.json"), Path.Combine(Root, "etc", "managed-settings.d")],
            TempRoots = [TempRoot],
            FindExecutable = (name, path) =>
            {
                PathSearches++;
                return ExecutableIsOnPath ? Found : null;
            },
            ReadLinkTarget = Files.ReadLink,
            ReadFirstBytes = path => FirstBytes.GetValueOrDefault(path, ElfStart),
        };
    }

    public string Root { get; }

    public string StateDirectory { get; }

    public string TempRoot { get; }

    public bool ExecutableIsOnPath { get; set; } = true;

    /// <summary>How many times the adapter looked on PATH.</summary>
    public int PathSearches { get; private set; }

    public ClaudeCodeOptions Options { get; set; }

    public FakeFileIdentityReader Files { get; } = new();

    /// <summary>A file's first bytes, where they are not an ELF header.</summary>
    public Dictionary<string, byte[]> FirstBytes { get; } = new(StringComparer.Ordinal);

    public FakeProcessLauncher Launcher { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public CapturingLogger<ClaudeCodeProvider> Log { get; } = new();

    public StubTurnHost Host { get; set; } = new();

    public ClaudeCodeProvider Provider => new(Options, Launcher, Files, Time, Log);

    /// <summary>The pin of the fixture's CLI as the files now are.</summary>
    public RuntimePin Pin(string version = "2.1.332")
    {
        Saffron.Core.Diagnostics.FileIdentity target = Files.Identities[Executable];
        return new RuntimePin(Found, Executable, target.Device, target.Inode, target.Size, target.ModifiedUnixMs, version, ResolvedAt: 1_796_000_000_000, target.ChangedUnixMs);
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

    /// <summary>A turn with the five file tools granted (slice 2a's Scratchpad policy).</summary>
    public TurnRequest ToolRequest(SessionRef? session = null) => Request(session, tools: SpawnContract.FileTools);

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
