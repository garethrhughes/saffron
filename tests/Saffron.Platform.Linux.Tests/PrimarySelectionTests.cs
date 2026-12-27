using Saffron.Platform.Linux.Tests.Notifications;
using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0048, AC-8. These write the display's primary selection, so they run only on a display of their own, never on the one somebody works at: under
/// scripts/fidelity/private-display.sh, which says so in the environment.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class PrimarySelectionTests
{
    public PrimarySelectionTests() => Assert.SkipUnless(IsPrivate && GtkLibrary.HasDisplay, "Not on a display of the tests' own.");

    private static bool IsPrivate => Environment.GetEnvironmentVariable("SAFFRON_PRIVATE_DISPLAY") == "1";

    private static Gdk.Clipboard Primary => Gdk.Display.GetDefault()!.GetPrimaryClipboard();

    [Fact]
    public void What_was_put_there_is_taken_away_again()
    {
        Gtk4PrimarySelection selection = new();

        selection.Take("words");
        Primary.GetContent().ShouldNotBeNull();
        selection.Clear();

        Primary.GetContent().ShouldBeNull();
    }

    /// <summary>GTK's own label writes it by itself as it is selected, and lets go when it is taken: the window has one selection.</summary>
    [Fact]
    public void Another_label_that_is_selected_is_told_of_and_lets_go_when_the_selection_is_taken()
    {
        Gtk4PrimarySelection selection = new();
        int told = 0;
        selection.TakenInWindow += () => told++;
        selection.Take("words");
        told.ShouldBe(0);
        Gtk.Label other = Gtk.Label.New("a card's text");
        other.SetSelectable(true);

        other.SelectRegion(0, 6);
        told.ShouldBe(1);
        other.GetSelectionBounds(out _, out _).ShouldBeTrue();
        selection.Clear();

        other.GetSelectionBounds(out _, out _).ShouldBeFalse();
        told.ShouldBe(1);
    }
}
