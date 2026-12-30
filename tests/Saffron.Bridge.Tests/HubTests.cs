using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>
/// Feature 0003, section 2.4 and AC-7: the real hub on a real socket in a temporary 0700 folder. A connection is
/// refused, and nothing decided, for every check of the table; a claimed run forwards calls to its handler.
/// </summary>
[HostOnly(HostNeed.UnixSocket)]
public sealed class HubTests : IAsyncLifetime
{
    private static readonly StatxFileIdentityReader RealFiles = new();
    private static readonly uint User = RealFiles.CurrentUserId;
    private const int CliPid = 5000;
    private const int BridgePid = 5001;
    private const string ImagePath = "/opt/saffron/saffron-bridge";
    private const string Arguments = """{"tool_name":"Bash","input":{"command":"ls"},"tool_use_id":"toolu_1"}""";

    private static readonly byte[] Image = Encoding.UTF8.GetBytes("the bridge image");
    private static readonly RunId Run = new("run-1");

    private readonly TempFolder _folder = new();
    private readonly FakePeerCredentialReader _peers = new() { Peer = new PeerCredential(BridgePid, User, User) };
    private readonly FakeProcessInspector _processes = new();
    private readonly FakeOwnerReader _files;
    private readonly CapturingLogger<BridgeHub> _log = new();
    private readonly RecordingHandler _handler = new();
    private BridgeHub _hub = null!;

    public HubTests() => _files = new FakeOwnerReader(RealFiles, _folder.Path);

    public ValueTask InitializeAsync()
    {
        _processes.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), Image, [ImagePath, "/usr/lib/x86_64-linux-gnu/libc.so.6", "/usr/lib/x86_64-linux-gnu/ld-linux-x86-64.so.2"]);
        _files.Owners[ImagePath] = User;
        _hub = NewHub();
        _hub.Start().ShouldBeNull();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _hub.DisposeAsync();
        _folder.Dispose();
    }

    [Fact]
    public async Task A_verified_bridge_is_welcomed_and_claims_the_run()
    {
        using BridgeRun run = OpenRun();

        await using TestBridgeConnection bridge = await HelloAsync(run.FormatCapability());

        (await bridge.ReadAsync()).ShouldBeOfType<WelcomeFrame>().V.ShouldBe(FrameCodec.Version);
        await run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        (await _log.WaitForAsync(1051)).ShouldNotContain(run.FormatCapability());

        // Feature 0004, section 7.3: the verified peer's pid, for the canary's environment check.
        run.PeerPid.ShouldBe(BridgePid);
    }

    /// <summary>Feature 0039, AC-3: the run's own list goes to its bridge right after the welcome, and a call of any other name reaches no handler.</summary>
    [Fact]
    public async Task A_runs_bridge_gets_its_tools_and_no_other_name_reaches_the_handler()
    {
        const string Schema = """{"type":"object","properties":{"q":{}}}""";
        using BridgeRun run = _hub.Open(Run, _handler, [new OfferedTool("notes__find", "Finds", JsonElement.Parse(Schema))]);
        run.ExpectParent(CliPid);
        await using TestBridgeConnection bridge = await HelloAsync(run.FormatCapability());

        (await bridge.ReadAsync()).ShouldBeOfType<WelcomeFrame>();
        ToolDefinition listed = (await bridge.ReadAsync()).ShouldBeOfType<ToolsFrame>().Tools.ShouldHaveSingleItem();
        (listed.Name, listed.Description, listed.InputSchema.GetRawText()).ShouldBe(("notes__find", "Finds", Schema));

        // A number for each, as the bridge does: the hub lets go of a call only after its answer is written.
        foreach ((long number, string other) in ((long, string)[])[(1, "notes__Find"), (2, "notes__send"), (3, string.Empty)])
        {
            await bridge.WriteAsync(new CallFrame(number, JsonElement.Parse("{}"), other));
            (await bridge.ReadAsync()).ShouldBeOfType<AnswerFrame>().Error.ShouldBe(BridgeHub.UnknownToolCode);
        }

        _handler.Asked.ShouldBeEmpty();
        await bridge.WriteAsync(new CallFrame(4, JsonElement.Parse("{}"), "notes__find"));
        (await bridge.ReadAsync()).ShouldBeOfType<AnswerFrame>();
        _handler.Asked.ShouldBe(["notes__find"]);
        _log.All.ShouldNotContain("notes__");
    }

    /// <summary>Feature 0054, AC-3: the bridge's own text goes by what the run's agent may do.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_runs_bridge_is_told_whether_its_agent_may_change_files(bool changes)
    {
        _handler.ChangesFiles = changes;
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await HelloAsync(run.FormatCapability());

        (await bridge.ReadAsync()).ShouldBeOfType<WelcomeFrame>();
        (await bridge.ReadAsync()).ShouldBeOfType<ToolsFrame>().ChangesFiles.ShouldBe(changes);
    }

    /// <summary>Core offers no such schema; if one came, the bridge must not go on without the turn's tools.</summary>
    [Fact]
    public async Task A_run_whose_tools_cannot_be_written_is_lost()
    {
        using BridgeRun run = _hub.Open(Run, _handler, [new OfferedTool("notes__find", "Finds", JsonElement.Parse("""{"type":"object","title":"\ud83d"}"""))]);
        run.ExpectParent(CliPid);
        await using TestBridgeConnection bridge = await HelloAsync(run.FormatCapability());

        await run.Lost.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);

        _handler.Asked.ShouldBeEmpty();
    }

    [Fact]
    public void A_run_no_bridge_has_claimed_has_no_peer()
    {
        using BridgeRun run = OpenRun();

        run.PeerPid.ShouldBeNull();
    }

    [Fact]
    public async Task A_claimed_runs_call_reaches_its_handler_and_the_answer_comes_back()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);

        await bridge.WriteAsync(new CallFrame(7, JsonElement.Parse(Arguments), "approve"));
        AnswerFrame answer = (await bridge.ReadAsync()).ShouldBeOfType<AnswerFrame>();

        answer.Id.ShouldBe(7);
        answer.Text.ShouldBe("""{"behavior":"allow"}""");
        _handler.Calls.ShouldBe([Arguments]);
    }

    [Fact]
    public async Task Calls_on_one_connection_are_handled_concurrently()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);
        _handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await bridge.WriteAsync(new CallFrame(1, JsonElement.Parse(Arguments), "approve"));
        await bridge.WriteAsync(new CallFrame(2, JsonElement.Parse(Arguments), "approve"));
        await _handler.CallsReachedAsync(2);
        _handler.Gate.SetResult();

        long[] ids = [((AnswerFrame)(await bridge.ReadAsync())!).Id, ((AnswerFrame)(await bridge.ReadAsync())!).Id];
        ids.Order().ShouldBe([1L, 2L]);
    }

    [Fact]
    public async Task A_cancel_cancels_the_handlers_call()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);
        _handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await bridge.WriteAsync(new CallFrame(3, JsonElement.Parse(Arguments), "approve"));
        await _handler.CallsReachedAsync(1);
        await bridge.WriteAsync(new CancelFrame(3));

        await _handler.Cancelled.Task.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Another_users_connection_is_refused_and_nothing_is_decided()
    {
        using BridgeRun run = OpenRun();
        _peers.Peer = new PeerCredential(BridgePid, User + 1, User + 1);

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_user");
    }

    [Fact]
    public async Task A_peer_whose_credentials_cannot_be_read_is_refused()
    {
        using BridgeRun run = OpenRun();
        _peers.Peer = null;

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_user");
    }

    [Fact]
    public async Task A_connection_that_never_says_hello_is_closed()
    {
        await _hub.DisposeAsync();
        _hub = NewHub(helloTimeout: TimeSpan.FromMilliseconds(200));
        _hub.Start().ShouldBeNull();
        using BridgeRun run = OpenRun();

        await using TestBridgeConnection bridge = await TestBridgeConnection.ConnectAsync(_hub.Endpoint.SocketPath);

        (await bridge.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("hello_timeout");
    }

    [Fact]
    public async Task A_hello_over_one_kibibyte_is_refused_as_protocol()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await TestBridgeConnection.ConnectAsync(_hub.Endpoint.SocketPath);

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, FrameCodec.MaxHelloBytes + 1);
        await bridge.WriteRawAsync(header);

        (await bridge.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("protocol");
        run.Claimed.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_first_frame_that_is_not_hello_is_refused_as_protocol()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await TestBridgeConnection.ConnectAsync(_hub.Endpoint.SocketPath);

        await bridge.WriteAsync(new CallFrame(1, JsonElement.Parse(Arguments), "approve"));

        (await bridge.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("protocol");
        _handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_protocol_version_is_refused()
    {
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "protocol_version", version: 1);
    }

    [Fact]
    public async Task A_wrong_capability_is_refused()
    {
        using BridgeRun run = OpenRun();
        using BridgeRun other = _hub.Open(new RunId("run-2"), new RecordingHandler());
        string wrong = other.FormatCapability();
        other.Dispose();

        await ShouldBeRefusedAsync(run, wrong, "capability");
    }

    [Fact]
    public async Task A_capability_that_is_not_base64url_is_refused()
    {
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, "not base64 at all!", "capability");
    }

    [Fact]
    public async Task A_revoked_runs_capability_is_refused()
    {
        BridgeRun run = OpenRun();
        string capability = run.FormatCapability();
        run.Dispose();

        await ShouldBeRefusedAsync(run, capability, "capability");
    }

    [Fact]
    public async Task A_second_hello_for_a_claimed_run_is_refused_and_the_run_is_lost()
    {
        using BridgeRun run = OpenRun();
        string capability = run.FormatCapability();
        await using TestBridgeConnection first = await ClaimAsync(run);

        await using TestBridgeConnection second = await HelloAsync(capability);

        (await second.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("already_claimed");
        await run.Lost.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Review fixes C (reviewer 6, infosec F4): a command that read the spent capability and connects is not the runtime's
    /// bridge (its parent is not the runtime), so it is refused by check 6 and cannot end the run.
    /// </summary>
    [Fact]
    public async Task A_second_hello_from_a_peer_that_is_not_the_runtimes_child_is_refused_and_the_run_is_not_lost()
    {
        using BridgeRun run = OpenRun();
        string capability = run.FormatCapability();
        await using TestBridgeConnection first = await ClaimAsync(run);
        const int CommandPid = 5002;
        _processes.Add(new ProcessFacts(CommandPid, CommandPid - 100, CommandPid, CommandPid, User, 200), Image, [ImagePath]);
        _peers.Peer = new PeerCredential(CommandPid, User, User);

        await using TestBridgeConnection second = await HelloAsync(capability);

        (await second.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("peer_parent");
        run.Lost.IsCompleted.ShouldBeFalse();
    }

    /// <summary>Review fixes C: a peer that is the runtime's child but not the bridge's image cannot end the run either.</summary>
    [Fact]
    public async Task A_second_hello_from_a_child_whose_image_is_not_the_bridge_is_refused_and_the_run_is_not_lost()
    {
        using BridgeRun run = OpenRun();
        string capability = run.FormatCapability();
        await using TestBridgeConnection first = await ClaimAsync(run);
        const int OtherChild = 5003;
        _processes.Add(new ProcessFacts(OtherChild, CliPid, CliPid, CliPid, User, 300), Encoding.UTF8.GetBytes("another image"), [ImagePath]);
        _peers.Peer = new PeerCredential(OtherChild, User, User);

        await using TestBridgeConnection second = await HelloAsync(capability);

        (await second.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("peer_image");
        run.Lost.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_peer_whose_parent_is_not_the_runs_runtime_is_refused()
    {
        using BridgeRun run = OpenRun(expectParent: CliPid + 1);

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_parent");
    }

    [Fact]
    public async Task A_peer_is_refused_until_the_runtimes_pid_is_known()
    {
        using BridgeRun run = _hub.Open(Run, _handler);

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_parent");
    }

    [Fact]
    public async Task A_peer_whose_running_image_differs_is_refused()
    {
        _processes.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), Encoding.UTF8.GetBytes("another image"), [ImagePath]);
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_image");
    }

    [Fact]
    public async Task A_peer_whose_image_cannot_be_opened_is_refused()
    {
        FakeProcessInspector without = new();
        without.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), image: null, [ImagePath]);
        await _hub.DisposeAsync();
        _hub = NewHub(processes: without);
        _hub.Start().ShouldBeNull();
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_image");
    }

    [Fact]
    public async Task A_peer_that_maps_a_library_the_user_owns_is_refused()
    {
        _processes.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), Image, [ImagePath, "/home/someone/preload.so", "/usr/lib/libc.so.6"]);
        _files.Owners["/home/someone/preload.so"] = User;
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_image");
    }

    [Fact]
    public async Task A_peer_whose_mapped_files_cannot_be_read_is_refused()
    {
        FakeProcessInspector unreadable = new();
        unreadable.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), Image, mappedFiles: null);
        await _hub.DisposeAsync();
        _hub = NewHub(processes: unreadable);
        _hub.Start().ShouldBeNull();
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_image");
    }

    [Fact]
    public async Task A_mapped_link_is_refused_even_when_root_owns_it()
    {
        _processes.Add(new ProcessFacts(BridgePid, CliPid, CliPid, CliPid, User, 100), Image, [ImagePath, "/usr/lib/link.so"]);
        _files.Identities["/usr/lib/link.so"] = new FileIdentity(IsLink: true, false, false, 0, 0, 0b111_111_111, 1, 2, 10, 0);
        using BridgeRun run = OpenRun();

        await ShouldBeRefusedAsync(run, run.FormatCapability(), "peer_image");
    }

    [Fact]
    public async Task Revoking_a_run_answers_its_waiting_call_with_an_error_and_closes_the_connection()
    {
        BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);
        _handler.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await bridge.WriteAsync(new CallFrame(4, JsonElement.Parse(Arguments), "approve"));
        await _handler.CallsReachedAsync(1);

        run.Dispose();

        AnswerFrame answer = (await bridge.ReadAsync()).ShouldBeOfType<AnswerFrame>();
        answer.Id.ShouldBe(4);
        answer.Error.ShouldBe(BridgeHub.RevokedCode);
        (await bridge.ReadAsync()).ShouldBeNull();
        run.Lost.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Revoking_an_unclaimed_run_ends_its_wait_for_a_claim()
    {
        BridgeRun run = OpenRun();

        run.Dispose();

        await Should.ThrowAsync<OperationCanceledException>(() => run.Claimed.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_bridge_that_disconnects_after_its_claim_raises_lost()
    {
        using BridgeRun run = OpenRun();
        TestBridgeConnection bridge = await ClaimAsync(run);

        await bridge.DisposeAsync();

        await run.Lost.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        (await _log.WaitForAsync(1053)).ShouldContain("Calls=0");
    }

    /// <summary>Issue #59: an answer too large to send is answered as an error; the runtime would otherwise wait for one that never comes.</summary>
    [Fact]
    public async Task An_answer_too_large_to_send_is_answered_as_an_error()
    {
        _handler.Reply = new string('x', FrameCodec.MaxFrameBytes);
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);

        await bridge.WriteAsync(new CallFrame(1, JsonElement.Parse(Arguments), "approve"));

        (await bridge.ReadAsync()).ShouldBe(new AnswerFrame(1, null, BridgeHub.HandlerFailedCode));
    }

    [Fact]
    public async Task An_oversized_frame_after_the_claim_closes_the_connection_and_raises_lost()
    {
        using BridgeRun run = OpenRun();
        await using TestBridgeConnection bridge = await ClaimAsync(run);

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, FrameCodec.MaxFrameBytes + 1);
        await bridge.WriteRawAsync(header);

        (await bridge.ReadAsync()).ShouldBeNull();
        await run.Lost.WaitAsync(McpSession.Patience, TestContext.Current.CancellationToken);
        (await _log.WaitForAsync(1052)).ShouldContain("frame_too_large");
        _handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_socket_is_only_the_users_and_its_folder_is_0700()
    {
        File.GetUnixFileMode(_hub.Endpoint.SocketPath).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.GetUnixFileMode(_hub.Endpoint.Directory).ShouldBe(PrivateFiles.DirectoryMode);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Nothing_the_hub_logs_carries_the_capability_or_the_socket_path()
    {
        using BridgeRun run = OpenRun();
        string capability = run.FormatCapability();
        await using (TestBridgeConnection first = await ClaimAsync(run))
        {
            await using TestBridgeConnection second = await HelloAsync(capability);
            await second.ReadAsync();
            await _log.WaitForAsync(1052);
        }

        await _log.WaitForAsync(1053);
        _log.All.ShouldNotContain(capability);
        _log.All.ShouldNotContain(_folder.Path);
    }

    private BridgeHub NewHub(TimeSpan? helloTimeout = null, IProcessInspector? processes = null) =>
        new(HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder), new BridgeOptions(ImagePath, Digest.Of(Image)), _peers, processes ?? _processes, _files, _log)
        {
            HelloTimeout = helloTimeout ?? TimeSpan.FromSeconds(5),
        };

    private BridgeRun OpenRun(int expectParent = CliPid)
    {
        BridgeRun run = _hub.Open(Run, _handler);
        run.ExpectParent(expectParent);
        return run;
    }

    private async Task<TestBridgeConnection> HelloAsync(string capability, int version = FrameCodec.Version)
    {
        TestBridgeConnection bridge = await TestBridgeConnection.ConnectAsync(_hub.Endpoint.SocketPath);
        try
        {
            await bridge.WriteAsync(new HelloFrame(version, capability));
        }
        catch (IOException)
        {
            // The peer checks (1 and 6, 7) can refuse before the hello is read: under load the hub has already closed the
            // connection when the hello is written (a flake seen in the full suite). The caller's read then sees the close.
        }

        return bridge;
    }

    private async Task<TestBridgeConnection> ClaimAsync(BridgeRun run)
    {
        TestBridgeConnection bridge = await HelloAsync(run.FormatCapability());
        (await bridge.ReadAsync()).ShouldBeOfType<WelcomeFrame>();
        (await bridge.ReadAsync()).ShouldBeOfType<ToolsFrame>();
        return bridge;
    }

    private async Task ShouldBeRefusedAsync(BridgeRun run, string capability, string code, int version = FrameCodec.Version)
    {
        await using TestBridgeConnection bridge = await HelloAsync(capability, version);

        (await bridge.ReadAsync()).ShouldBeNull();
        (await _log.WaitForAsync(1052)).ShouldContain("Code=" + code);
        run.Claimed.IsCompletedSuccessfully.ShouldBeFalse();
        _handler.Calls.ShouldBeEmpty();
    }
}
