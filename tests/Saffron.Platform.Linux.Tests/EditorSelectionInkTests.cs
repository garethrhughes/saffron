using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0047, DQ-343: what is selected in an editor has one ink, also where its text has a colour of its own; read from the pixels GTK would draw. GTK gives the
/// selection's ink over a tag's by itself; this holds it, as the style sheet and the front matter's tags both name a colour.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed partial class EditorSelectionInkTests : IDisposable
{
    private static readonly Gtk4Colour Red = new(1, 0, 0, 1);

    // The front matter is all of it, and coloured: fences and a key.
    private const string Text = "---\nMMMM:\nMMMM:\n---";

    private readonly Gtk.TextView _view;
    private readonly Gtk.CssProvider _style;
    private (int Red, int Green, int Blue) _ink;

    public EditorSelectionInkTests()
    {
        Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");
        _style = Gtk.CssProvider.New();
        _view = Gtk.TextView.New();
        _view.GetBuffer().SetText(Text, -1);
        new EditorHasNoSyntaxColour.Colouring(_view, new Editor(), _ => new Gtk4FrontMatterColours(Red, Red)).Apply();
    }

    public void Dispose()
    {
        // Not reached where the constructor skips.
        Gtk.StyleContext.RemoveProviderForDisplay(Gdk.Display.GetDefault()!, _style);
    }

    public static TheoryData<string> Themes => [.. DesignTokensCss.ThemeNames];

    /// <summary>The app's own style sheet, with the ink that <c>Gtk4Shell.Selection</c> takes from the theme: title-ink, as SelectionInkPlacementTests holds.</summary>
    private void Draw(string theme)
    {
        string ink = DesignTokensCss.Read()[theme]["title-ink"];
        _ink = (Convert.ToInt32(ink[1..3], 16), Convert.ToInt32(ink[3..5], 16), Convert.ToInt32(ink[5..7], 16));
        _style.LoadFromString(Gtk4Stylesheet.Build(new Gtk4StylesheetSpec([], ink, 2, 3, 0.5, 0, ink, Selection: new Gtk4SelectionStyle("#808080", 0.1, ink)))
            + "textview, textview > text { background: none; color: #00ff00; }");
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, _style, Gtk.Constants.STYLE_PROVIDER_PRIORITY_USER);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Coloured_text_that_is_selected_has_the_ink_of_a_selection_and_gets_its_own_back(string theme)
    {
        Draw(theme);
        (int all, int none) = Count();
        (all > 20, none).ShouldBe((true, 0));

        Select(0, Text.Length);
        (int red, int inked) = Count();
        (red, inked > 20).ShouldBe((0, true));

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

    private (int Red, int Inked) Count()
    {
        Gtk.Window window = Gtk.Window.New();
        window.AddCssClass(Gtk4Stylesheet.WindowClass);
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
            (int red, int inked) = (0, 0);
            for (int at = 0; at < pixels.Length; at += 4)
            {
                (int b, int g, int r, int a) = (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
                red += r > 150 && g < 60 && b < 60 ? 1 : 0;
                inked += a > 200 && Math.Abs(r - _ink.Red) < 40 && Math.Abs(g - _ink.Green) < 40 && Math.Abs(b - _ink.Blue) < 40 ? 1 : 0;
            }

            return (red, inked);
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
