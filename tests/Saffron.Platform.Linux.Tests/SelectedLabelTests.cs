using System.Runtime.InteropServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Windowing;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0048: a label that is part of a thread's selection. Which letter a point means, where a range of letters is drawn, and what its picture has; the picture itself, over
/// a whole thread, is looked at by scripts/fidelity/check-text-selection.sh.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed partial class SelectedLabelTests
{
    private const string Emoji = "\U0001F469\u200D\U0001F680";
    private const string Wide = "\u6F22\u5B57";
    private const string Hebrew = "\u05E9\u05DC\u05D5\u05DD";

    static SelectedLabelTests()
    {
        SpanMarkupUsesAliasAndPoints.Register(new Dictionary<string, PangoFont>());
        SelectableLabelHandler.Register();
    }

    public SelectedLabelTests() => Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");

    [Fact]
    public void What_is_overridden_is_where_gtk_has_it()
    {
        Marshal.OffsetOf<Gtk.Internal.WidgetClassData>(nameof(Gtk.Internal.WidgetClassData.Snapshot)).ToInt32().ShouldBe(SelectionEndsWithItsLabel.SnapshotOffset);
        Marshal.OffsetOf<Gtk.Internal.WidgetClassData>(nameof(Gtk.Internal.WidgetClassData.Focus)).ToInt32().ShouldBe(SelectionEndsWithItsLabel.FocusOffset);
        Marshal.OffsetOf<Gtk.Internal.WidgetClassData>(nameof(Gtk.Internal.WidgetClassData.GrabFocus)).ToInt32().ShouldBe(SelectionEndsWithItsLabel.GrabFocusOffset);
    }

    /// <summary>It is made without the backend's own code: what that sets on a new label is set here too.</summary>
    [Fact]
    public void It_starts_as_any_other_label_but_selects_nothing_by_itself()
    {
        Gtk.Label plain = Native(new SelectedText());
        Gtk.Label part = Native(new SelectedText { IsPartOfSelection = true });

        Looks(part).ShouldBe(Looks(plain));
        (plain.GetSelectable(), part.GetSelectable()).ShouldBe((true, false));

        static object Looks(Gtk.Label label) => (
            label.GetWrap(), label.GetWrapMode(), label.GetNaturalWrapMode(), label.GetXalign(), label.GetYalign(), label.GetHalign(), label.GetValign(), label.GetEllipsize(), label.GetJustify(),
            label.GetHexpand(), label.GetVexpand(), label.GetUseMarkup(), label.GetLines(), label.GetSingleLineMode());
    }

    /// <summary>A GTK label that isn't selectable says it took the keyboard and has not: Tab would stand still before it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keyboard_comes_to_it_and_goes_on(bool isPassed)
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Box box = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Button before = Gtk.Button.NewWithLabel("before");
        Gtk.Label label = Native(new SelectedText { Text = "words", IsPartOfSelection = true, StyleClass = isPassed ? [SelectableLabelHandler.NoStopClass] : [] });
        Gtk.Button after = Gtk.Button.NewWithLabel("after");
        foreach (Gtk.Widget child in new Gtk.Widget[] { before, label, after })
        {
            box.Append(child);
        }

        window.SetChild(box);
        window.Present();
        try
        {
            Lay(window);
            before.GrabFocus();
            window.ChildFocus(Gtk.DirectionType.TabForward);
            if (!isPassed)
            {
                window.GetFocus()!.Handle.DangerousGetHandle().ShouldBe(label.Handle.DangerousGetHandle());
                window.ChildFocus(Gtk.DirectionType.TabForward);
            }

            window.GetFocus()!.Handle.DangerousGetHandle().ShouldBe(after.Handle.DangerousGetHandle());
        }
        finally
        {
            window.Destroy();
        }
    }

    /// <summary>A place is before, between or after characters as they are seen, never inside one, and is found again where it is drawn.</summary>
    [Theory]
    [InlineData("plain words", 6)]
    [InlineData("a" + Emoji + "b", 1)]
    [InlineData("a" + Emoji + "b", 6)]
    [InlineData("e\u0301t\u00e9", 2)]
    [InlineData(Wide + "x", 1)]
    [InlineData("one\ntwo", 4)]
    [InlineData("one\n\ntwo", 4)]
    [InlineData("words", 5)]
    public void A_letter_is_found_where_it_is_drawn(string text, int letter)
    {
        SelectableLabelHandler handler = Allocated(text, 400);

        TextPartBox place = PlaceOf(handler, letter);

        LetterAt(handler, place.X + 1, place.Y + (place.Height / 2)).Letter.ShouldBe(letter);
        place.Height.ShouldBeGreaterThan(5);
    }

    [Fact]
    public void A_point_in_the_second_half_of_a_letter_is_after_it_and_on_it()
    {
        SelectableLabelHandler handler = Allocated("W" + Emoji, 400);
        TextPartBox after = PlaceOf(handler, 1);
        TextPartBox end = PlaceOf(handler, 6);

        LetterAtRequest found = LetterAt(handler, end.X - 1, end.Y + 4);

        (found.Letter, found.On).ShouldBe((6, 1));
        (LetterAt(handler, after.X - 1, 4).Letter, LetterAt(handler, 1, 4).Letter).ShouldBe((1, 0));
    }

    [Fact]
    public void Beside_and_under_the_text_the_nearest_place_is_meant_and_no_letter_is_there()
    {
        SelectableLabelHandler handler = Allocated("one\ntwo", 400);

        LetterAtRequest beside = LetterAt(handler, 390, 4);
        LetterAtRequest under = LetterAt(handler, 390, 900);

        (beside.Letter, beside.On).ShouldBe((3, -1));
        (under.Letter, under.On).ShouldBe((7, -1));
    }

    [Fact]
    public void The_ground_is_behind_the_letters_only_and_as_high_as_the_line()
    {
        SelectableLabelHandler handler = Allocated("one two\nthree\n\nfour", 400);
        Gtk.Label native = handler.PlatformView;
        native.GetLayout().GetPixelSize(out _, out int height);

        IReadOnlyList<TextPartBox> boxes = SelectionEndsWithItsLabel.Boxes(native, new TextPart(4, "two\nthree\n\nfo".Length));

        boxes.Count.ShouldBe(3, "an empty line has nothing behind it");
        boxes[0].X.ShouldBe(PlaceOf(handler, 4).X, 1);
        (boxes[0].X + boxes[0].Width).ShouldBe(PlaceOf(handler, 7).X, 1);
        (boxes[1].X, boxes[1].Y).ShouldBe((0, boxes[0].Y + boxes[0].Height));
        (boxes[1].X + boxes[1].Width).ShouldBe(PlaceOf(handler, 13).X, 1);
        (boxes[2].Y + boxes[2].Height).ShouldBe(height, 1);
        boxes.ShouldAllBe(box => box.Y == Math.Round(box.Y) && box.Height == Math.Round(box.Height));
    }

    /// <summary>Feature 0047, DQ-466: a small label in a line is selected as high as the highest one in it, where that stands; one alone, or of more lines, as high as its own.</summary>
    [Fact]
    public void The_ground_of_a_small_label_is_as_high_as_its_line()
    {
        SelectedText high = new() { Text = "npm test", FontSize = 20, IsPartOfSelection = true };
        SelectedText low = new() { Text = "done", FontSize = 9, IsPartOfSelection = true };
        (Gtk.Label one, Gtk.Label other) = (Native(high), Native(low));
        low.SelectedPart = high.SelectedPart = new TextPart(0, 4);
        Gtk.Window window = Gtk.Window.New();
        Gtk.Fixed line = Gtk.Fixed.New();
        one.SetWrap(false);
        other.SetWrap(false);
        line.Put(one, 0, 10);
        line.Put(other, 200, 17);
        window.SetChild(line);
        window.Present();
        try
        {
            Lay(window);
            TextPartBox own = SelectionEndsWithItsLabel.Boxes(other, new TextPart(0, 4)).ShouldHaveSingleItem();
            TextPartBox highest = SelectionEndsWithItsLabel.Boxes(one, new TextPart(0, 4)).ShouldHaveSingleItem();
            highest.Height.ShouldBeGreaterThan(own.Height + 5);

            low.InItsLine = high.InItsLine = [high, low];

            TextPartBox all = SelectionEndsWithItsLabel.Boxes(other, new TextPart(0, 4)).ShouldHaveSingleItem();
            (all.X, all.Width, all.Height, Math.Round(all.Y + 17, 3)).ShouldBe((own.X, own.Width, highest.Height, highest.Y + 10));
            SelectionEndsWithItsLabel.Boxes(one, new TextPart(0, 4)).ShouldHaveSingleItem().ShouldBe(highest);

            low.Text = "done\nand more";
            SelectionEndsWithItsLabel.Boxes(other, new TextPart(0, 4)).ShouldHaveSingleItem().Height.ShouldBe(own.Height);
        }
        finally
        {
            window.Destroy();
        }
    }

    /// <summary>In a line of two directions a range of letters is in more than one place.</summary>
    [Fact]
    public void Letters_of_both_directions_have_a_box_for_each_run()
    {
        SelectableLabelHandler handler = Allocated("abc " + Hebrew + " def", 400);

        IReadOnlyList<TextPartBox> boxes = SelectionEndsWithItsLabel.Boxes(handler.PlatformView, new TextPart(2, 4));

        boxes.Count.ShouldBe(2);
        boxes.Sum(box => box.Width).ShouldBeLessThan(PlaceOf(handler, 12).X);
    }

    [Fact]
    public void A_wrapped_text_has_a_box_for_each_line_it_is_on()
    {
        string text = string.Concat(Enumerable.Repeat("words ", 40));
        SelectableLabelHandler handler = Allocated(text, 160);

        SelectionEndsWithItsLabel.Boxes(handler.PlatformView, new TextPart(0, text.Length)).Count.ShouldBe(handler.PlatformView.GetLayout().GetLineCount());
    }

    [Fact]
    public void Showing_a_selection_selects_nothing_in_gtk()
    {
        SelectedText text = new() { Text = "words", IsPartOfSelection = true };
        Gtk.Label native = Native(text);

        text.SelectedPart = new TextPart(0, 5);
        SelectionEndsWithItsLabel.Shown(native).ShouldBe(new TextPart(0, 5));
        native.GetSelectionBounds(out _, out _).ShouldBeFalse();

        text.SelectedPart = null;
        SelectionEndsWithItsLabel.Shown(native).ShouldBeNull();
    }

    /// <summary>The ink of a selection is one, whatever the letters' own colours are (DQ-343); outside it they keep theirs.</summary>
    [Fact]
    public void The_picture_has_the_ground_and_the_one_ink_and_the_letters_own_colours_outside()
    {
        SelectionEndsWithItsLabel.SetColours(Colour(0, 1, 0), Colour(0, 0, 1));
        SelectedText text = new() { IsPartOfSelection = true };
        SelectableLabelHandler handler = Handler(text);
        text.FormattedText = new FormattedString { Spans = { new Span { Text = "MMMM", TextColor = Colors.Red }, new Span { Text = "MMMM", TextColor = Colors.Red } } };
        Allocate(handler.PlatformView, 400);

        text.SelectedPart = new TextPart(4, 4);
        (int red, int green, int blue) = Count(handler.PlatformView);

        red.ShouldBeGreaterThan(20);
        green.ShouldBeGreaterThan(20);
        blue.ShouldBeGreaterThan(20);
        text.SelectedPart = new TextPart(0, 8);
        Count(handler.PlatformView).Red.ShouldBe(0);
        text.SelectedPart = null;
        (int all, int ground, int ink) = Count(handler.PlatformView);
        (all > red, ground, ink).ShouldBe((true, 0, 0));
    }

    private static Gdk.RGBA Colour(float red, float green, float blue) => new() { Red = red, Green = green, Blue = blue, Alpha = 1 };

    // What GTK would paint, painted by GSK's own cairo renderer.
    private static (int Red, int Green, int Blue) Count(Gtk.Label label)
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Fixed holder = Gtk.Fixed.New();
        holder.Put(label, 0, 0);
        window.SetChild(holder);
        window.Present();
        try
        {
            Gtk.Snapshot snapshot = Gtk.Snapshot.New();
            Lay(window);
            holder.SnapshotChild(label, snapshot);
            Gsk.RenderNode node = snapshot.ToNode().ShouldNotBeNull();
            Gsk.CairoRenderer renderer = Gsk.CairoRenderer.New();
            renderer.RealizeForDisplay(Gdk.Display.GetDefault()!);
            Gdk.Texture texture = renderer.RenderTexture(node, null);
            int stride = texture.GetWidth() * 4;
            byte[] pixels = new byte[stride * texture.GetHeight()];
            Download(texture, pixels, stride);
            renderer.Unrealize();
            (int red, int green, int blue) = (0, 0, 0);
            for (int at = 0; at < pixels.Length; at += 4)
            {
                (int b, int g, int r, int a) = (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
                if (a > 200)
                {
                    red += r > 200 && g < 60 && b < 60 ? 1 : 0;
                    green += g > 200 && r < 60 && b < 60 ? 1 : 0;
                    blue += b > 200 && r < 60 && g < 60 ? 1 : 0;
                }
            }

            return (red, green, blue);
        }
        finally
        {
            holder.Remove(label);
            window.Destroy();
        }
    }

    // Where Tab goes next depends on where the widgets are.
    private static void Lay(Gtk.Window window)
    {
        window.Measure(Gtk.Orientation.Horizontal, -1, out _, out int width, out _, out _);
        window.Measure(Gtk.Orientation.Vertical, width, out _, out int height, out _, out _);
        window.Allocate(width, height, -1, null);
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

    private static TextPartBox PlaceOf(SelectableLabelHandler handler, int letter)
    {
        LetterPlaceRequest request = new(letter);
        handler.Invoke(LetterPlaceRequest.Command, request);
        return request.Place.ShouldNotBeNull();
    }

    private static LetterAtRequest LetterAt(SelectableLabelHandler handler, double x, double y)
    {
        LetterAtRequest request = new(x, y);
        handler.Invoke(LetterAtRequest.Command, request);
        return request;
    }

    private static SelectableLabelHandler Allocated(string text, int width)
    {
        SelectableLabelHandler handler = Handler(new SelectedText { Text = text, IsPartOfSelection = true, LineBreakMode = LineBreakMode.CharacterWrap });
        handler.PlatformView.SetWrap(true);
        handler.PlatformView.SetWrapMode(Pango.WrapMode.WordChar);
        Allocate(handler.PlatformView, width);
        return handler;
    }

    private static void Allocate(Gtk.Label native, int width)
    {
        native.Measure(Gtk.Orientation.Vertical, width, out int height, out _, out _, out _);
        native.Allocate(width, height, -1, null);
    }

    private static Gtk.Label Native(SelectedText label) => Handler(label).PlatformView;

    private static SelectableLabelHandler Handler(SelectedText label)
    {
        SelectableLabelHandler handler = new();
        handler.SetMauiContext(new NoServices());
        label.Handler = handler;
        return handler;
    }

    // Saffron.UI's label; this project doesn't see it.
    private sealed class SelectedText : Label, IPartOfSelection
    {
        private static readonly BindableProperty SelectedPartProperty = BindableProperty.Create(nameof(SelectedPart), typeof(TextPart?), typeof(SelectedText), null);

        public bool IsPartOfSelection { get; init; }

        public IReadOnlyList<IPartOfSelection> InItsLine { get; set; } = [];

        public TextPart? SelectedPart
        {
            get => (TextPart?)GetValue(SelectedPartProperty);
            set => SetValue(SelectedPartProperty, value);
        }
    }

    private sealed class NoServices : IMauiContext, IServiceProvider
    {
        public IServiceProvider Services => this;

        public IMauiHandlersFactory Handlers => throw new NotSupportedException();

        public object? GetService(Type serviceType) => null;
    }
}
