using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0047, DQ-343: what is selected in an editor has one ink, also where its text has a colour of its own; read from the pixels GTK would draw. GTK gives the
/// selection's ink over a tag's by itself; this holds it, as the style sheet and the front matter's tags both name a colour.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed partial class EditorSelectionInkTests
{
    private static readonly Gtk4Colour Red = new(1, 0, 0, 1);

    // The front matter is all of it, and coloured: fences and a key.
    private const string Text = "---\nMMMM:\nMMMM:\n---";

    private readonly Gtk.TextView _view;

    public EditorSelectionInkTests()
    {
        Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");
        _view = Gtk.TextView.New();
        _view.AddCssClass("ink-test");
        Gtk.CssProvider style = Gtk.CssProvider.New();
        style.LoadFromString("textview.ink-test > text > selection { background: none; color: #0000ff; }");
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, style, Gtk.Constants.STYLE_PROVIDER_PRIORITY_USER);
        _view.GetBuffer().SetText(Text, -1);
        new EditorHasNoSyntaxColour.Colouring(_view, new Editor(), _ => new Gtk4FrontMatterColours(Red, Red)).Apply();
    }

    [Fact]
    public void Coloured_text_that_is_selected_has_the_ink_of_a_selection_and_gets_its_own_back()
    {
        (int all, int none) = Count();
        (all > 20, none).ShouldBe((true, 0));

        Select(0, Text.Length);
        (int red, int blue) = Count();
        (red, blue > 20).ShouldBe((0, true));

        Select(0, 9);
        (int rest, int some) = Count();
        (rest > 20, rest < all, some > 20).ShouldBe((true, true, true));

        Select(3, 3);
        Count().ShouldBe((all, 0));
    }

    private void Select(int from, int to)
    {
        Gtk.TextBuffer buffer = _view.GetBuffer();
        buffer.GetIterAtOffset(out Gtk.TextIter start, from);
        buffer.GetIterAtOffset(out Gtk.TextIter end, to);
        buffer.SelectRange(start, end);
    }

    private (int Red, int Blue) Count()
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Fixed holder = Gtk.Fixed.New();
        _view.SetSizeRequest(200, 120);
        _view.SetCursorVisible(false);
        holder.Put(_view, 0, 0);
        window.SetChild(holder);
        window.Present();
        try
        {
            window.Measure(Gtk.Orientation.Horizontal, -1, out _, out int width, out _, out _);
            window.Measure(Gtk.Orientation.Vertical, width, out _, out int height, out _, out _);
            window.Allocate(width, height, -1, null);
            Gtk.Snapshot snapshot = Gtk.Snapshot.New();
            holder.SnapshotChild(_view, snapshot);
            Gsk.CairoRenderer renderer = Gsk.CairoRenderer.New();
            renderer.RealizeForDisplay(Gdk.Display.GetDefault()!);
            Gdk.Texture texture = renderer.RenderTexture(snapshot.ToNode().ShouldNotBeNull(), null);
            int stride = texture.GetWidth() * 4;
            byte[] pixels = new byte[stride * texture.GetHeight()];
            Download(texture, pixels, stride);
            renderer.Unrealize();
            (int red, int blue) = (0, 0);
            for (int at = 0; at < pixels.Length; at += 4)
            {
                (int b, int g, int r) = (pixels[at], pixels[at + 1], pixels[at + 2]);
                red += r > 150 && g < 60 && b < 60 ? 1 : 0;
                blue += b > 150 && r < 60 && g < 60 ? 1 : 0;
            }

            return (red, blue);
        }
        finally
        {
            holder.Remove(_view);
            window.Destroy();
        }
    }

    private static void Download(Gdk.Texture texture, byte[] pixels, int stride)
    {
        GCHandle held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            gdk_texture_download(texture.Handle.DangerousGetHandle(), held.AddrOfPinnedObject(), (nuint)stride);
        }
        finally
        {
            held.Free();
        }
    }

    [LibraryImport("libgtk-4.so.1")]
    private static partial void gdk_texture_download(nint texture, nint data, nuint stride);
}
