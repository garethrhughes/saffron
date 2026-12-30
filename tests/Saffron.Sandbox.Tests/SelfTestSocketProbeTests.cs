using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Issue #66, against the real bwrap: the socket a self-test makes for itself. A network self-test shares the host's network, so
/// its sockets are in the host's list, and one bound by a relative name refuses every other command while it is open (R-077).
/// Each self-test is held with its socket open by a pipe it reads, never by time.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class SelfTestSocketProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new(hideSharedFolders: false);
    private readonly string _other;

    public SelfTestSocketProbeTests()
    {
        _other = Directory.CreateDirectory(Path.Combine(_rig.Root, "other")).FullName;
    }

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A command of another thread, in a folder of its own.</summary>
    private Task<CommandResult> BesideAsync() =>
        _rig.Runner.RunAsync(
            _rig.Policy with { WorkingDirectory = _other, ReadOnlyInside = [], ReadOnlyAround = [] }, "echo ran", _other, TimeSpan.FromSeconds(60), live: null, Token);

    private string[] OwnSockets() => Directory.GetFiles(_rig.Work, ".saffron-self-test-*");

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task A_command_starts_while_a_network_self_test_has_its_own_socket_open(string tool)
    {
        await using HeldSelfTest held = await HeldSelfTest.StartAsync(_rig, tool, network: true);

        CommandResult beside = await BesideAsync();

        (beside.SandboxFailure, beside.Kept, OwnSockets().Length).ShouldBe((null, "ran\n", 0), beside.ForModel);
        (await held.LetGoAsync()).ShouldBeNull();
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task An_ordinary_self_test_still_proves_a_socket_in_the_working_folder(string tool)
    {
        await using HeldSelfTest held = await HeldSelfTest.StartAsync(_rig, tool, network: false);

        OwnSockets().ShouldHaveSingleItem();
        (await held.LetGoAsync()).ShouldBeNull();
        OwnSockets().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task A_self_test_passes_with_the_sockets_of_self_tests_that_were_stopped_still_in_its_folder(string tool)
    {
        // Every sandbox numbers its processes from 1, so a name made of the process id is the same in each self-test.
        for (int id = 1; id <= 300; id++)
        {
            await File.WriteAllTextAsync(Path.Combine(_rig.Work, $".saffron-self-test-{id}.sock"), string.Empty, Token);
        }

        await using HeldSelfTest held = await HeldSelfTest.StartAsync(_rig, tool, network: false);

        (await held.LetGoAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_network_runs_socket_with_a_relative_name_refuses_another_command_only_while_it_is_open()
    {
        // R-077 as before, whatever the socket is called: a command may give its own any name, Saffron's among them.
        await using FileStream go = HeldSelfTest.Pipe(Path.Combine(_rig.Work, "go"));
        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult> running = _rig.Runner.RunAsync(
            _rig.Policy with { Network = true },
            "python3 -c 'import socket\ns=socket.socket(socket.AF_UNIX); s.bind(\".saffron-self-test-0123456789abcdef.sock\"); s.listen(1)\nprint(\"listening\", flush=True); open(\"go\").readline()'",
            _rig.Work, TimeSpan.FromMinutes(2), _ => listening.TrySetResult(), Token);
        (await Task.WhenAny(listening.Task, running)).ShouldBe(listening.Task);

        CommandResult beside = await BesideAsync();
        go.WriteByte((byte)'\n');
        await go.FlushAsync(Token);
        CommandResult first = await running;
        CommandResult after = await BesideAsync();

        (beside.SandboxFailure, beside.HeldBy, beside.ForModel).ShouldBe((SandboxReasons.HostSocketUnsafe, "python3", SandboxMessages.For(SandboxReasons.HostSocketUnsafe)));
        beside.Detail!.Socket!.Name.ShouldBe(".saffron-self-test-0123456789abcdef.sock");
        (first.SandboxFailure, first.ExitCode).ShouldBe((null, 0), first.ForModel);
        (after.SandboxFailure, after.Kept).ShouldBe((null, "ran\n"), after.ForModel);
    }

    /// <summary>A self-test that says when its own socket listens, and then waits to be let go.</summary>
    private sealed class HeldSelfTest : IAsyncDisposable
    {
        private readonly FileStream _said;
        private readonly FileStream _go;
        private readonly Task<SandboxCheck> _check;

        private HeldSelfTest(FileStream said, FileStream go, Task<SandboxCheck> check)
        {
            _said = said;
            _go = go;
            _check = check;
        }

        public static async Task<HeldSelfTest> StartAsync(SandboxRig rig, string tool, bool network)
        {
            // Opened for reading and writing, so neither end waits for the other to open it.
            FileStream said = Pipe(Path.Combine(rig.Work, "said"));
            FileStream go = Pipe(Path.Combine(rig.Work, "go"));
            CommandRunner runner = new(new HoldingItsSocket(rig.Sandbox, tool, said.Name, go.Name), NullLogger.Instance);
            HeldSelfTest held = new(said, go, runner.CheckedAsync(() => (rig.Policy, [rig.Database]), network));

            Task<int> listening = Task.Run(said.ReadByte, Token);
            if (await Task.WhenAny(listening, held._check) != listening)
            {
                said.WriteByte((byte)'\n');
                await said.FlushAsync(Token);
                await listening;
                Assert.Fail("The self-test ended before its socket listened: " + ((await held._check).Reason ?? "it passed") + ".");
            }

            return held;
        }

        /// <summary>Lets the self-test go on; its reason, null when it passed.</summary>
        public async Task<string?> LetGoAsync()
        {
            _go.WriteByte((byte)'\n');
            await _go.FlushAsync(Token);
            return (await _check).Reason;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_check.IsCompleted)
            {
                await LetGoAsync();
            }

            await _said.DisposeAsync();
            await _go.DisposeAsync();
        }

        public static FileStream Pipe(string path)
        {
            using Process mkfifo = Process.Start("mkfifo", [path]);
            mkfifo.WaitForExit();
            mkfifo.ExitCode.ShouldBe(0);
            return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize: 0);
        }
    }

    /// <summary>The real sandbox, its self-test's probe holding between its listen and its connect.</summary>
    private sealed class HoldingItsSocket(ICommandSandbox inner, string tool, string said, string go) : ICommandSandbox
    {
        public string SelfTestScript
        {
            get
            {
                (string listens, string waits) = tool == "python3"
                    ? ("s.listen(1)\n", $"open(\"{said}\", \"w\").write(\"x\")\nopen(\"{go}\").readline()\n")
                    : ("listen($s, 1) or die;\n", $"open(my $o, \">\", \"{said}\") or die; print $o \"x\"; close $o; open(my $w, \"<\", \"{go}\") or die; readline($w);\n");
                string script = inner.SelfTestScript;
                script.Split(listens).Length.ShouldBe(2);
                script = script.Replace(listens, listens + waits, StringComparison.Ordinal);
                return tool == "python3" ? script : script.Replace("command -v python3 >/dev/null", "false", StringComparison.Ordinal);
            }
        }

        public CommandPlatform Platform => inner.Platform;

        public string? Unavailable() => inner.Unavailable();

        public bool NetworkRunsScopeAbstractSockets => inner.NetworkRunsScopeAbstractSockets;

        public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) => inner.Start(policy, program, arguments, cancellationToken);

        public string? ReasonFor(string controlText) => inner.ReasonFor(controlText);

        public SelfTestListeners ListenForSelfTest(SandboxPolicy policy) => inner.ListenForSelfTest(policy);

        public ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around) => inner.CheckToolchain(folder, around);

        public IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy) => inner.SelfTestMasked(policy);

        public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders) => inner.NeverShownAround(homeDirectory, runtimeFolders);

        public IReadOnlyList<string> NotInsideAround(string homeDirectory) => inner.NotInsideAround(homeDirectory);
    }
}
