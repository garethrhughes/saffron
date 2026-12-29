using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0047, round H (DQ-438; infosec's H-S1 to H-S6; ADR 0077 point 13 as amended): a thread that Saffron itself stopped, as its
/// next step could not start, notifies "Needs you" like any other that waits for the user; one the user stopped or paused never does.
/// The stop after a publish step is in <c>PublishTests</c>, a loop's end in <see cref="RoundsExhaustedTests"/>.
/// </summary>
public sealed class StoppedNotificationTests : IAsyncDisposable
{
    private const string Canary = "firstlinecanary7f3a";
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture;
    private readonly SemaphoreSlim _settled = new(0);
    private InterceptingStore? _store;

    public StoppedNotificationTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.NotificationSettled = () => _settled.Release();
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "architect", "  summary: { type: text }\n");
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), "name: Two steps\nsteps:\n  - agent: architect\n  - agent: developer\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "gated.yml"), "name: Signed off\nsteps:\n  - agent: architect\n  - id: ok\n    gate:\n      show: [architect.summary]\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RecordingNotifier Notifier => _fixture.Notifier;

    private IThreadService Threads => _fixture.Engine.Threads;

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        _settled.Dispose();
    }

    private async Task SettledAsync()
    {
        TimeSpan limit = Patience.Limit;
        if (!await _settled.WaitAsync(limit, Token))
        {
            throw Patience.RanOut("the engine settled a notification", limit);
        }
    }

    private async Task<ThreadId> StartFlowAsync(string workflow = "flow")
    {
        StartThreadResult result = await Threads.StartAsync(
            new ScratchpadSource(), Canary + " in the first line\nand more", new Placement(WorkspaceKind.Scratchpad, null), "workflow:" + workflow, Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>The first step completes, and the second can't start: the credential went while the first ran.</summary>
    private async Task<ThreadId> StoppedAtTheHandoffAsync()
    {
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(Built))
            .Host((_, _) => _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None))
            .Emit(new TurnCompleted()));
        ThreadId thread = await StartFlowAsync();
        await SettledAsync();
        return thread;
    }

    private string Stored(ThreadId thread) => _fixture.Column($"SELECT state || ':' || coalesce(state_reason, '') FROM thread WHERE id = '{thread.Value}'").Single();

    [Fact]
    public async Task A_thread_saffron_stopped_at_a_handoff_sends_needs_you_once_the_store_holds_it_and_never_its_first_line()
    {
        await _fixture.StartAsync();
        List<string> states = [];
        Notifier.BeforeSend = (thread, _) => states.Add(Stored(thread));

        ThreadId stopped = await StoppedAtTheHandoffAsync();

        SentNotification sent = Notifier.Sent.ShouldHaveSingleItem();
        (sent.Thread, sent.Kind, sent.Title).ShouldBe((stopped, NotificationKind.NeedsYou, null));
        states.ShouldBe(["stopped:"]);
        await _fixture.CloseAsync();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("opened")]
    [InlineData("again")]
    [InlineData("deleted")]
    [InlineData("stopped")]
    [InlineData("off")]
    [InlineData("closed")]
    public async Task It_goes_as_any_other_does(string how)
    {
        await _fixture.StartAsync();
        ThreadId thread = await StoppedAtTheHandoffAsync();
        Notifier.Showing.Count.ShouldBe(1);

        switch (how)
        {
            case "opened":
                await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
                break;
            case "again":
                _fixture.Secrets.Put(_fixture.Provider.CredentialKind.Key, EngineFixture.SeededToken);
                _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(new TurnGate()));
                (await Threads.SendAsync(thread, "Carry on", Token)).ShouldBe(SendBlock.None);
                break;
            case "deleted":
                await Threads.DeleteAsync(thread, Token);
                break;
            case "off":
                await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);
                break;
            case "closed":
                await _fixture.CloseAsync();
                break;
            default:
                // The thread is stopped already: nothing to stop, and what waits for the user still waits.
                await Threads.StopAsync(thread, Token);
                Notifier.Showing.Count.ShouldBe(1);
                return;
        }

        Notifier.Showing.ShouldBeEmpty();
        Notifier.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Turned_off_it_sends_none()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);

        ThreadId thread = await StoppedAtTheHandoffAsync();

        Stored(thread).ShouldBe("stopped:");
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_stop_the_store_refused_sends_none()
    {
        await _fixture.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Stopped);

        await StoppedAtTheHandoffAsync();

        Notifier.Sent.ShouldNotContain(sent => sent.Kind == NotificationKind.NeedsYou);
    }

    [Fact]
    public async Task Opening_saffron_sends_none_for_a_thread_stopped_in_an_earlier_run()
    {
        await _fixture.StartAsync();
        ThreadId thread = await StoppedAtTheHandoffAsync();

        await _fixture.RestartAsync();
        AllThreadsRow row = await AllThreadsRows.RowAsync(_fixture, thread, Token);

        (row.State, row.StoppedByUser).ShouldBe((ThreadState.Stopped, false));
        await _fixture.CloseAsync();
        Notifier.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Closing_saffron_between_two_steps_sends_none()
    {
        // The first step ends, whole, as the app closes: it hands off, and the second doesn't begin.
        await _fixture.StartAsync();
        TaskCompletionSource working = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(Built))
            .Host(async (_, stopping) =>
            {
                working.TrySetResult();
                TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await using (stopping.Register(() => stopped.TrySetResult()))
                {
                    await stopped.Task;
                }
            })
            .EmitEvenIfStopped(new TurnCompleted()));
        ThreadId thread = await StartFlowAsync();
        await working.Task.WaitAsync(Patience.Limit, Token);

        await _fixture.CloseAsync();

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'handoff'").ShouldBe(["1"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_started'").ShouldBe(["1"]);
        Stored(thread).ShouldBe("stopped:paused");
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_users_stop_at_a_gate_sends_none()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartFlowAsync("gated");
        await SettledAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await SettledAsync();

        Stored(thread).ShouldBe("stopped:");
        Notifier.Sent.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);
        Notifier.Showing.ShouldBeEmpty();
    }
}
