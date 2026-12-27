using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0041, AC-11 and AC-14: a reply's links as they are drawn once they can be pressed, by the pointer and by the keyboard.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ReplyLinkStopsTests : IDisposable
{
    private const double Width = 800;

    private static readonly TextLink One = new("https://one.example/a", "one.example", Title: "First") { IsEncrypted = true };
    private static readonly TextLink Two = new("https://two.example/b", "two.example") { IsEncrypted = true };

    private readonly List<(TextLink Link, string Text)> _opened = [];

    private readonly List<ContentButton> _focused = [];

    public void Dispose()
    {
        KeyboardStop.Reset();
        _focused.ForEach(button => button.SetKeyboardFocus(false));
    }

    private AgentBlockRow Row(TextBlock block, int index = 0) => new(2, index, block) { OpenLink = (link, text) => _opened.Add((link, text)) };

    private static TextBlock Paragraph(params TextSpan[] spans) => new(TextBlockKind.Paragraph, spans);

    private static TextBlock TwoLinks { get; } = Paragraph(
        new TextSpan("See "), new TextSpan("the ", Link: One), new TextSpan("plan", SpanStyle.Strong | SpanStyle.Code, One), new TextSpan(" and "),
        new TextSpan("npm", SpanStyle.Code), new TextSpan(" or "), new TextSpan("notes", Link: Two), new TextSpan("."));

    private static ReplyBlockView Show(ReplyBlockView view, AgentBlockRow row, double width = Width)
    {
        view.BindingContext = row;
        LaidOut.Attach(view);
        double height = ((IView)view).Measure(width, double.PositiveInfinity).Height;
        ((IView)view).Arrange(new Rect(0, 0, width, height));
        view.ShowPart(0, height);
        LaidOut.Attach(view);
        ((IView)view).Arrange(new Rect(0, 0, width, height));
        return view;
    }

    private static SelectableLabel TextIn(ReplyBlockView view) => view.OfType<SelectableLabel>().Last();

    private static string TextOf(Label label) => label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;

    /// <summary>What Tab and a screen reader can reach.</summary>
    private static ContentButton[] StopsIn(Element view) => [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Where(IsShown)];

    private static bool IsShown(View view)
    {
        for (Element? at = view; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    private void Focus(ContentButton stop)
    {
        stop.SetKeyboardFocus(true);
        _focused.Add(stop);
    }

    [Fact]
    public void A_link_that_can_be_pressed_is_its_words_underlined_and_code_never_is()
    {
        Label label = TextIn(Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks)));

        TextOf(label).ShouldBe("See the plan and npm or notes.");
        label.FormattedText!.Spans.Where(span => span.TextDecorations.HasFlag(TextDecorations.Underline)).Select(span => span.Text).ShouldBe(["the ", "plan", "notes"]);
        label.FormattedText.Spans.Single(span => span.Text == "npm").TextDecorations.ShouldBe(TextDecorations.None);
        label.FormattedText.Spans.Single(span => span.Text == "plan").FontFamily.ShouldBe(Fonts.GeistMono600, "code in a link is still code");
    }

    [Fact]
    public void A_struck_through_link_is_both()
    {
        Label label = TextIn(Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(Paragraph(new TextSpan("old", SpanStyle.Strikethrough, One)))));

        label.FormattedText!.Spans.Single().TextDecorations.ShouldBe(TextDecorations.Strikethrough | TextDecorations.Underline);
    }

    /// <summary>Infosec: a link that may not be opened keeps its address in the text; Core gave it no <see cref="TextLink"/>.</summary>
    [Fact]
    public void A_link_that_may_not_be_opened_keeps_its_address_and_can_not_be_pressed()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(Paragraph(new TextSpan("mail (mailto:a@b.example)"))));

        TextOf(TextIn(view)).ShouldBe("mail (mailto:a@b.example)");
        TextIn(view).PressableParts.ShouldBeNull();
        StopsIn(view).ShouldBeEmpty();
    }

    [Fact]
    public void Where_nothing_opens_a_link_there_is_nothing_to_press()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), new AgentBlockRow(2, 0, TwoLinks));

        TextOf(TextIn(view)).ShouldBe("See the plan (https://one.example/a \"First\") and npm or notes (https://two.example/b).");
        TextIn(view).PressableParts.ShouldBeNull();
        StopsIn(view).ShouldBeEmpty();
    }

    /// <summary>D-34, infosec L-1: the platform sends the click a moment after the key, and the view can have another row by then.</summary>
    [Fact]
    public void A_key_presses_the_link_that_was_there_when_it_was_pressed()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks));
        ContentButton stop = StopsIn(view)[0];

        stop.BeginKeyboardPress();
        Show(view, Row(Paragraph(new TextSpan("other", Link: Two)), 1));
        stop.ActivateFromKeyboard();
        _opened.ShouldBe([(One, "the plan")]);

        stop.ActivateFromKeyboard();
        _opened[^1].ShouldBe((Two, "other"), "the next press is of what is there now");
    }

    [Fact]
    public void Each_link_is_one_stop_after_its_text_in_order_on_its_words()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks));

        ContentButton[] stops = StopsIn(view);
        stops.Select(SemanticProperties.GetDescription).ShouldBe(["the plan", "notes"]);
        stops.ShouldAllBe(stop => stop.IsLink && stop.InputTransparent && stop.Variant == ButtonVariant.Link);
        stops.Select(stop => stop.Frame.X).ShouldBe([4 * LaidOut.CharacterWidth, 24 * LaidOut.CharacterWidth]);
        stops.Select(stop => stop.Frame.Width).ShouldBe([8 * LaidOut.CharacterWidth, 5 * LaidOut.CharacterWidth]);
        View[] order = [.. LaidOut.ReadOrder(view)];
        LinkStops overlay = view.OfType<LinkStops>().Single();
        Array.IndexOf(order, overlay).ShouldBe(Array.IndexOf(order, TextIn(view)) + 1);
        overlay.Frame.ShouldBe(TextIn(view).Frame);
        overlay.InputTransparent.ShouldBeTrue("a press goes to the text, which can still be selected");
    }

    [Fact]
    public void Enter_and_a_press_on_its_words_open_the_link_and_its_whole_text()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks));
        IPressableParts parts = TextIn(view).PressableParts.ShouldNotBeNull();

        StopsIn(view)[0].ActivateFromKeyboard();
        parts.Press(parts.PartAt(24));

        _opened.ShouldBe([(One, "the plan"), (Two, "notes")]);
        ReferenceEquals(_opened[0].Link, One).ShouldBeTrue();
    }

    [Fact]
    public void Only_a_links_own_characters_are_a_part()
    {
        IPressableParts parts = TextIn(Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks))).PressableParts!;

        Enumerable.Range(-1, 32).Select(parts.PartAt).ShouldBe(
            [.. Enumerable.Repeat(-1, 5), .. Enumerable.Repeat(0, 8), .. Enumerable.Repeat(-1, 12), .. Enumerable.Repeat(1, 5), -1, -1]);
    }

    /// <summary>A task's box goes before the words when its item is numbered: the links move with them.</summary>
    [Fact]
    public void A_link_is_where_it_is_drawn_when_a_box_comes_before_it()
    {
        TextBlock task = new(TextBlockKind.ListItem, [new TextSpan("a", Link: One)], Marker: "1.") { IsDone = true };
        SelectableLabel label = TextIn(Show(new ReplyBlockView(TextBlockKind.ListItem), Row(task)));

        TextOf(label).ShouldBe("☑ a");
        Enumerable.Range(0, 3).Select(label.PressableParts!.PartAt).ShouldBe([-1, -1, 0]);
    }

    [Fact]
    public void A_link_that_is_still_streaming_is_text()
    {
        AgentBlockRow row = new(2, 0, TextBlockKind.Paragraph) { OpenLink = (link, text) => _opened.Add((link, text)) };
        row.Append("[the plan](https://one.example/a)");
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), row);
        TextIn(view).PressableParts.ShouldBeNull();
        StopsIn(view).ShouldBeEmpty();

        row.Close(TwoLinks).ShouldBeTrue();

        StopsIn(view).Length.ShouldBe(2);
    }

    /// <summary>Infosec: the links of a row that is used again are gone from the focus order and the accessible tree, and nothing keeps their words.</summary>
    [Fact]
    public void A_view_let_go_or_used_again_has_no_link_of_before()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks));
        SelectableLabel label = TextIn(view);
        ContentButton[] before = StopsIn(view);
        IPressableParts parts = label.PressableParts!;

        view.BindingContext = null;

        StopsIn(view).ShouldBeEmpty();
        label.PressableParts.ShouldBeNull();
        before.ShouldAllBe(stop => SemanticProperties.GetDescription(stop) == LinkStops.NoLink);
        before[0].ActivateFromKeyboard();
        _opened.ShouldBeEmpty();

        Show(view, Row(Paragraph(new TextSpan("only one", Link: Two)), 1));
        StopsIn(view).Select(SemanticProperties.GetDescription).ShouldBe(["only one"]);
        label.PressableParts.ShouldNotBeSameAs(parts, "a press that began on what was there before is told by it");

        Show(view, Row(Paragraph(new TextSpan("none")), 2));
        StopsIn(view).ShouldBeEmpty();
        label.PressableParts.ShouldBeNull();

        AgentBlockRow open = new(2, 3, TextBlockKind.Paragraph) { OpenLink = (_, _) => { } };
        Show(view, Row(TwoLinks, 4));
        Show(view, open);
        StopsIn(view).ShouldBeEmpty("a view used again for a block that streams");
    }

    [Theory]
    [InlineData(TextBlockKind.Heading)]
    [InlineData(TextBlockKind.ListItem)]
    public void Links_in_every_kind_of_words_can_be_pressed(TextBlockKind kind) =>
        StopsIn(Show(new ReplyBlockView(kind), Row(TwoLinks with { Kind = kind, Level = kind == TextBlockKind.Heading ? 1 : 0, Marker = "•" }))).Length.ShouldBe(2);

    private static TextBlock Table(params TextSpan[][][] rows) => new(TextBlockKind.Table, [new TextSpan("source")])
    {
        Table = new TextTable([ColumnAlignment.None, ColumnAlignment.None], [new TableCell([new TextSpan("A")]), new TableCell([new TextSpan("B")])], [.. rows.Select(row => (IReadOnlyList<TableCell>)[.. row.Select(cell => new TableCell(cell))])]),
    };

    private static TextSpan[] Words(string text) => [new TextSpan(text)];

    private static TextSpan[] Linked(string text) => [new TextSpan("to "), new TextSpan(text, Link: new TextLink("https://x.example/" + text, "x.example"))];

    [Fact]
    public void A_tables_links_are_stops_cell_after_cell()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), Row(Table([Linked("1"), Linked("2")], [Words("-"), Words("-")], [Words("-"), Linked("3")])));

        ReplyTable table = view.Table!;
        TextOf(table.CellsOf(1)[0]).ShouldBe("to 1");
        LinkStops[] stops = [.. LaidOut.ReadOrder(table).OfType<LinkStops>().Where(IsShown)];
        stops.SelectMany(stop => stop.Shown).Select(SemanticProperties.GetDescription).ShouldBe(["1", "2", "3"]);
        stops.Select(stop => stop.Frame).ShouldBe([table.CellsOf(1)[0].Frame, table.CellsOf(1)[1].Frame, table.CellsOf(3)[1].Frame], "beside each other in a row, whichever line their links are on");
        View[] order = [.. LaidOut.ReadOrder(table)];
        Array.IndexOf(order, stops[0]).ShouldBe(Array.IndexOf(order, table.CellsOf(1)[0]) + 1, "a screen reader comes to the link after its cell");

        stops[2].Shown.Single().ActivateFromKeyboard();
        _opened.Single().Text.ShouldBe("3");
    }

    /// <summary>The scroller round a table passes the keyboard on to the links in it, and is passed by without any.</summary>
    [Fact]
    public void A_table_lets_the_keyboard_in_only_while_it_has_links()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), Row(Table([Linked("1"), Words("-")])));
        IHoldsStops scroller = view.OfType<ReplyTableFrame>().Single().Content.ShouldBeAssignableTo<IHoldsStops>()!;
        scroller.HoldsStops.ShouldBeTrue();

        Show(view, Row(Table([Words("-"), Words("-")]), 1));
        scroller.HoldsStops.ShouldBeFalse();

        Show(view, Row(Table([Linked("1"), Words("-")]), 2));
        view.BindingContext = null;
        scroller.HoldsStops.ShouldBeFalse();
    }

    /// <summary>A long table has views only for the rows near what is shown: Tab must still find its next link, and the one before.</summary>
    [Fact]
    public void The_next_link_of_a_long_table_has_a_view_however_far_it_is()
    {
        TextSpan[][][] rows = [.. Enumerable.Range(1, 200).Select(row => new[] { row is 5 or 100 or 199 ? Linked($"{row}") : Words("-"), Words("-") })];
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), Row(Table(rows)));
        double height = view.Frame.Height / 201;

        view.ShowPart(20 * height, 30 * height);

        view.Table!.ShownRows.ShouldContain(5);
        view.Table.ShownRows.ShouldContain(100);
        view.Table.ShownRows.ShouldNotContain(199);
        view.Table.ShownRows.Count.ShouldBeLessThan(18);
        LaidOut.ReadOrder(view.Table).OfType<LinkStops>().Where(IsShown).SelectMany(stop => stop.Shown).Select(SemanticProperties.GetDescription).ShouldBe(["5", "100"]);
    }

    [Fact]
    public void A_row_whose_link_has_the_focus_keeps_its_views()
    {
        TextSpan[][][] rows = [.. Enumerable.Range(1, 200).Select(row => new[] { row < 10 ? Linked($"{row}") : Words("-"), Words("-") })];
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), Row(Table(rows)));
        double height = view.Frame.Height / 201;
        view.ShowPart(0, 10 * height);
        ContentButton second = StopsIn(view).Single(stop => SemanticProperties.GetDescription(stop) == "2");
        Focus(second);

        view.ShowPart(100 * height, 110 * height);

        view.Table!.ShownRows.ShouldContain(2);
        IsShown(second).ShouldBeTrue();
        second.SetKeyboardFocus(false);
        view.ShowPart(101 * height, 111 * height);
        view.Table.ShownRows.ShouldNotContain(2);
    }

    /// <summary>What a cell is measured with says what the cell shows: a link's address takes no room in its column.</summary>
    [Fact]
    public void A_column_is_as_wide_as_the_words_of_its_links()
    {
        AgentBlockRow pressed = Row(Table([Linked("1"), Words("-")]));
        AgentBlockRow text = new(2, 0, pressed.Block!);

        Show(new ReplyBlockView(TextBlockKind.Table), pressed);
        Show(new ReplyBlockView(TextBlockKind.Table), text);

        pressed.TableLayout!.Widths[0].ShouldBeLessThan(text.TableLayout!.Widths[0]);
    }

    /// <summary>The header is measured by itself, and so is each cell where the platform can't say how high a column's lines are.</summary>
    [Fact]
    public void A_header_and_a_wrapped_cell_are_as_large_as_the_words_of_their_links()
    {
        TextBlock linked = Table([Linked("one"), Words("-")]);
        linked = linked with { Table = linked.Table! with { Header = [new TableCell(Linked("a header")), new TableCell(Words("B"))] } };
        TextBlock words = Table([Words("to one"), Words("-")]);
        words = words with { Table = words.Table! with { Header = [new TableCell(Words("to a header")), new TableCell(Words("B"))] } };
        AgentBlockRow pressed = Row(linked);
        AgentBlockRow plain = Row(words);

        Show(new ReplyBlockView(TextBlockKind.Table), pressed, 90);
        Show(new ReplyBlockView(TextBlockKind.Table), plain, 90);

        pressed.TableLayout!.Widths.ShouldBe(plain.TableLayout!.Widths);
        pressed.TableLayout.Height.ShouldBe(plain.TableLayout.Height);
    }

    [Fact]
    public void A_link_is_in_the_colour_of_links_code_or_not()
    {
        Label label = TextIn(Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(TwoLinks)));

        label.Resources = new ResourceDictionary { ["Color.Link"] = Colors.Lime, ["Color.Accent"] = Colors.Red };

        label.FormattedText!.Spans.Where(span => Equals(span.TextColor, Colors.Lime)).Select(span => span.Text).ShouldBe(["the ", "plan", "notes"]);
    }

    /// <summary>DELTA-2026-12-27-tool-rows: blue is for what can be pressed.</summary>
    [Fact]
    public void Code_in_a_sentence_is_in_the_ink_of_titles()
    {
        TextBlock block = new(TextBlockKind.Paragraph, [new TextSpan("Run "), new TextSpan("make check", SpanStyle.Code), new TextSpan(" first.")]);
        Label label = TextIn(Show(new ReplyBlockView(TextBlockKind.Paragraph), Row(block)));

        label.Resources = new ResourceDictionary { ["Color.TitleInk"] = Colors.Lime, ["Color.Accent"] = Colors.Red };

        label.FormattedText!.Spans.Where(span => Equals(span.TextColor, Colors.Lime)).Select(span => span.Text).ShouldBe(["make check"]);
        label.FormattedText.Spans.ShouldAllBe(span => !Equals(span.TextColor, Colors.Red));
    }
}
