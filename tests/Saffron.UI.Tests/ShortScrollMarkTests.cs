using Microsoft.Maui.Controls;
using Saffron.Testing;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0027, round 2 (infosec L-2): the GTK correction that finishes a clamped scroll is opt-in. Only a list that
/// follows its end and is marked for it (the transcript) is corrected; every other scroll view is left to the backend.
/// </summary>
public sealed class ShortScrollMarkTests
{
    [Fact]
    public void A_plain_scroll_view_is_not_corrected() =>
        VirtualList.FinishesShortScrolls(new ScrollView()).ShouldBeFalse();

    [Fact]
    public void A_list_that_is_not_marked_is_not_corrected() =>
        VirtualList.FinishesShortScrolls(new VirtualList()).ShouldBeFalse();

    /// <summary>The diff (feature 0050, AC-13) goes to a file in the same turn as its rows come. Only the first change of the extent after the request is used, so nothing later jumps.</summary>
    [Fact]
    public void A_marked_list_read_from_its_top_is_corrected() =>
        VirtualList.FinishesShortScrolls(new VirtualList { FinishesClampedScrolls = true, FollowsTail = false }).ShouldBeTrue();

    [Fact]
    public void The_marked_list_that_follows_its_end_is_corrected() =>
        VirtualList.FinishesShortScrolls(new VirtualList { FinishesClampedScrolls = true }).ShouldBeTrue();

    [Fact]
    public void The_transcript_is_marked()
    {
        string xaml = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.UI", "Threads", "ThreadView.xaml"));
        int start = xaml.IndexOf("list:transcript", StringComparison.Ordinal);
        int end = xaml.IndexOf("/>", start, StringComparison.Ordinal);

        xaml[start..end].ShouldContain("FinishesClampedScrolls=\"True\"");
    }
}
