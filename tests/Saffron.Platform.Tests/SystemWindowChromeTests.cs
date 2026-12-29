using Saffron.Platform.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class SystemWindowChromeTests
{
    [Fact]
    public void Full_screen_leaves_no_room_for_the_systems_buttons_and_leaving_it_gives_the_room_back()
    {
        SystemWindowChrome chrome = new(leadingInset: 72);
        List<double> told = [];
        chrome.LeadingInsetChanged += (_, _) => told.Add(chrome.LeadingInset);

        chrome.SetFullScreen(true);
        chrome.SetFullScreen(true);
        chrome.SetFullScreen(false);

        told.ShouldBe([0, 72]);
    }
}
