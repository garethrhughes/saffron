using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Changes;

/// <summary>The Changes service the engine exposes until slice 2d's engine stream builds the real one (feature 0005, section 15, step 0).</summary>
public sealed class UnrecordedChangesServiceTests
{
    private static readonly ThreadId Thread = new("t1");

    private readonly UnrecordedChangesService _changes = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ChangesScope.ThisRound)]
    [InlineData(ChangesScope.WholeThread)]
    public async Task A_thread_has_nothing_recorded_in_either_scope(ChangesScope scope)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<ChangesBatch> batches = _changes.ObserveAsync(Thread, scope, stop.Token).GetAsyncEnumerator(stop.Token);

        (await batches.MoveNextAsync()).ShouldBeTrue();

        ChangesSnapshot snapshot = batches.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ChangesReset>().Snapshot;
        snapshot.Scope.ShouldBe(scope);
        snapshot.Empty.ShouldBe(ChangesEmpty.NothingRecorded);
        snapshot.Files.ShouldBeEmpty();
        snapshot.Recording.ShouldBe(RecordingState.Idle);
    }

    [Fact]
    public async Task The_list_ends_when_its_reader_cancels()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<ChangesBatch> batches = _changes.ObserveAsync(Thread, ChangesScope.ThisRound, stop.Token).GetAsyncEnumerator(stop.Token);
        (await batches.MoveNextAsync()).ShouldBeTrue();

        ValueTask<bool> next = batches.MoveNextAsync();
        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(async () => await next);
    }

    [Fact]
    public void No_file_can_be_opened()
    {
        Should.Throw<NotSupportedException>(() => _changes.ObserveFileAsync(Thread, ChangesScope.ThisRound, "a:b:0", Token));
    }
}
