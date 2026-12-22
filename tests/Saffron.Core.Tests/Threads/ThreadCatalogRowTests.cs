using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>
/// Feature 0029, review item 2: a title and a state change made on two flows each publish the thread's row after letting go of
/// the thread's lock, in either order. Whichever is published last must carry both, so the side panel never goes back to the
/// first-line title or to an old state.
/// </summary>
public sealed class ThreadCatalogRowTests
{
    private const string FirstLine = "please fix the redirect";
    private const string Named = "Fix the login redirect";

    private readonly ThreadCatalog _catalog = new();
    private readonly ThreadEntry _entry = new("t1", FirstLine, DateTimeOffset.UnixEpoch, new RunSlots(static () => 1)) { State = ThreadState.Working };

    public ThreadCatalogRowTests() => _catalog.AddAndSelect(_entry);

    [Fact]
    public void A_title_published_after_a_state_change_carries_the_new_state()
    {
        System.Threading.Channels.Channel<WorkspaceDeltaBatch> deltas = _catalog.Deltas.Add();

        // The title is set; before its row is published, the turn ends and publishes its own.
        _entry.Title = Named;
        _entry.State = ThreadState.Done;
        _catalog.RowChanged(_entry);
        _catalog.TitleChanged(_entry);

        LastRow(deltas).ShouldBe(new ThreadRow(new ThreadId("t1"), Named, ThreadState.Done, ThreadStateReason.None));
    }

    [Fact]
    public void A_state_change_published_after_a_title_carries_the_title()
    {
        System.Threading.Channels.Channel<WorkspaceDeltaBatch> deltas = _catalog.Deltas.Add();

        // The turn ends; before its row is published, the title is set and published.
        _entry.State = ThreadState.Done;
        _entry.Title = Named;
        _catalog.TitleChanged(_entry);
        _catalog.RowChanged(_entry);

        LastRow(deltas).ShouldBe(new ThreadRow(new ThreadId("t1"), Named, ThreadState.Done, ThreadStateReason.None));
    }

    private static ThreadRow LastRow(System.Threading.Channels.Channel<WorkspaceDeltaBatch> deltas)
    {
        ThreadRow? last = null;
        while (deltas.Reader.TryRead(out WorkspaceDeltaBatch? batch))
        {
            last = batch.Deltas.OfType<ThreadRowChanged>().LastOrDefault()?.Row ?? last;
        }

        return last.ShouldNotBeNull();
    }
}
