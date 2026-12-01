using Saffron.Contracts.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// The step-0 surface of feature 0004 (section 8.1) on a Scratchpad thread, which has no worktree: the placement form
/// of StartAsync, the delete prompt and the delete with a removal choice behave as the forms slice 2b had.
/// </summary>
public sealed class PlacementAndDeletionPromptTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_scratchpad_placement_starts_a_scratchpad_thread()
    {
        await _fixture.StartAsync();

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", new Placement(WorkspaceKind.Scratchpad, null), Token);

        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        _fixture.Column("SELECT count(*) FROM thread WHERE project_id IS NULL").ShouldBe(["1"]);
    }

    [Fact]
    public async Task A_scratchpad_thread_has_no_worktree_to_offer_when_deleted()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        DeletionPrompt prompt = await _fixture.Engine.Threads.DescribeDeletionAsync(thread, Token);

        prompt.ShouldBe(new DeletionPrompt(HasWorktree: false, Branch: null, HasUncommittedChanges: false, CommitsAhead: 0, RepositoryReachable: true, BaseBranch: null));
    }

    [Theory]
    [InlineData(WorkspaceRemoval.Keep)]
    [InlineData(WorkspaceRemoval.Remove)]
    public async Task Deleting_a_scratchpad_thread_with_either_choice_deletes_it_and_its_folder(WorkspaceRemoval removal)
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        string scratch = _fixture.Paths.ScratchDirectory(thread.Value);

        await _fixture.Engine.Threads.DeleteAsync(thread, removal, Token);

        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        Directory.Exists(scratch).ShouldBeFalse();
    }
}
