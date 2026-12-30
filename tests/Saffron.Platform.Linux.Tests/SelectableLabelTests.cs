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
/// Feature 0041: what a real GTK label shows and how high its lines are. A widget needs a display: without one (CI's test job) these are
/// skipped (<see cref="GtkLibrary"/>).
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class SelectableLabelTests
{
    private const string LooksLikeALink = "<a href=\"https://x\">a</a> & b";

    private static readonly Dictionary<string, PangoFont> Fonts = [];

    static SelectableLabelTests()
    {
        SpanMarkupUsesAliasAndPoints.Register(Fonts);
        LabelIgnoresLineBreakMode.Register();
        SelectableLabelHandler.Register();
    }

    public SelectableLabelTests() => Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");

    /// <summary>AC-13a: rows are used again, so a label that showed styled text may get plain text next, and must not read it as markup.</summary>
    [Fact]
    public void A_label_used_again_shows_text_that_looks_like_markup_as_it_is()
    {
        Label label = new();
        Gtk.Label native = Native(label);

        label.FormattedText = Styled("bold " + LooksLikeALink);
        native.GetText().ShouldBe("bold " + LooksLikeALink);
        native.GetUseMarkup().ShouldBeTrue("the styled text is markup, escaped");
        native.GetCurrentUri().ShouldBeNull();

        label.FormattedText = null;
        label.Text = LooksLikeALink;
        native.GetText().ShouldBe(LooksLikeALink);
        native.GetUseMarkup().ShouldBeFalse();

        label.FormattedText = Styled(LooksLikeALink);
        native.GetText().ShouldBe(LooksLikeALink);
        native.GetLabel().ShouldNotContain("<a ");
    }

    /// <summary>Feature 0048: a call's words became selectable, and its status stood a pixel under the command's line, as the height its style asks for was passed over.</summary>
    [Theory]
    [InlineData(18.4)]
    [InlineData(20)]
    [InlineData(-1)]
    public void A_line_that_is_no_stop_is_as_large_as_a_plain_labels(double asked)
    {
        Size plain = Desired([]);
        plain.Height.ShouldBeGreaterThan(0);

        Desired([SelectableLabelHandler.NoStopClass]).ShouldBe(plain);

        Size Desired(IList<string> classes) => Handler(new Label { Text = "done", FontSize = 11.5, HeightRequest = asked, LineBreakMode = LineBreakMode.NoWrap, StyleClass = classes })
            .GetDesiredSize(double.PositiveInfinity, double.PositiveInfinity);
    }

    /// <summary>
    /// A style asks for the height of a line in fractions of a pixel, and what is under a card's title stands by it (CardAfterScroll): GTK measures whole pixels. A title that goes
    /// on over more lines is as high as they are, or it would be drawn over what is under it.
    /// </summary>
    [Fact]
    public void A_title_that_Tab_passes_by_has_its_styles_height_until_it_takes_more_lines()
    {
        const double Line = 20.3;
        const double Width = 300;

        Desired("Run?").Height.ShouldBe(Line);
        Desired(string.Concat(Enumerable.Repeat("a long title ", 12))).Height.ShouldBeGreaterThan(2 * 14);

        Size Desired(string text) =>
            Handler(new Label { Text = text, FontSize = 14, LineBreakMode = LineBreakMode.CharacterWrap, HeightRequest = Line, StyleClass = [SelectableLabelHandler.NoStopClass] })
                .GetDesiredSize(Width, double.PositiveInfinity);
    }

    [Fact]
    public void The_lines_of_a_label_are_as_high_as_each_wraps()
    {
        Label label = new() { LineBreakMode = LineBreakMode.CharacterWrap, Text = "one\n" + string.Concat(Enumerable.Repeat("words ", 40)) + "\n\u00e9\u00e9\n\nlast" };
        SelectableLabelHandler handler = Handler(label);

        LineHeightsRequest wide = Ask(100_000);
        LineHeightsRequest narrow = Ask(120);

        wide.Heights!.Count.ShouldBe(5);
        wide.Heights.Distinct().Count().ShouldBe(1);
        narrow.Heights!.Count.ShouldBe(5);
        narrow.Heights[1].ShouldBeGreaterThan(4 * wide.Heights[0]);
        new[] { narrow.Heights[0], narrow.Heights[2], narrow.Heights[3], narrow.Heights[4] }.ShouldAllBe(height => height == wide.Heights[0]);

        LineHeightsRequest Ask(double width)
        {
            LineHeightsRequest request = new(width);
            handler.Invoke(LineHeightsRequest.Command, request);
            return request;
        }
    }

    /// <summary>Review of feature 0041, m-1: a cell in a script higher than Latin, in a short table and in a long one. How high it is depends on the
    /// machine's fonts (CI's has none for these, and draws boxes lower than a line of Latin), so only that it is as high as alone is said here.</summary>
    [Theory]
    [InlineData("\u0F56\u0F7C\u0F51\u0F0B\u0F61\u0F72\u0F42", 7)]
    [InlineData("\u0F56\u0F7C\u0F51\u0F0B\u0F61\u0F72\u0F42", 90)]
    [InlineData("\u0E17\u0E35\u0E48\u0E19\u0E35\u0E48", 7)]
    [InlineData("\u0E17\u0E35\u0E48\u0E19\u0E35\u0E48", 90)]
    public void A_line_of_another_script_is_as_high_as_alone_among_any_number_of_others(string tall, int lines)
    {
        SelectableLabelHandler alone = Handler(new Label { Text = tall });
        SelectableLabelHandler column = Handler(new Label { Text = string.Join('\n', Enumerable.Range(0, lines).Select(line => line == 3 ? tall : "words")) });
        LineHeightsRequest one = new(1000);
        LineHeightsRequest all = new(1000);

        alone.Invoke(LineHeightsRequest.Command, one);
        column.Invoke(LineHeightsRequest.Command, all);

        all.Heights!.Count.ShouldBe(lines);
        all.Heights[3].ShouldBe(one.Heights!.Single(), 1);
        all.Heights.Where((_, line) => line != 3).ShouldAllBe(height => Math.Abs(height - all.Heights[0]) <= 1);
    }

    /// <summary>The same for a line that is higher whatever fonts there are: its letters are larger.</summary>
    [Theory]
    [InlineData(7)]
    [InlineData(90)]
    public void A_higher_line_has_its_own_height_among_any_number_of_others(int lines)
    {
        LineHeightsRequest one = new(1000);
        LineHeightsRequest all = new(1000);

        Handler(new Label { FormattedText = new FormattedString { Spans = { new Span { Text = "words", FontSize = 40 } } } }).Invoke(LineHeightsRequest.Command, one);
        Handler(new Label
        {
            FormattedText = new FormattedString
            {
                Spans = { new Span { Text = "words\nwords\nwords\n" }, new Span { Text = "words", FontSize = 40 }, new Span { Text = string.Concat(Enumerable.Repeat("\nwords", lines - 4)) } },
            },
        }).Invoke(LineHeightsRequest.Command, all);

        all.Heights!.Count.ShouldBe(lines);
        all.Heights[3].ShouldBe(one.Heights!.Single(), 1);
        all.Heights[3].ShouldBeGreaterThan(1.5 * all.Heights[2]);
        all.Heights.Where((_, line) => line != 3).ShouldAllBe(height => Math.Abs(height - all.Heights[0]) <= 1);
    }

    /// <summary>Every label of a reply has a line height of its own, which Pango shares out over and under a line: equal lines are equally high, the first and the last too.</summary>
    [Theory]
    [InlineData("words")]
    [InlineData("words that go on for more than one line of the column")]
    [InlineData("\u0F56\u0F7C\u0F51\u0F0B\u0F61\u0F72\u0F42")]
    public void Equal_lines_are_equally_high_at_the_line_height_of_the_thread(string line)
    {
        const double Width = 120;
        // What the thread's 1.6 comes to: a factor of the font's own height, 1.3 of its size.
        const double LineHeight = 1.6 / 1.3;
        SelectableLabelHandler alone = Handler(Lines(1));
        SelectableLabelHandler column = Handler(Lines(5));
        LineHeightsRequest one = new(Width);
        LineHeightsRequest all = new(Width);

        alone.Invoke(LineHeightsRequest.Command, one);
        column.Invoke(LineHeightsRequest.Command, all);

        all.Heights!.Count.ShouldBe(5);
        all.Heights.ShouldAllBe(height => height == all.Heights[0]);
        all.Heights[0].ShouldBe(one.Heights!.Single(), 1);
        all.Heights[0].ShouldBeGreaterThanOrEqualTo(alone.GetDesiredSize(Width, double.PositiveInfinity).Height - 1);

        Label Lines(int count) => new() { LineBreakMode = LineBreakMode.CharacterWrap, LineHeight = LineHeight, Text = string.Join('\n', Enumerable.Repeat(line, count)) };
    }

    /// <summary>A screen reader takes a layout's views in the order of their widgets: a view used again asks for its new place.</summary>
    [Fact]
    public void A_view_used_again_is_put_before_the_one_it_comes_before_now()
    {
        ReusedViewsAreReadOutOfOrder.Register();
        Gtk.Box layout = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Label[] labels = [new Label { Text = "2" }, new Label { Text = "1" }, new Label { Text = "3" }];
        SelectableLabelHandler[] handlers = [.. labels.Select(Handler)];
        foreach (SelectableLabelHandler handler in handlers)
        {
            layout.Append(handler.PlatformView);
        }

        handlers[1].Invoke(SiblingOrder.Command, new SiblingOrder(labels[0]));
        Order().ShouldBe(["1", "2", "3"]);
        handlers[1].Invoke(SiblingOrder.Command, new SiblingOrder(null));
        Order().ShouldBe(["2", "3", "1"]);

        List<string> Order()
        {
            List<string> read = [];
            for (Gtk.Widget? child = layout.GetFirstChild(); child is not null; child = child.GetNextSibling())
            {
                read.Add(((Gtk.Label)child).GetText());
            }

            return read;
        }
    }

    /// <summary>Feature 0041, AC-14: a link's stop is on its words, and a press there finds it, with wide characters before it and wherever the text is put.</summary>
    [Theory]
    [InlineData(TextAlignment.Start)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.End)]
    public void A_part_of_a_text_is_found_where_it_is_drawn(TextAlignment alignment)
    {
        const int width = 400;
        const string before = "d\u00e9j\u00e0 \U0001F600 ";
        const string link = "the plan";
        Label label = new() { LineBreakMode = LineBreakMode.CharacterWrap, HorizontalTextAlignment = alignment };
        SelectableLabelHandler handler = Handler(label);
        label.FormattedText = new FormattedString { Spans = { new Span { Text = before }, new Span { Text = link, FontAttributes = FontAttributes.Bold }, new Span { Text = " after" } } };
        Gtk.Label native = handler.PlatformView;
        Allocate(native, width);

        TextPartBox box = Boxes(handler, width, new TextPart(before.Length, link.Length)).Single();

        box.Width.ShouldBeInRange(20, 200);
        double middle = box.Y + (box.Height / 2);
        LabelPartsCannotBePressed.IndexAt(native, box.X + 2, middle).ShouldBe(before.Length);
        LabelPartsCannotBePressed.IndexAt(native, box.X + box.Width - 1, middle).ShouldBe(before.Length + link.Length - 1);
        LabelPartsCannotBePressed.IndexAt(native, box.X - 1, middle).ShouldBe(before.Length - 1);
        LabelPartsCannotBePressed.IndexAt(native, box.X + box.Width + 1, middle).ShouldBe(before.Length + link.Length);
        LabelPartsCannotBePressed.IndexAt(native, box.X, box.Y + 500).ShouldBe(-1, "nothing is under the text");
        LabelPartsCannotBePressed.IndexAt(native, alignment == TextAlignment.End ? 1 : width - 1, middle).ShouldBe(-1, "nor beside it");
    }

    [Fact]
    public void A_part_is_found_in_a_label_larger_than_its_text()
    {
        Label label = new() { Text = "a link" };
        Gtk.Label native = Native(label);
        native.SetXalign(1);
        native.SetYalign(1);
        const int wide = 400;
        const int high = 200;
        native.Measure(Gtk.Orientation.Horizontal, -1, out _, out int width, out _, out _);
        native.Measure(Gtk.Orientation.Vertical, wide, out _, out int height, out _, out _);

        native.Allocate(wide, high, -1, null);

        LabelPartsCannotBePressed.IndexAt(native, wide - width + 1, high - (height / 2)).ShouldBe(0);
        LabelPartsCannotBePressed.IndexAt(native, wide - 1, high - (height / 2)).ShouldBe("a link".Length - 1);
        LabelPartsCannotBePressed.IndexAt(native, 1, height / 2).ShouldBe(-1, "where the text would be without them");
    }

    [Fact]
    public void A_part_that_wraps_is_where_it_starts()
    {
        const int width = 160;
        string link = string.Concat(Enumerable.Repeat("0123456789", 20));
        Label label = new() { LineBreakMode = LineBreakMode.CharacterWrap, Text = "to " + link + " end" };
        SelectableLabelHandler handler = Handler(label);
        handler.PlatformView.SetWrap(true);
        handler.PlatformView.SetWrapMode(Pango.WrapMode.Char);
        Allocate(handler.PlatformView, width);

        IReadOnlyList<TextPartBox> boxes = Boxes(handler, width, new TextPart(3, link.Length), new TextPart(4 + link.Length, 3));

        (boxes[0].X > 0, boxes[0].Y).ShouldBe((true, 0));
        (boxes[0].X + boxes[0].Width).ShouldBeLessThanOrEqualTo(width);
        boxes[1].Y.ShouldBeGreaterThan(3 * boxes[0].Height);
        LabelPartsCannotBePressed.IndexAt(handler.PlatformView, boxes[0].X + 1, boxes[0].Y + 2).ShouldBe(3);
    }

    /// <summary>DQ-517: and where it ends, which is the same place for one on a single line.</summary>
    [Fact]
    public void A_part_that_wraps_ends_on_its_last_line()
    {
        const int width = 160;
        string link = string.Concat(Enumerable.Repeat("0123456789", 20));
        SelectableLabelHandler handler = Handler(new Label { LineBreakMode = LineBreakMode.CharacterWrap, Text = "to " + link + " end" });
        handler.PlatformView.SetWrap(true);
        handler.PlatformView.SetWrapMode(Pango.WrapMode.Char);
        Allocate(handler.PlatformView, width);
        TextPartBoxesRequest request = new(width, [new TextPart(3, link.Length), new TextPart(0, 2)]);

        handler.Invoke(TextPartBoxesRequest.Command, request);

        TextPartBox last = request.Lasts.ShouldNotBeNull()[0];
        (last.X, last.Y > 3 * last.Height).ShouldBe((0, true));
        LabelPartsCannotBePressed.IndexAt(handler.PlatformView, last.X + last.Width - 1, last.Y + (last.Height / 2)).ShouldBe(3 + link.Length - 1);
        request.Lasts[1].ShouldBe(request.Boxes.ShouldNotBeNull()[1]);
    }

    /// <summary>A reply's text is never markup unescaped, a link's words neither (AC-13a), and GTK has no link of its own to open.</summary>
    [Fact]
    public void An_underlined_link_is_text_that_gtk_knows_no_link_in()
    {
        Label label = new();
        Gtk.Label native = Native(label);

        label.FormattedText = new FormattedString { Spans = { new Span { Text = LooksLikeALink, TextDecorations = TextDecorations.Underline } } };

        native.GetText().ShouldBe(LooksLikeALink);
        native.GetLabel().ShouldContain("underline=\"single\"");
        native.GetLabel().ShouldNotContain("<a ");
        native.GetCurrentUri().ShouldBeNull();
    }

    /// <summary>A reply's table: Tab goes through its scroller only when there is a link in it to stop at.</summary>
    [Fact]
    public void A_scroller_that_is_no_stop_lets_the_keyboard_in_while_it_holds_some()
    {
        Input.ContainersAreNotKeyboardStops.Register(_ => false);
        Holder scroller = new() { StyleClass = [SelectableLabelHandler.NoStopClass] };
        Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.ScrollViewHandler handler = new();
        handler.SetMauiContext(new NoServices());
        scroller.Handler = handler;
        handler.PlatformView.GetCanFocus().ShouldBeFalse();

        scroller.HoldsStops = true;
        handler.PlatformView.GetCanFocus().ShouldBeTrue();

        scroller.HoldsStops = false;
        handler.PlatformView.GetCanFocus().ShouldBeFalse();
    }

    /// <summary>Feature 0047, round B: each key typed in the Commit panel's message sent the whole panel back to its top.</summary>
    [Fact]
    public void Only_a_scroller_around_an_editor_alone_is_put_back_at_its_top()
    {
        Gtk.TextView alone = Gtk.TextView.New();
        Gtk.ScrolledWindow own = Gtk.ScrolledWindow.New();
        own.SetChild(alone);
        Gtk.TextView inPage = Gtk.TextView.New();
        Gtk.Box page = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        page.Append(inPage);
        Gtk.ScrolledWindow around = Gtk.ScrolledWindow.New();
        around.SetChild(page);

        EditorDoesNotGrowWithItsText.OwnScroller(alone).ShouldBeSameAs(own);
        EditorDoesNotGrowWithItsText.OwnScroller(inPage).ShouldBeNull();
    }

    /// <summary>A card's ring is round it; the Commit panel's strips reach the window's edge, where a ring round them was cut.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(Input.ContainersAreNotKeyboardStops.RingInsideClass, false)]
    public void The_ring_of_a_part_that_is_read_is_outside_it_unless_it_reaches_the_edge(string? styleClass, bool outside)
    {
        Input.ContainersAreNotKeyboardStops.Register(_ => true);
        Border part = new() { StyleClass = styleClass is null ? [] : [styleClass] };
        Microsoft.Maui.Platforms.Linux.Gtk4.Handlers.BorderHandler handler = new();
        handler.SetMauiContext(new NoServices());
        part.Handler = handler;

        ((Gtk.Widget)handler.PlatformView!).HasCssClass(Input.ContainersAreNotKeyboardStops.RingOutsideClass).ShouldBe(outside);
        ((Gtk.Widget)handler.PlatformView!).HasCssClass(Input.ContainersAreNotKeyboardStops.CssClass).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_screen_reader_is_told_which_buttons_are_links(bool isLink)
    {
        ContentButtonHandler<ContentView> handler = new(new ContentButtonAdapter<ContentView>(_ => { }, _ => "x", [], IsLink: _ => isLink));
        handler.SetMauiContext(new NoServices());
        ContentView button = new() { Handler = handler };

        button.Handler.ShouldNotBeNull();
        handler.PlatformView.GetAccessibleRole().ShouldBe(isLink ? Gtk.AccessibleRole.Link : Gtk.AccessibleRole.Button);
    }

    private sealed class Holder : ScrollView, IHoldsStops
    {
        private static readonly BindableProperty HoldsStopsProperty = BindableProperty.Create(nameof(HoldsStops), typeof(bool), typeof(Holder), false);

        public bool HoldsStops
        {
            get => (bool)GetValue(HoldsStopsProperty);
            set => SetValue(HoldsStopsProperty, value);
        }
    }

    private static void Allocate(Gtk.Label native, int width)
    {
        native.Measure(Gtk.Orientation.Vertical, width, out int height, out _, out _, out _);
        native.Allocate(width, height, -1, null);
    }

    private static IReadOnlyList<TextPartBox> Boxes(SelectableLabelHandler handler, double width, params TextPart[] parts)
    {
        TextPartBoxesRequest request = new(width, parts);
        handler.Invoke(TextPartBoxesRequest.Command, request);
        return request.Boxes.ShouldNotBeNull();
    }

    private static FormattedString Styled(string text) => new() { Spans = { new Span { Text = text, FontAttributes = FontAttributes.Bold, TextColor = Colors.Red } } };

    private static Gtk.Label Native(Label label) => Handler(label).PlatformView;

    private static SelectableLabelHandler Handler(Label label)
    {
        SelectableLabelHandler handler = new();
        handler.SetMauiContext(new NoServices());
        label.Handler = handler;
        return handler;
    }

    private sealed class NoServices : IMauiContext, IServiceProvider
    {
        public IServiceProvider Services => this;

        public IMauiHandlersFactory Handlers => throw new NotSupportedException();

        public object? GetService(Type serviceType) => null;
    }
}
