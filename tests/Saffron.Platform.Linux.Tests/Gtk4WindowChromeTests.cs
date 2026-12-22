using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0037, AC-4: the head is told each time the window gains focus. GTK's own signal needs a display and is not tested here.</summary>
public sealed class Gtk4WindowChromeTests
{
    [Fact]
    public void Gaining_focus_is_told_once_each_time_and_losing_it_or_the_same_news_twice_is_not()
    {
        Gtk4WindowChrome chrome = new();
        List<bool> told = [];
        chrome.FocusGained = () => told.Add(chrome.HasFocus());

        chrome.OnActive(false);
        told.ShouldBeEmpty();
        chrome.OnActive(true);
        chrome.OnActive(true);
        told.ShouldBe([true]);
        chrome.OnActive(false);
        chrome.HasFocus().ShouldBeFalse();
        chrome.OnActive(true);

        told.ShouldBe([true, true]);
    }

    [Fact]
    public void With_nobody_to_tell_it_only_keeps_the_focus()
    {
        Gtk4WindowChrome chrome = new();

        chrome.OnActive(true);

        chrome.HasFocus().ShouldBeTrue();
    }
}
