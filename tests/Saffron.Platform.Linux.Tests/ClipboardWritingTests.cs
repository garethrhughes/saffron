using System.Text;
using Saffron.Platform.Linux.Tests.Notifications;
using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0048: GTK 4.22 writes a string it is given to an X11 window through a filter, and waits for itself on the main thread for ever once the text is more than one request of
/// X's holds, some 256 KB: the app hung as another program read the clipboard. A text that is there as bytes goes by no filter. Only on a display of the tests' own.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class ClipboardWritingTests
{
    public ClipboardWritingTests() => Assert.SkipUnless(Environment.GetEnvironmentVariable("SAFFRON_PRIVATE_DISPLAY") == "1" && GtkLibrary.HasDisplay, "Not on a display of the tests' own.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_text_is_there_as_bytes_that_no_filter_goes_over(bool isPrimary)
    {
        Gdk.Clipboard clipboard = isPrimary ? Gdk.Display.GetDefault()!.GetPrimaryClipboard() : Gdk.Display.GetDefault()!.GetClipboard();
        if (isPrimary)
        {
            new Gtk4PrimarySelection().Take("words");
        }
        else
        {
            new Gtk4Clipboard().SetText("words");
        }

        Gdk.ContentFormats offered = clipboard.GetContent()!.RefFormats();

        offered.ContainMimeType("text/plain;charset=utf-8").ShouldBeTrue();
        offered.ContainMimeType("text/plain").ShouldBeTrue();

        // For a field of the app's own, that asks for a string.
        offered.ContainGtype(GObject.Type.String).ShouldBeTrue();
    }

    [Fact]
    public async Task All_of_a_large_text_can_be_read_back()
    {
        string text = new StringBuilder().Insert(0, "a line with \u00E9 and \u4E2D in it\n", 40_000).ToString();
        Gdk.Clipboard clipboard = Gdk.Display.GetDefault()!.GetClipboard();
        new Gtk4Clipboard().SetText(text);

        Task<string?> read = clipboard.ReadTextAsync();
        GLib.MainContext context = GLib.MainContext.Default();
        while (!read.IsCompleted)
        {
            context.Iteration(mayBlock: true);
        }

        (await read).ShouldBe(text);
    }
}
