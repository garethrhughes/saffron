using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Saffron begins to quit as a turn's first write is handed to the store, so the call that made the turn stops it, not the quit's own
/// round of the threads. The turn ended because Saffron closed: it is never recorded as one the user stopped (ADR 0069, amendment 7).
/// </summary>
public sealed class QuitAsATurnBeginsTests : IAsyncDisposable
{
    private readonly QueueWorld _world = new();
    private readonly TaskCompletionSource _letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _quitting;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public async ValueTask DisposeAsync()
    {
        _letGo.TrySetResult();
        await _world.DisposeAsync();
    }

    [Fact]
    public async Task A_new_threads_first_turn()
    {
        await StartAsync();
        QuitAsATurnBegins();

        await Fixture.StartThreadAsync("The task");

        await EndedByTheQuitAsync();
    }

    [Fact]
    public async Task A_turn_a_message_begins()
    {
        await StartAsync();
        ThreadId thread = await _world.WorkingAsync("The task");
        await _world.EndAsync(thread);
        QuitAsATurnBegins();

        (await _world.Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);

        await EndedByTheQuitAsync();
    }

    [Fact]
    public async Task A_step_a_sign_off_begins()
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - agent: developer\n  - id: ok\n    gate: {}\n  - agent: developer\n    id: again\n");
        await StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Made it."}"""));
        ThreadId thread = await _world.StartAsync(new ScratchpadSource(), "The task", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");

        await AnswerAsync(thread, GateAnswers.Accept);

        await EndedByTheQuitAsync();
    }

    [Fact]
    public async Task A_turn_the_commands_card_held()
    {
        await StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null));

        await AnswerAsync(thread, GateAnswers.NotNow);

        await EndedByTheQuitAsync();
    }

    /// <summary>
    /// The queue's loop is held at the end of the pass every start makes. The quit waits for the loop before it looks for turns to stop,
    /// so until <see cref="EndedByTheQuitAsync"/> lets go it has only marked the engine stopped.
    /// </summary>
    private async Task StartAsync()
    {
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.QueuePassEnded = () =>
        {
            held.TrySetResult();
            Patience.Block(_letGo.Task, "the queue's loop was let go", CancellationToken.None);
        };
        await Fixture.StartAsync();
        await QueueWorld.WithinAsync(held.Task, "the queue's first pass");
    }

    private void QuitAsATurnBegins() => _world.Store.BeforeWrite = command =>
    {
        if (_quitting is null && command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepStarted))
        {
            _quitting = Fixture.Engine.StopAsync(CancellationToken.None);
        }
    };

    private async Task AnswerAsync(ThreadId thread, string answer)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        QuitAsATurnBegins();
        (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
    }

    private async Task EndedByTheQuitAsync()
    {
        Task quitting = _quitting.ShouldNotBeNull();
        quitting.IsCompleted.ShouldBeFalse();
        _letGo.SetResult();
        await QueueWorld.WithinAsync(quitting, "the quit");

        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ' ' || json_extract(payload_json, '$.session_began') || ' ' || ifnull(json_extract(payload_json, '$.stopped'), 'not by the user') FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1")
            .ShouldBe(["interrupted 0 not by the user"]);
    }
}
