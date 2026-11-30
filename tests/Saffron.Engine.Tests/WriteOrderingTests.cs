using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// What an observer is given must hold everything the engine has already announced, and a thread that the
/// store has must exist whole. Each test acts at the moment the engine hands a write to the store.
/// </summary>
public sealed class WriteOrderingTests : IAsyncDisposable
{
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(1);

    private readonly EngineFixture _fixture;
    private InterceptingStore _store = null!;

    public WriteOrderingTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>
    /// The engine has closed the message in memory and told its observers; the write of the message is on its
    /// way to the store. An observer that attaches now must not be given a snapshot without the message, with
    /// no later change to bring it.
    /// </summary>
    [Fact]
    public async Task An_observer_that_attaches_while_a_message_is_on_its_way_to_the_store_is_still_given_it()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("An answer"));
        TaskCompletionSource writeReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim observerHasItsSnapshot = new();
        _store.BeforeWrite = command =>
        {
            if (command.Ops.Any(op => op is CloseInFlight))
            {
                writeReached.TrySetResult();
                observerHasItsSnapshot.Wait(Hold);
            }
        };
        ThreadId thread = await _fixture.StartThreadAsync();
        await writeReached.Task;

        await using ThreadView view = _fixture.Observe(thread);
        Task snapshot = view.WaitForAsync(seen => seen.Header is not null).ContinueWith(_ => observerHasItsSnapshot.Set(), TaskScheduler.Default);
        await view.WaitForStateAsync(ThreadState.Done);
        await snapshot;

        AgentMessageItem answer = view.Items.OfType<AgentMessageItem>().ShouldHaveSingleItem();
        view.TextOf(answer.Seq).ShouldBe("An answer");
        answer.IsStreaming.ShouldBeFalse();
    }

    [Fact]
    public async Task An_event_log_that_is_opened_while_an_event_is_on_its_way_to_the_store_still_lists_it()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("An answer"));
        TaskCompletionSource writeReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim observerHasItsRows = new();
        _store.BeforeWrite = command =>
        {
            if (command.Ops.Any(op => op is CloseInFlight))
            {
                writeReached.TrySetResult();
                observerHasItsRows.Wait(Hold);
            }
        };
        ThreadId thread = await _fixture.StartThreadAsync();
        await writeReached.Task;

        List<long> listed = [];
        await foreach (EventLogBatch batch in _fixture.Engine.Threads.ObserveEventLogAsync(thread, 50, TestContext.Current.CancellationToken))
        {
            observerHasItsRows.Set();
            listed.AddRange(batch.Rows.Select(row => row.Seq));
            if (listed.Contains(7))
            {
                break;
            }
        }

        listed.ShouldBe([1, 2, 3, 4, 5, 6, 7]);
    }

    /// <summary>The caller gives up just as the thread's first write is handed over. The thread is either made whole or not at all: never a row with no folder.</summary>
    [Fact]
    public async Task A_start_that_is_cancelled_as_its_write_is_handed_over_still_makes_the_whole_thread()
    {
        await _fixture.StartAsync();
        using CancellationTokenSource givesUp = new();
        _store.BeforeWrite = command =>
        {
            if (command.Ops.Any(op => op is InsertThread))
            {
                givesUp.Cancel();
            }
        };

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", givesUp.Token);

        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        Directory.Exists(_fixture.Paths.ScratchDirectory(thread.Value)).ShouldBeTrue();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
    }

    /// <summary>A thread made under another provider's id keeps its files under that id, and deleting it removes them from there.</summary>
    [Fact]
    public async Task Deleting_a_thread_removes_the_folder_of_the_provider_it_was_made_with()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        await _fixture.Engine.StopAsync(TestContext.Current.CancellationToken);
        string made = _fixture.Paths.ProviderStateDirectory("fake", thread.Value);
        string moved = _fixture.Paths.ProviderStateDirectory("another", thread.Value);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(made, moved);
        _fixture.Execute("UPDATE thread SET provider_id = 'another'");
        await _fixture.StartAsync();
        File.Exists(Path.Combine(moved, FakeProvider.TranscriptFileName)).ShouldBeTrue();

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

        Directory.Exists(moved).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
    }
}
