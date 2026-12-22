using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0037: the window has two lists that take the paging keys, a thread's transcript and All threads. The last one shown
/// answers, and when it is hidden the one shown before it answers again.
/// </summary>
public sealed class VirtualListKeyTargetTests
{
    [Fact]
    public void Hiding_the_list_shown_last_gives_the_keys_back_to_the_one_before_it()
    {
        VirtualList transcript = new() { TakesPagingKeys = true };
        VirtualList allThreads = new() { TakesPagingKeys = true, IsVisible = false };
        Window window = new(new ContentPage { Content = new Grid { Children = { transcript, allThreads } } });
        VirtualList.KeyTarget.ShouldBeSameAs(transcript);

        allThreads.IsVisible = true;
        VirtualList.KeyTarget.ShouldBeSameAs(allThreads);

        allThreads.IsVisible = false;
        VirtualList.KeyTarget.ShouldBeSameAs(transcript);

        window.Page = new ContentPage();
        VirtualList.KeyTarget.ShouldBeNull();
    }
}
