using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// An engine whose turns end when the test says, and whose queue's passes the test can wait for (feature 0037): a real SQLite file,
/// the fake provider and git in memory. Nothing here waits on time.
/// </summary>
internal sealed class QueueWorld : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly List<(int Count, TaskCompletionSource Reached)> _waiters = [];
    private readonly Dictionary<string, TurnGate> _turns = new(StringComparer.Ordinal);
    private int _passes;
    private (int Passes, TaskCompletionSource Reached)? _quiet;

    public QueueWorld(TimeProvider? time = null)
    {
        Fixture = new EngineFixture(time) { WrapStore = store => Store = new InterceptingStore(store) };
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        Directory.CreateDirectory(Fixture.HomeDirectory);
        Fixture.Signals.QueuePassEnded = PassEnded;
        Fixture.Signals.QueueWakePassedOver = PassedOver;
    }

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public EngineFixture Fixture { get; }

    /// <summary>The engine's store, as the latest start made it.</summary>
    public InterceptingStore Store { get; private set; } = null!;

    public IThreadService Threads => Fixture.Engine.Threads;

    public string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public int Passes
    {
        get
        {
            lock (_gate)
            {
                return _passes;
            }
        }
    }

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();

    /// <summary>Starts the engine and waits for the pass every start makes.</summary>
    public async Task StartAsync()
    {
        int before = Passes;
        await Fixture.StartAsync();
        await PassAsync(before + 1);
    }

    /// <summary>Completes when the loop has ended its <paramref name="count"/>th pass.</summary>
    public Task PassAsync(int count)
    {
        lock (_gate)
        {
            if (_passes >= count)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((count, reached));
            return WithinAsync(reached.Task, $"the queue's pass {count}");
        }
    }

    /// <summary>
    /// Completes when, with <paramref name="passes"/> passes made, the loop next passes over a wake that came from the provider's
    /// settings: a loop that woke itself would go round instead, and never get there.
    /// </summary>
    public Task QuietAsync(int passes)
    {
        lock (_gate)
        {
            TaskCompletionSource quiet = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _quiet = (passes, quiet);
            return WithinAsync(quiet.Task, $"the queue's loop to be quiet after pass {passes}");
        }
    }

    /// <summary>Waits for <paramref name="reached"/> no longer than <see cref="Patience.Limit"/>, so a broken engine is red, never a hang.</summary>
    public static async Task WithinAsync(Task reached, string what)
    {
        TimeSpan limit = Patience.Limit;
        try
        {
            await reached.WaitAsync(limit, Token);
        }
        catch (TimeoutException)
        {
            throw Patience.RanOut(what, limit);
        }
    }

    /// <summary>The next turn the provider is given does not end until the returned gate is released.</summary>
    public TurnGate HoldNextTurn()
    {
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));
        return gate;
    }

    /// <summary>A thread that works until <see cref="EndAsync"/>: its turn has begun when this returns.</summary>
    public async Task<ThreadId> WorkingAsync(string text)
    {
        TurnGate gate = HoldNextTurn();
        ThreadId thread = await Fixture.StartThreadAsync(text);
        await WithinAsync(gate.Reached, "the turn of " + text);
        _turns[thread.Value] = gate;
        return thread;
    }

    /// <summary>A thread that waits: started with no slot free, and the pass its start woke is over, so the next pass is the test's own.</summary>
    public async Task<ThreadId> QueuedAsync(string text)
    {
        int before = Passes;
        ThreadId thread = await Fixture.StartThreadAsync(text);
        Stored(thread).ShouldBe("queued");
        await PassAsync(before + 1);
        return thread;
    }

    /// <summary>Lets the turn of a <see cref="WorkingAsync"/> thread complete, and waits for the thread to be done.</summary>
    public async Task EndAsync(ThreadId thread)
    {
        _turns[thread.Value].Release();
        await StateAsync(thread, ThreadState.Done);
    }

    public async Task StateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == state);
    }

    /// <summary>The state the store holds.</summary>
    public string Stored(ThreadId thread) => Fixture.Column($"SELECT state FROM thread WHERE id = '{thread.Value}'").Single();

    /// <summary>The thread's events as <c>kind</c>, or <c>state_changed from>to</c>, oldest first.</summary>
    public List<string> Events(ThreadId thread) => Fixture.Column(
        "SELECT kind || CASE kind WHEN 'state_changed' THEN ' ' || json_extract(payload_json, '$.from') || '>' || json_extract(payload_json, '$.to') ELSE '' END "
        + $"FROM event WHERE thread_id = '{thread.Value}' ORDER BY seq");

    public int StepsStarted(ThreadId thread) => int.Parse(
        Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}' AND kind = 'step_started'").Single(), CultureInfo.InvariantCulture);

    /// <summary>A repository opened as a project.</summary>
    public async Task<(string Id, string Folder)> ProjectAsync()
    {
        string folder = Path.Combine(Fixture.Root, "projects", "p" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string common = Path.Combine(folder, ".git");
        Fixture.Git.AddRepository(folder, new RepositoryFacts(folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false), new BaseBranch("develop", false)]);
        AddProjectResult added = await Fixture.Engine.Workspace.AddProjectAsync(folder, Token);
        return (added.ShouldBeOfType<ProjectAdded>().ProjectId, folder);
    }

    public async Task<ThreadId> StartAsync(ThreadSource source, string text, Placement placement, string? agent = null) =>
        (await (agent is null ? Threads.StartAsync(source, text, placement, Token) : Threads.StartAsync(source, text, placement, agent, Token))).ShouldBeOfType<ThreadStarted>().Id;

    /// <summary>
    /// Holds the first write that moves a thread to <paramref name="state"/>, before the store has it: <c>Reached</c> completes when the
    /// engine hands it over. Completing <c>Release</c> lets it through; faulting it refuses it.
    /// </summary>
    public (Task Reached, TaskCompletionSource Release) HoldWriteTo(ThreadState state)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Store.HoldWrite = command =>
        {
            if (!command.Ops.Any(op => op is UpdateThreadState moved && moved.State == state))
            {
                return null;
            }

            Store.HoldWrite = null;
            reached.SetResult();
            return release.Task;
        };
        return (WithinAsync(reached.Task, $"a write to {state}"), release);
    }

    private void PassedOver()
    {
        lock (_gate)
        {
            if (_quiet is { } quiet && _passes >= quiet.Passes)
            {
                quiet.Reached.TrySetResult();
            }
        }
    }

    private void PassEnded()
    {
        List<TaskCompletionSource> reached;
        lock (_gate)
        {
            _passes++;
            reached = [.. _waiters.Where(waiter => _passes >= waiter.Count).Select(waiter => waiter.Reached)];
            _waiters.RemoveAll(waiter => _passes >= waiter.Count);
        }

        foreach (TaskCompletionSource waiter in reached)
        {
            waiter.TrySetResult();
        }
    }
}
