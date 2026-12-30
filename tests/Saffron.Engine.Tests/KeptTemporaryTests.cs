using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;
using FakeTemporary = Saffron.Engine.Testing.FakeCommandSandbox.FakeTemporary;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0055, AC-12 to AC-17 and AC-19: which commands are given the <c>/tmp</c> a thread's agents share, what the agents are told of it, and when it goes. What the
/// sandbox makes of it is tested in <c>Saffron.Sandbox.Tests</c>.
/// </summary>
public sealed class KeptTemporaryTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly CheckerWorld _world = new();

    public KeptTemporaryTests()
    {
        Fixture.CommandSandbox.KeepsTemporary = true;
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private List<SandboxPolicy> Commands() =>
        [.. Fixture.CommandSandbox.Started.Where(policy => !policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal))];

    private FakeTemporary Given() => Commands()[^1].Temporary.ShouldBeOfType<FakeTemporary>();

    /// <summary>One for the agents of every step and round; none for the run step between them, nor for a self-test.</summary>
    [Fact]
    public async Task A_workflows_agents_share_one_in_every_step_and_round_and_its_run_steps_have_none()
    {
        string root = Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        WorkflowFiles.Agent(root, "reviewer", "  verdict: { type: one_of, values: [pass, block] }\n", tools: "[Read, Bash]");
        WorkflowFiles.Write(
            Path.Combine(root, "workflows", "flow.yml"),
            "name: Rounds\nsteps:\n  - loop:\n      until: reviewer.verdict == \"pass\"\n      max_rounds: 3\n      steps:\n        - agent: developer\n        - id: check\n          run: \"echo step\"\n        - agent: reviewer\n");
        await Fixture.StartAsync();
        foreach (string reply in (string[])[Built, """{"verdict":"block"}""", Built, """{"verdict":"pass"}"""])
        {
            Fixture.Provider.Enqueue(Running(reply));
        }

        ThreadId thread = (await Fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Do it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = Fixture.Observe(thread);
        await AllowAllAsync(thread, view);

        ThreadTemporary?[] given = [.. Commands().Select(policy => policy.Temporary)];
        given.Select(each => each is null).ShouldBe([false, true, false, false, true, false]);
        Fixture.CommandSandbox.SelfTests.ShouldBeGreaterThan(0);
        given.OfType<FakeTemporary>().Distinct().ShouldHaveSingleItem().Folder.ShouldBe(Fixture.Paths.TemporaryDirectory(thread.Value));
        List<SandboxPolicy> selfTests = [.. Fixture.CommandSandbox.Started.Where(policy => policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal))];
        selfTests.Count.ShouldBe(Fixture.CommandSandbox.SelfTests);
        selfTests.ShouldAllBe(selfTest => selfTest.Temporary == null);
    }

    [Fact]
    public async Task A_later_turn_has_the_same_one_and_another_thread_and_a_later_run_of_the_app_have_others()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        await _world.RunAsync("echo one");
        FakeTemporary first = Given();
        await _world.EndAsync();

        TaskCompletionSource<CommandReply> again = Command("echo two");
        (await Fixture.Engine.Threads.SendAsync(_world.Thread, "Again", Token)).ShouldBe(SendBlock.None);
        await again.Task.WaitAsync(Patience.Limit, Token);
        Given().ShouldBeSameAs(first);
        await _world.View.WaitForStateAsync(ThreadState.Done);

        TaskCompletionSource<CommandReply> elsewhere = Command("echo three");
        ThreadId second = await Fixture.StartThreadAsync("Another");
        await using (ThreadView view = Fixture.Observe(second))
        {
            await AllowAllAsync(second, view);
        }

        await elsewhere.Task.WaitAsync(Patience.Limit, Token);
        Given().Folder.ShouldBe(Fixture.Paths.TemporaryDirectory(second.Value));

        await _world.NextTurnAfterARestartAsync("And again");
        await _world.TurnOnAsync();
        await _world.RunAsync("echo four");
        Given().ShouldNotBeSameAs(first);
        await _world.EndAsync();
    }

    [Fact]
    public async Task A_run_with_the_network_has_an_empty_one_and_its_agent_is_told()
    {
        _world.Answers(CheckerWorld.Said("ask_user"));
        await _world.StartAsync();
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo fetched", network: true);
        await _world.AnswerAsync(card, ApprovalAnswer.AllowWithNetwork);

        (await reply).Text.ShouldBe(TemporaryNotes.For(TemporaryNote.Network) + "\nfetched");
        (Commands()[^1].Network, Commands()[^1].Temporary).ShouldBe((true, null));
        await _world.EndAsync();
    }

    /// <summary>One the checker let reach the hosts it names could send what is there to them.</summary>
    [Fact]
    public async Task A_run_let_reach_the_hosts_it_names_has_an_empty_one()
    {
        _world.Answers(CheckerWorld.Said("allow", "The user asked for this page."));
        await _world.StartAsync();

        // No test reaches out: the run stops as it would start.
        Fixture.CommandSandbox.OnStart = policy =>
        {
            if (policy.NamedHosts.Count > 0 && policy.WorkingDirectory.Contains(_world.Thread.Value, StringComparison.Ordinal))
            {
                throw new SandboxStartException(SandboxReasons.StartFailed);
            }
        };
        await _world.RunAsync("curl -q -o page.html https://docs.example.com/page", network: true);

        (Commands()[^1].NamedHosts.Count, Commands()[^1].Temporary).ShouldBe((1, null));
        Fixture.CommandSandbox.OnStart = null;
        await _world.EndAsync();
    }

    [Fact]
    public async Task The_result_of_the_command_after_which_it_was_replaced_says_so_once()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        await _world.RunAsync("echo one");
        Given().ReplaceNext = TemporaryNote.ReplacedTooMuch;

        (await _world.RunAsync("echo two")).Text.ShouldBe(TemporaryNotes.For(TemporaryNote.ReplacedTooMuch) + "\ntwo");
        (await _world.RunAsync("echo three")).Text.ShouldBe("three");
        await _world.EndAsync();
    }

    [Theory]
    [InlineData(TemporaryNote.InTheWay)]
    [InlineData(TemporaryNote.NotMade)]
    public async Task A_command_that_had_an_empty_one_all_the_same_is_told_each_time(TemporaryNote why)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        await _world.RunAsync("echo one");
        Given().HasNone = why;

        (await _world.RunAsync("echo two")).Text.ShouldBe(TemporaryNotes.For(why) + "\ntwo");
        (await _world.RunAsync("echo three")).Text.ShouldBe(TemporaryNotes.For(why) + "\nthree");
        await _world.EndAsync();
    }

    /// <summary>Nobody reads the result of a stopped command: the thread's next agent is told.</summary>
    [Fact]
    public async Task One_replaced_after_a_stopped_command_is_told_with_the_next_result()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        await _world.RunAsync("echo one");
        FakeTemporary shared = Given();
        shared.ReplaceNext = TemporaryNote.ReplacedNotEnded;
        TaskCompletionSource<Task<int>> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.CommandSandbox.NextProgram = started;
        Task<CommandReply> stopped = _world.RunAsync("exec sleep infinity");
        await started.Task.WaitAsync(Patience.Limit, Token);
        await Fixture.Engine.Threads.PauseAsync(_world.Thread, Token);
        await Should.ThrowAsync<OperationCanceledException>(() => stopped);
        await _world.View.WaitForStateAsync(ThreadState.Stopped);

        TaskCompletionSource<CommandReply> next = Command("echo next");
        (await Fixture.Engine.Threads.SendAsync(_world.Thread, "Go on", Token)).ShouldBe(SendBlock.None);

        (await next.Task.WaitAsync(Patience.Limit, Token)).Text.ShouldBe(TemporaryNotes.For(TemporaryNote.ReplacedNotEnded) + "\nnext");
        shared.Commands.ShouldBe([true, true, true]);
        await _world.View.WaitForStateAsync(ThreadState.Done);
    }

    [Fact]
    public async Task One_whose_sandbox_failed_before_the_command_ran_is_told_that_nothing_ran()
    {
        FakeCommandSandbox sandbox = new() { KeepsTemporary = true };
        CommandRunner runner = new(sandbox, NullLogger.Instance);
        FakeTemporary kept = runner.NewTemporary("/data/tmp/t").ShouldBeOfType<FakeTemporary>();
        SandboxPolicy policy = new(Fixture.Root, [], [], new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }) { Temporary = kept };

        sandbox.FailNextStart = SandboxReasons.StartFailed;
        await runner.RunAsync(policy, "exit 0", Fixture.Root, Patience.Limit, null, Token);
        await runner.RunAsync(policy, "exit 3", Fixture.Root, Patience.Limit, null, Token);

        kept.Commands.ShouldBe([false, true]);
    }

    /// <summary>Infosec L-1: nothing that fails at a command's end leaves what it wrote there uncleaned.</summary>
    [Fact]
    public async Task It_is_told_of_the_end_even_when_what_is_told_before_it_fails()
    {
        CommandRunner runner = new(new FakeCommandSandbox(), NullLogger.Instance);
        FakeTemporary kept = new("/data/tmp/t");
        SandboxPolicy policy = new(Fixture.Root, [], [], new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }) { Temporary = kept, Repositories = new Failing() };

        await Should.ThrowAsync<InvalidOperationException>(() => runner.RunAsync(policy, "exit 0", Fixture.Root, Patience.Limit, null, Token));

        kept.Commands.ShouldBe([true]);
    }

    private sealed class Failing : ThreadRepositories
    {
        public override void Ended(bool byItself) => throw new InvalidOperationException("It failed.");
    }

    [Fact]
    public async Task What_is_left_from_before_is_swept_before_any_command_can_run()
    {
        await Fixture.StartAsync();

        Fixture.CommandSandbox.SweptTemporaries.ShouldBe([(Fixture.Paths.TemporaryRoot, 0)]);
    }

    /// <summary>It goes with the thread; one that cannot is recorded, and left to the sweep as Saffron next starts, which nothing waits for.</summary>
    [Fact]
    public async Task It_is_deleted_with_its_thread_and_left_to_the_sweep_at_the_next_start()
    {
        await Fixture.StartAsync();
        ThreadId thread = await Fixture.RunThreadAsync();
        string folder = Fixture.Paths.TemporaryDirectory(thread.Value);
        Fixture.CommandSandbox.DeletesTemporaries = false;

        await Fixture.Engine.Threads.DeleteAsync(thread, Token);
        const string Pending = "SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'";
        Fixture.CommandSandbox.DeletedTemporaries.ShouldBe([folder]);
        Fixture.Column(Pending).ShouldBe(["1"]);
        await Fixture.RestartAsync();

        Fixture.CommandSandbox.DeletedTemporaries.ShouldBe([folder]);
        Fixture.CommandSandbox.SweptTemporaries.Count.ShouldBe(2);
        Fixture.Column(Pending).ShouldBe(["0"]);
    }

    /// <summary>AC-19: a command can have written it, in this turn or an earlier step, and Saffron does not know.</summary>
    [Fact]
    public async Task The_checker_is_never_told_that_no_agent_wrote_a_file_in_tmp()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();

        await _world.RunAsync("echo 'echo hi' > /tmp/marker-7f3a.sh");
        await _world.RunAsync("sh /tmp/marker-7f3a.sh");

        Fixture.Provider.CheckRequests.Count.ShouldBe(2);
        Fixture.Provider.CheckRequests.ShouldAllBe(request => !request.Message.Contains("No agent wrote", StringComparison.Ordinal)
            && request.Message.Contains("Saffron doesn't know whether an agent wrote a file the command names.", StringComparison.Ordinal));
        await _world.EndAsync();
        _world.Log().ShouldNotContain("marker-7f3a");
    }

    private TaskCompletionSource<CommandReply> Command(string command)
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Provider.Enqueue(new FakeTurn().Session()
            .Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(FakeAsk.Command(Guid.NewGuid().ToString("N"), command).Request, timeout: null, cancellationToken)))
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted()));
        return reply;
    }

    /// <summary>A step's agent that runs a command, then returns <paramref name="reply"/>.</summary>
    private static FakeTurn Running(string reply) =>
        new FakeTurn().Session()
            .Host(async (host, cancellationToken) => await host.RunCommandAsync(FakeAsk.Command(Guid.NewGuid().ToString("N"), "echo agent").Request, timeout: null, cancellationToken))
            .Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(reply)).Emit(new TurnCompleted());

    private async Task AllowAllAsync(ThreadId thread, ThreadView view)
    {
        while (true)
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || (seen.Header?.State == ThreadState.Done && seen.Approval is null));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await Fixture.Engine.Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }
}
