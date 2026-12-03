using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// R-056 (owner's answer, 2026-12-03, option b): where AppArmor keeps bwrap from making a user namespace, the user is told
/// once, with the cause and the fix; the agent's refusal stays as it is.
/// </summary>
public sealed class MachineNoticeTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>One turn whose one command is refused by the sandbox, run to its end.</summary>
    private async Task<CommandReply> RunOneRefusedCommandAsync()
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PermissionRequest request = FakeAsk.Command("c1", "ls").Request;
        FakeTurn turn = new FakeTurn().Session();
        turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Denied, "refused", OmittedBlocks: 0));
        turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        await using ThreadView view = _fixture.Observe(thread);
        CommandReply answered = await reply.Task.WaitAsync(Token);
        await view.WaitForStateAsync(ThreadState.Done);
        return answered;
    }

    private async Task<MachineNotice?> NoticeAsync()
    {
        await foreach (WorkspaceDeltaBatch batch in _fixture.Engine.Workspace.ObserveAsync(Token))
        {
            return batch.Deltas.OfType<WorkspaceReset>().Single().Snapshot.Notice;
        }

        throw new InvalidOperationException("The workspace sent nothing.");
    }

    [Fact]
    public async Task Namespaces_kept_off_by_apparmor_bring_the_notice_with_the_profile_this_build_ships()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.NamespacesOff;
        _fixture.AppArmorRestricts = true;
        await _fixture.StartAsync();

        await RunOneRefusedCommandAsync();

        (await NoticeAsync()).ShouldBe(new MachineNotice(MachineNoticeKind.UserNamespacesRestricted, EngineFixture.ProfileFile));
    }

    [Fact]
    public async Task The_agent_is_told_what_it_was_told_before()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.NamespacesOff;
        _fixture.AppArmorRestricts = true;
        await _fixture.StartAsync();

        CommandReply answered = await RunOneRefusedCommandAsync();

        answered.ShouldBe(new CommandReply(SandboxMessages.For(SandboxReasons.NamespacesOff), IsError: true, Allowed: false));
    }

    [Fact]
    public async Task Namespaces_off_for_another_reason_bring_no_notice_because_the_profile_would_not_help()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.NamespacesOff;
        _fixture.AppArmorRestricts = false;
        await _fixture.StartAsync();

        await RunOneRefusedCommandAsync();

        (await NoticeAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Another_sandbox_reason_brings_no_notice()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.BwrapMissing;
        _fixture.AppArmorRestricts = true;
        await _fixture.StartAsync();

        await RunOneRefusedCommandAsync();

        (await NoticeAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Once_dismissed_the_notice_is_gone_and_never_comes_back()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.NamespacesOff;
        _fixture.AppArmorRestricts = true;
        await _fixture.StartAsync();
        await RunOneRefusedCommandAsync();

        await _fixture.Engine.Workspace.DismissNoticeAsync(MachineNoticeKind.UserNamespacesRestricted, Token);
        (await NoticeAsync()).ShouldBeNull();
        await _fixture.RestartAsync();
        await RunOneRefusedCommandAsync();

        (await NoticeAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_notice_not_dismissed_is_shown_again_at_the_next_refusal_after_a_restart()
    {
        _fixture.CommandSandbox.Missing = SandboxReasons.NamespacesOff;
        _fixture.AppArmorRestricts = true;
        await _fixture.StartAsync();
        await RunOneRefusedCommandAsync();

        await _fixture.RestartAsync();
        (await NoticeAsync()).ShouldBeNull();
        await RunOneRefusedCommandAsync();

        (await NoticeAsync()).ShouldNotBeNull();
    }
}
