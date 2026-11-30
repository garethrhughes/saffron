using Saffron.Core.Providers;
using Saffron.Engine.Testing;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>The adapter with a fake process, a clock moved by hand and a log that is kept.</summary>
public sealed class AdapterFixture : IDisposable
{
    public const string Executable = "/opt/tools/bin/claude";
    public const string ThreadKey = "0193a6f0c0de7000a000000000000001";

    public AdapterFixture()
    {
        Root = Directory.CreateTempSubdirectory("saffron-adapter-").FullName;
        StateDirectory = Path.Combine(Root, "provider", "claude", "threads", ThreadKey);
        TempRoot = Path.Combine(Root, "tmp");
        Directory.CreateDirectory(TempRoot);
        Options = new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/opt/tools/bin:/usr/bin", ["HOME"] = "/home/someone", ["LANG"] = "en_AU.UTF-8" },
            ProbeStateDirectory = Path.Combine(Root, "provider", "claude", "probe"),
            TempRoots = [TempRoot],
            FindExecutable = (name, path) => ExecutableIsOnPath ? Executable : null,
        };
    }

    public string Root { get; }

    public string StateDirectory { get; }

    public string TempRoot { get; }

    public bool ExecutableIsOnPath { get; set; } = true;

    public ClaudeCodeOptions Options { get; set; }

    public FakeProcessLauncher Launcher { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public CapturingLogger<ClaudeCodeProvider> Log { get; } = new();

    public StubTurnHost Host { get; set; } = new();

    public ClaudeCodeProvider Provider => new(Options, Launcher, Time, Log);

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
    };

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
