using System.Buffers.Text;
using System.Text.Json;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Bridge;

/// <summary>Feature 0003, section 2.4 "Per run": a fresh capability per run, compared in constant time, zeroed when revoked.</summary>
public sealed class BridgeRunTests
{
    private static readonly RunId Run = new("run-1");

    private readonly FakeBridgeHub _hub = new();

    [Fact]
    public void A_run_carries_thirty_two_random_bytes_as_base64url()
    {
        using BridgeRun run = _hub.Open(Run, new EchoHandler());

        string capability = run.FormatCapability();

        Base64Url.DecodeFromChars(capability).Length.ShouldBe(BridgeRun.CapabilityBytes);
        capability.ShouldNotContain('=');
        capability.ShouldNotContain('+');
        capability.ShouldNotContain('/');
    }

    [Fact]
    public void Two_runs_never_share_a_capability()
    {
        using BridgeRun first = _hub.Open(Run, new EchoHandler());
        using BridgeRun second = _hub.Open(Run, new EchoHandler());

        second.FormatCapability().ShouldNotBe(first.FormatCapability());
    }

    [Fact]
    public void The_capability_matches_itself_and_not_another_runs()
    {
        using BridgeRun first = _hub.Open(Run, new EchoHandler());
        using BridgeRun second = _hub.Open(Run, new EchoHandler());

        first.CapabilityEquals(Base64Url.DecodeFromChars(first.FormatCapability())).ShouldBeTrue();
        first.CapabilityEquals(Base64Url.DecodeFromChars(second.FormatCapability())).ShouldBeFalse();
    }

    [Fact]
    public void A_revoked_run_matches_nothing_not_even_its_own_capability()
    {
        BridgeRun run = _hub.Open(Run, new EchoHandler());
        byte[] own = Base64Url.DecodeFromChars(run.FormatCapability());

        run.Dispose();

        run.CapabilityEquals(own).ShouldBeFalse();
        run.CapabilityEquals(new byte[BridgeRun.CapabilityBytes]).ShouldBeFalse();
    }

    [Fact]
    public void A_revoked_run_cannot_give_out_its_capability()
    {
        BridgeRun run = _hub.Open(Run, new EchoHandler());

        run.Dispose();

        Should.Throw<ObjectDisposedException>(run.FormatCapability);
        run.IsRevoked.ShouldBeTrue();
    }

    [Fact]
    public async Task A_forwarded_call_reaches_the_runs_handler_and_its_reply_comes_back()
    {
        using BridgeRun opened = _hub.Open(Run, new EchoHandler());
        FakeBridgeRun run = _hub.RunOf(Run);
        run.Claim();

        BridgeReply reply = await run.CallAsync("""{"tool_name":"Bash"}""", TestContext.Current.CancellationToken);

        reply.ShouldBe(BridgeReply.Answer("Bash"));
        opened.Claimed.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task Revoking_a_run_answers_a_waiting_call_with_an_error()
    {
        BlockingHandler handler = new();
        BridgeRun opened = _hub.Open(Run, handler);
        Task<BridgeReply> waiting = _hub.RunOf(Run).CallAsync("{}", TestContext.Current.CancellationToken);
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        opened.Dispose();

        (await waiting.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBe(BridgeReply.Error(FakeBridgeRun.RevokedCode));
    }

    [Fact]
    public void A_lost_bridge_is_seen_on_the_run()
    {
        using BridgeRun opened = _hub.Open(Run, new EchoHandler());

        _hub.RunOf(Run).LoseBridge();

        opened.Lost.IsCompletedSuccessfully.ShouldBeTrue();
    }

    private sealed class EchoHandler : IBridgeHandler
    {
        public ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken) =>
            ValueTask.FromResult(BridgeReply.Answer(arguments.GetProperty("tool_name").GetString()!));
    }

    private sealed class BlockingHandler : IBridgeHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            // Held until the call is cancelled: a wait that never ends by itself, not a pause.
            await new TaskCompletionSource().Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return BridgeReply.Answer("never");
        }
    }
}
