using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Security over 8864107b, L-5: a call's place is another's once the library is done with it and its outcome is known, whichever is last.</summary>
public sealed class CallPlaceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_place_is_another_calls_once_both_have_let_it_go(bool libraryFirst)
    {
        using SemaphoreSlim places = new(1);
        CallPlace place = new(places);
        await place.TakeAsync(TestContext.Current.CancellationToken);

        Action[] letGo = libraryFirst ? [place.LibraryIsDone, place.OutcomeIsKnown] : [place.OutcomeIsKnown, place.LibraryIsDone];
        letGo[0]();
        places.CurrentCount.ShouldBe(0);
        letGo[1]();

        places.CurrentCount.ShouldBe(1);
    }

    /// <summary>A call given up while it waits had no place, so it gives none back.</summary>
    [Fact]
    public async Task A_call_that_never_had_a_place_gives_none_back()
    {
        using SemaphoreSlim places = new(0);
        using CancellationTokenSource stop = new();
        CallPlace place = new(places);
        Task waits = place.TakeAsync(stop.Token);

        await stop.CancelAsync();
        await waits.ShouldThrowAsync<OperationCanceledException>();
        place.OutcomeIsKnown();

        places.CurrentCount.ShouldBe(0);
    }
}
