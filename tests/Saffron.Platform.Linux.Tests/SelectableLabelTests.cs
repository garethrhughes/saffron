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
