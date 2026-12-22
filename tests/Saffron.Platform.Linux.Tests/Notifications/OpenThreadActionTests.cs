using Saffron.Contracts.Threads;
using Saffron.Platform.Linux.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Notifications;

/// <summary>
/// Feature 0037, AC-15 (ADR 0077 point 14): <c>open-thread</c> can be activated by any program on the session bus. Whatever it is
/// given, it presents the window; only the shape of a thread's id goes any further. Activated here in the process, with no
/// bus and no window.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class OpenThreadActionTests
{
    private const string Id = "01a29c2dca937ab583fc17921c284204";

    private readonly List<ThreadId> _opened = [];
    private int _presented;

    static OpenThreadActionTests() => Gio.Module.Initialize();

    private void Activate(string target)
    {
        using Gio.SimpleAction action = OpenThreadAction.Create(() => _presented++, _opened.Add);
        action.Activate(GLib.Variant.NewString(target));
    }

    [Fact]
    public void Its_name_is_the_one_a_notification_activates()
    {
        using Gio.SimpleAction action = OpenThreadAction.Create(() => { }, _ => { });

        ("app." + action.GetName()).ShouldBe(GioNotifications.OpenThreadAction);
    }

    [Fact]
    public void A_threads_id_presents_the_window_then_opens_the_thread()
    {
        List<string> order = [];
        using Gio.SimpleAction action = OpenThreadAction.Create(() => order.Add("present"), thread => order.Add(thread.Value));

        action.Activate(GLib.Variant.NewString(Id));

        order.ShouldBe(["present", Id]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("thread-7")]
    [InlineData("01a29c2dca937ab583fc17921c28420")]
    [InlineData("01a29c2dca937ab583fc17921c2842040")]
    [InlineData("01A29C2DCA937AB583FC17921C284204")]
    [InlineData("01a29c2dca937ab583fc17921c28420g")]
    [InlineData("01a29c2dca937ab583fc17921c28420\n")]
    [InlineData("../../../../../../../etc/passwd.")]
    [InlineData("\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661\u0661")]
    public void Anything_that_is_not_a_threads_id_presents_the_window_and_opens_nothing(string target)
    {
        Activate(target);

        _presented.ShouldBe(1);
        _opened.ShouldBeEmpty();
    }

    [Fact]
    public void A_very_long_target_presents_the_window_and_opens_nothing()
    {
        Activate(string.Concat(Enumerable.Repeat(Id, 10_000)));

        _presented.ShouldBe(1);
        _opened.ShouldBeEmpty();
    }
}
