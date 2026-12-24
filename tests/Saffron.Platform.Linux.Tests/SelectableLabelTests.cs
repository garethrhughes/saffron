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
