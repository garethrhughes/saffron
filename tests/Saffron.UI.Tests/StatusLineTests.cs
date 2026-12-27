using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>A sentence with a mark before it, as CommitPanel's strips and lists draw it (12.5, in text-primary).</summary>
public sealed class StatusLineTests
{
    private static StatusLine Shown(StatusLine line)
    {
        Themes.Apply(new ContentView { Content = line }.Resources, SaffronPalette.Dark);
        return line;
    }

    [Fact]
    public void It_draws_its_mark_and_its_sentence_and_is_gone_without_one()
    {
        StatusLine line = Shown(new StatusLine { Mark = StatusMarkKind.Caution, Text = "Your git hooks run." });

        (line.IsVisible, line.Words.Text, line.Drawn.Kind).ShouldBe((true, "Your git hooks run.", StatusMarkKind.Caution));
        Shown(new StatusLine { Mark = StatusMarkKind.Caution }).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_literal_in_it_is_monospaced_and_a_reader_gets_the_whole_sentence()
    {
        StatusLine line = Shown(new StatusLine { Mark = StatusMarkKind.Done, Runs = [new("Committed "), new("a1b2c3d", DialogRunStyle.Literal), new(" on main")] });

        line.Words.FormattedText.Spans.Select(span => (span.Text, span.FontFamily == Fonts.GeistMono400)).ShouldBe([("Committed ", false), ("a1b2c3d", true), (" on main", false)]);
        SemanticProperties.GetDescription(line.Words).ShouldBe("Committed a1b2c3d on main");
    }

    [Fact]
    public void Its_words_are_never_markup() =>
        Shown(new StatusLine { Mark = StatusMarkKind.Done, Text = "<b>x</b>" }).Words.TextType.ShouldBe(TextType.Text);
}
