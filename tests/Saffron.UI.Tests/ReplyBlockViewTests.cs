using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0041, stream B: a reply's blocks as they are drawn (AC-9, AC-9a, AC-10, AC-14).</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ReplyBlockViewTests : IDisposable
{
    private const double Width = 800;
    private const double Edge = Metrics.Transcript.PaddingHorizontal;
    private const double Step = Metrics.Transcript.ListIndent;
    private const string Source = "| State | Means |\n|---|---|\n| on | runs |";

    private static readonly TextContainer Item = TextContainer.ListItem;
    private static readonly TextContainer Quote = TextContainer.Quote;
    private static readonly TextLink Link = new("https://example.test/a", "example.test", Title: "T");
    private static readonly KeyChord Left = new(KeyModifiers.None, KeyboardStop.Left);
    private static readonly KeyChord Right = new(KeyModifiers.None, KeyboardStop.Right);

    public void Dispose() => KeyboardStop.Reset();

    public static TheoryData<TextSpan[], string> Spans => new()
    {
        { [new TextSpan("the ", Link: Link), new TextSpan("plan", SpanStyle.Strong, Link), new TextSpan(".")], "the plan (https://example.test/a \"T\")." },
        { [new TextSpan("https://example.test/a", Link: Link with { Title = null })], "https://example.test/a" },
        { [new TextSpan("plan", Link: Link with { Title = null })], "plan (https://example.test/a)" },
        { [new TextSpan("https://good.test/?u=https://example.test/a", Link: Link with { Title = null })], "https://good.test/?u=https://example.test/a (https://example.test/a)" },
        { [new TextSpan("a", SpanStyle.Strikethrough), new TextSpan("b")], "ab" },
    };

    [Theory]
    [MemberData(nameof(Spans))]
    public void A_link_is_its_text_and_its_address_and_nothing_is_left_out(TextSpan[] spans, string text) =>
        TextOf(TextIn(Shown(new TextBlock(TextBlockKind.Paragraph, spans)))).ShouldBe(text);

    /// <summary>Feature 0047, DQ-344 and DQ-368: "Image:" and an address in brackets are quieter than the reply's own words, and still no link.</summary>
    [Fact]
    public void What_saffron_put_beside_the_words_is_quieter()
    {
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Image: ", SpanStyle.Quiet), new TextSpan("plan", Link: Link with { Title = null }), new TextSpan(" x")]));
        view.Resources = new ResourceDictionary { ["Color.TextSecondary"] = Colors.Olive };

        TextIn(view).FormattedText!.Spans.Select(span => (span.Text, Equals(span.TextColor, Colors.Olive), span.TextDecorations))
            .ShouldBe([("Image: ", true, TextDecorations.None), ("plan", false, TextDecorations.None), (" (https://example.test/a)", true, TextDecorations.None), (" x", false, TextDecorations.None)]);
    }

    private static readonly TextSpan Address = new(" (https://example.test/a)", SpanStyle.Quiet | SpanStyle.Code);

    /// <summary>An image's address is after it already (AC-3): where links can't be opened it isn't there twice.</summary>
    [Fact]
    public void An_images_address_is_there_once()
    {
        TextLink image = Link with { Title = null };

        TextOf(TextIn(Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Image: ", SpanStyle.Quiet), new TextSpan("a cat", Link: image), Address, new TextSpan(" x")]))))
            .ShouldBe("Image: a cat (https://example.test/a) x");
        TextOf(TextIn(Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Image: ", SpanStyle.Quiet), new TextSpan("a cat", Link: Link), Address]))))
            .ShouldBe("Image: a cat (\"T\") (https://example.test/a)", "its title is still told");
    }

    /// <summary>DQ-515: in Geist Mono 12, quieter, and no link: only the words are underlined.</summary>
    [Fact]
    public void An_images_address_is_quiet_literal_text_after_its_link()
    {
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Image: ", SpanStyle.Quiet), new TextSpan("plan", Link: Link), Address]));
        view.Resources = new ResourceDictionary { ["Color.TextSecondary"] = Colors.Olive };

        Span address = TextIn(view).FormattedText!.Spans[^1];
        (address.Text, address.FontFamily, address.FontSize, address.TextColor, address.TextDecorations).ShouldBe((Address.Text, Fonts.GeistMono400, 12, Colors.Olive, TextDecorations.None));
        ReplyText.LinksIn([new TextSpan("plan", Link: Link), Address]).Single().Text.ShouldBe("plan");
    }

    /// <summary>DQ-361, DQ-364, DQ-366: border-color can hardly be seen in flexoki; the lines between a table's rows keep it.</summary>
    [Fact]
    public void A_quotes_bar_a_rule_and_the_line_under_a_header_are_one_colour()
    {
        ResourceDictionary roles = new() { ["Color.ReplyLine"] = Colors.Olive, ["Color.BorderColor"] = Colors.Navy };
        ReplyBlockView quote = Shown(Paragraph("p", Quote, Quote));
        ReplyBlockView rule = Shown(new TextBlock(TextBlockKind.Rule, [new TextSpan("---")]));
        ReplyBlockView table = Shown(Table());
        table.ShowPart(0, table.Frame.Height);
        LayOut(table);
        (quote.Resources, rule.Resources, table.Resources) = (roles, roles, roles);

        quote.OfType<BoxView>().Select(bar => bar.Color).ShouldBe([Colors.Olive, Colors.Olive]);
        rule.OfType<BoxView>().Single().Color.ShouldBe(Colors.Olive);
        table.Table!.OfType<BoxView>().Where(line => line.IsVisible).OrderBy(line => line.Frame.Y).Select(line => line.Color).ShouldBe([Colors.Olive, Colors.Navy]);
    }

    [Fact]
    public void Struck_through_text_is_struck_through()
    {
        Label label = TextIn(Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a", SpanStyle.Strikethrough | SpanStyle.Strong), new TextSpan("b")])));

        label.FormattedText!.Spans.Select(span => span.TextDecorations).ShouldBe([TextDecorations.Strikethrough, TextDecorations.None]);
        label.FormattedText.Spans[0].FontFamily.ShouldBe(Fonts.Geist600);
    }

    [Fact]
    public void A_block_starts_after_what_it_sits_in_and_a_view_used_again_forgets_it()
    {
        ReplyBlockView view = Shown(ListItem("•", Item, Item));
        TextIn(view).Frame.X.ShouldBe(Edge + (2 * Step));
        Marker(view).Frame.X.ShouldBe(Edge + Step);

        Show(view, new AgentBlockRow(2, 1, ListItem("•", Item)));
        TextIn(view).Frame.X.ShouldBe(Edge + Step);
        Marker(view).Frame.X.ShouldBe(Edge);

        Show(view, new AgentBlockRow(2, 2, ListItem("•")));
        Marker(view).Frame.X.ShouldBe(Edge, "never to the left of its column");

        Show(view, new AgentBlockRow(2, 3, TextBlockKind.ListItem));
        TextIn(view).Frame.X.ShouldBe(Edge, "an open block is plain text, its marker among it");

        TextIn(Shown(Paragraph("p", Quote, Item))).Frame.X.ShouldBe(Edge + Metrics.Reply.QuoteStep + Step);
        TextIn(Shown(Paragraph("p"))).Frame.X.ShouldBe(Edge);
    }

    [Fact]
    public void A_long_number_moves_its_words_not_its_list()
    {
        ReplyBlockView view = Shown(ListItem("1000.", Item));

        Marker(view).Frame.X.ShouldBe(Edge);
        TextIn(view).Frame.X.ShouldBe(Edge + (5 * LaidOut.CharacterWidth) + Metrics.Reply.MarkerGap);
    }

    [Fact]
    public void A_quote_has_a_bar_for_each_level_and_it_goes_on_to_a_row_that_shares_it()
    {
        AgentBlockRow row = new(2, 0, Paragraph("q", Quote, Quote)) { JoinsNext = 1 };
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), row);
        double height = view.Frame.Height;
        double gap = TranscriptRowTemplate.GapUnder(TextBlockKind.Paragraph);

        Bars(view).Select(bar => bar.Frame).ShouldBe(
            [new Rect(Edge, 0, Metrics.Reply.QuoteBar, height), new Rect(Edge + Metrics.Reply.QuoteStep, 0, Metrics.Reply.QuoteBar, height - gap)]);

        row.JoinsNext = 2;
        LayOut(view);
        view.Frame.Height.ShouldBe(height);
        Bars(view).ShouldAllBe(bar => bar.Frame.Height == height);

        Show(view, new AgentBlockRow(2, 1, Paragraph("p")));
        Bars(view).ShouldBeEmpty();
    }

    /// <summary>A list item's own gap is small: the block a list ends before keeps the ordinary one, and a quote round both is still one.</summary>
    [Fact]
    public void A_block_after_a_list_starts_after_the_ordinary_gap()
    {
        double plain = Shown(Paragraph("q", Quote, Quote)).Frame.Height;
        const double Above = Metrics.Transcript.RowGap - Metrics.Transcript.ListItemGap;
        AgentBlockRow row = new(2, 1, Paragraph("q", Quote, Quote)) { EndsList = true, JoinsPrevious = 1 };
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Paragraph), row);
        double gap = TranscriptRowTemplate.GapUnder(TextBlockKind.Paragraph);

        view.Frame.Height.ShouldBe(plain + Above);
        TextIn(view).Frame.Y.ShouldBe(Above);
        Bars(view).Select(bar => (bar.Frame.Top, bar.Frame.Bottom)).ShouldBe([(0, plain + Above - gap), (Above, plain + Above - gap)]);

        row.EndsList = false;
        LayOut(view);
        view.Frame.Height.ShouldBe(plain);
        TextIn(view).Frame.Y.ShouldBe(0);
    }

    /// <summary>An open block is taken to end the list; that it goes on is known as it closes, when the row is on screen.</summary>
    [Fact]
    public void A_row_on_screen_is_measured_again_when_its_list_turns_out_to_go_on()
    {
        AgentBlockRow row = new(2, 1, Paragraph("q")) { EndsList = true };
        ReplyBlockView view = Show(ViewFor(row), row);
        int asked = LaidOut.MeasuresAsked(view);

        row.EndsList = false;

        LaidOut.MeasuresAsked(view).ShouldBe(asked + 1);
    }

    [Fact]
    public void A_table_after_a_list_shows_the_rows_that_are_in_view()
    {
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), new AgentBlockRow(2, 1, LongTable(10)) { EndsList = true });

        view.ShowPart(0, Metrics.Transcript.RowGap - Metrics.Transcript.ListItemGap);

        view.Table!.ShownRows.ShouldBeEmpty("only the space over it is in view");
    }

    [Theory]
    [InlineData("•", true, "☑", "words", "Done")]
    [InlineData("•", false, "☐", "words", "Not done")]
    [InlineData("3.", true, "3.", "☑ words", "Done")]
    [InlineData("•", null, "•", "words", null)]
    public void A_task_is_a_mark_in_the_text(string marker, bool? isDone, string mark, string text, string? said)
    {
        ReplyBlockView view = Shown(ListItem(marker, Item) with { IsDone = isDone });

        Marker(view).Text.ShouldBe(mark);
        TextOf(TextIn(view)).ShouldBe(text);
        SemanticProperties.GetDescription(Marker(view)).ShouldBe(said);
    }

    [Fact]
    public void A_rule_is_a_short_line_with_no_words()
    {
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Rule, [new TextSpan("---")]));

        BoxView line = view.OfType<BoxView>().Single(box => box.IsVisible);
        line.Frame.Width.ShouldBe(Metrics.Reply.RuleWidth);
        line.Frame.Height.ShouldBe(Metrics.Reply.RuleLine);
        view.OfType<Label>().ShouldAllBe(label => !label.IsVisible);
    }

    [Fact]
    public void Code_says_what_it_is_written_in_when_the_reply_does()
    {
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Code, [new TextSpan("npm ci")], Marker: "sh"));
        view.OfType<Label>().Where(label => label.IsVisible).Select(TextOf).ShouldBe(["sh", "npm ci"]);

        Show(view, new AgentBlockRow(2, 1, new TextBlock(TextBlockKind.Code, [new TextSpan("x")])));
        view.OfType<Label>().Where(label => label.IsVisible).Select(TextOf).ShouldBe(["x"]);
    }

    [Theory]
    [InlineData(1, TextStyles.ReplyHeading1, SemanticHeadingLevel.Level1)]
    [InlineData(2, TextStyles.ReplyHeading2, SemanticHeadingLevel.Level2)]
    [InlineData(3, TextStyles.ThreadHeading, SemanticHeadingLevel.Level3)]
    [InlineData(6, TextStyles.ThreadHeading, SemanticHeadingLevel.Level6)]
    public void A_heading_has_the_size_and_the_level_the_reply_gave_it(int level, string style, SemanticHeadingLevel said)
    {
        ReplyBlockView view = Shown(Heading(level));

        TextIn(view).ShouldSatisfyAllConditions(
            _ => StyleOf(view).ShouldBe(style),
            text => SemanticProperties.GetHeadingLevel(text).ShouldBe(said),
            text => text.FormattedText!.Spans.Single(span => span.Text == "code").FontSize.ShouldBe(Metrics.Reply.CodeSizeInHeading(level)));
    }

    /// <summary>A view used again must not say or draw the last heading's level while the next one streams.</summary>
    [Fact]
    public void A_heading_still_open_has_no_level_and_the_size_of_the_thread()
    {
        AgentBlockRow open = new(2, 1, TextBlockKind.Heading);
        TranscriptRowTemplate.Instance.KeyOf(open).ShouldBe(TranscriptRowTemplate.Instance.KeyOf(new AgentBlockRow(2, 0, Heading(3))));
        ReplyBlockView view = Shown(Heading(3));

        Show(view, open);

        StyleOf(view).ShouldBe(TextStyles.ThreadHeading);
        SemanticProperties.GetHeadingLevel(TextIn(view)).ShouldBe(SemanticHeadingLevel.None);
    }

    /// <summary>
    /// D-31: a label given another style is measured at its new line height with its old font, so a view has one style from the start: it is used again only for
    /// rows of the same one.
    /// </summary>
    [Fact]
    public void A_headings_view_is_made_in_its_size_and_never_changes_it()
    {
        AgentBlockRow[] rows = [new(2, 9, TextBlockKind.Heading), .. Enumerable.Range(1, 6).Select(level => new AgentBlockRow(2, level, Heading(level)))];
        string[] expected = [TextStyles.ThreadHeading, TextStyles.ReplyHeading1, TextStyles.ReplyHeading2, .. Enumerable.Repeat(TextStyles.ThreadHeading, 4)];

        for (int index = 0; index < rows.Length; index++)
        {
            ReplyBlockView view = ViewFor(rows[index]);
            StyleOf(view).ShouldBe(expected[index]);
            object key = TranscriptRowTemplate.Instance.KeyOf(rows[index]);
            foreach (AgentBlockRow row in rows.Where(row => TranscriptRowTemplate.Instance.KeyOf(row).Equals(key)))
            {
                StyleOf(Show(view, row)).ShouldBe(expected[index]);
            }
        }
    }

    /// <summary>D-24: an address or a path longer than the thread is wide wraps inside itself, with no hyphen of ours in it.</summary>
    [Theory]
    [InlineData(TextBlockKind.Paragraph)]
    [InlineData(TextBlockKind.ListItem)]
    [InlineData(TextBlockKind.Code)]
    public void A_long_word_wraps_inside_itself_and_gains_no_hyphen(TextBlockKind kind)
    {
        Label text = TextIn(Shown(new TextBlock(kind, [new TextSpan(new string('a', 500))])));

        text.LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
        text.StyleClass.ShouldContain(ControlClasses.NoHyphens);
    }

    [Fact]
    public void Emphasis_is_in_italics_and_nothing_else_is()
    {
        Label label = TextIn(Shown(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a", SpanStyle.Emphasis), new TextSpan("b", SpanStyle.Strong), new TextSpan("c")])));

        label.FormattedText!.Spans.Select(span => span.FontAttributes.HasFlag(FontAttributes.Italic)).ShouldBe([true, false, false]);
    }

    /// <summary>AC-9a: what a card and a button have, no form of a reply has.</summary>
    [Theory]
    [InlineData(TextBlockKind.Paragraph)]
    [InlineData(TextBlockKind.Heading)]
    [InlineData(TextBlockKind.ListItem)]
    [InlineData(TextBlockKind.Code)]
    [InlineData(TextBlockKind.Rule)]
    [InlineData(TextBlockKind.Table)]
    public void No_block_has_an_edge_an_icon_or_anything_to_press(TextBlockKind kind)
    {
        ReplyBlockView view = Shown(kind == TextBlockKind.Table ? Table() : new TextBlock(kind, [new TextSpan("Allow")], Level: 1, Marker: "•") { Within = [Quote] });
        IVisualTreeElement[] parts = [.. ((IVisualTreeElement)view).GetVisualTreeDescendants()];

        parts.OfType<Border>().ShouldAllBe(border => border.StrokeThickness == 0 && border.BackgroundColor == null);
        parts.OfType<View>().ShouldAllBe(part => part is Label || part is BoxView || part is Layout || part is ReplyTableFrame || part is ScrollView);
    }

    [Fact]
    public void A_table_still_open_and_one_without_cells_are_their_source()
    {
        AgentBlockRow row = new(2, 0, TextBlockKind.Table);
        row.Append(Source);
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), row);
        TextOf(TextIn(view)).ShouldBe(Source);

        Show(view, new AgentBlockRow(2, 1, Table() with { Table = null }));
        TextIn(view).IsVisible.ShouldBeTrue();
        TextOf(TextIn(view)).ShouldBe(Source);

        Show(view, new AgentBlockRow(2, 2, Table()));
        TextIn(view).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_tables_cells_are_read_with_their_column_and_only_it_is_a_stop()
    {
        ReplyBlockView view = Shown(Table());
        view.ShowPart(0, 1000);
        LayOut(view);

        ReplyTable table = view.Table!;
        table.ShownRows.Order().ShouldBe([0, 1]);
        table.CellsOf(0).Select(TextOf).ShouldBe(["State", "Means"]);
        table.CellsOf(1).Select(TextOf).ShouldBe(["on", "runs"]);
        table.CellsOf(1).Select(SemanticProperties.GetDescription).ShouldBe(["State", "Means"]);
        table.CellsOf(1).Select(cell => cell.HorizontalTextAlignment).ShouldBe([TextAlignment.Start, TextAlignment.End]);
        table.CellsOf(1).ShouldAllBe(cell => cell.StyleClass.Contains(ControlClasses.NoStop));
        table.CellsOf(1)[1].Frame.X.ShouldBeGreaterThan(table.CellsOf(1)[0].Frame.Right);
        table.CellsOf(1)[0].Frame.Y.ShouldBeGreaterThan(table.CellsOf(0)[0].Frame.Bottom);

        ReplyTableFrame frame = view.OfType<ReplyTableFrame>().Single();
        KeyboardStop.GetIsRead(frame).ShouldBeTrue();
        SemanticProperties.GetDescription(frame).ShouldBe("Table, 2 columns, 1 row: State, Means");
    }

    [Fact]
    public void A_tables_name_is_cut()
    {
        TextTable table = new([ColumnAlignment.None], [new TableCell([new TextSpan(new string('a', 500))])], []);

        ReplyTableFrame.NameOf(table).ShouldStartWith("Table, 1 column, 0 rows: aaa");
        ReplyTableFrame.NameOf(table).Length.ShouldBe(200);
    }

    [Fact]
    public void A_cell_says_no_more_of_a_long_column_name_than_the_table_does()
    {
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Table, [new TextSpan("source")]) { Table = new TextTable([ColumnAlignment.None], [Cell(new string('a', 500))], [[Cell("b")]]) });

        view.ShowPart(0, 5000);

        SemanticProperties.GetDescription(view.Table!.CellsOf(1)[0]).ShouldBe(new string('a', 199) + "…");
    }

    /// <summary>Views are used again: none keeps what it showed, nor do the labels that measure.</summary>
    [Fact]
    public void A_view_let_go_keeps_nothing_of_the_table()
    {
        ReplyBlockView view = Shown(Table());
        view.ShowPart(0, 5000);

        view.BindingContext = null;

        Label[] labels = [.. ((IVisualTreeElement)view.Table!).GetVisualTreeDescendants().OfType<Label>()];
        labels.Length.ShouldBeGreaterThan(4);
        view.Table!.ShownRows.ShouldBeEmpty();
        view.OfType<ReplyTableFrame>().Single().ShouldSatisfyAllConditions(frame => SemanticProperties.GetDescription(frame).ShouldBeEmpty());
        labels.ShouldAllBe(label => TextOf(label).Length == 0 && SemanticProperties.GetDescription(label) == null);
    }

    /// <summary>The same for the labels of every other kind of block, closed or still open: words, marker, language, and what a task says of its box.</summary>
    [Theory]
    [InlineData(TextBlockKind.Paragraph)]
    [InlineData(TextBlockKind.Heading)]
    [InlineData(TextBlockKind.ListItem)]
    [InlineData(TextBlockKind.Code)]
    [InlineData(TextBlockKind.Table)]
    public void A_view_let_go_keeps_nothing_of_its_block(TextBlockKind kind)
    {
        AgentBlockRow open = new(2, 1, kind);
        open.Append("still streaming");
        TextBlock closed = new(kind, [new TextSpan("plain "), new TextSpan("strong", SpanStyle.Strong)], Level: kind == TextBlockKind.Heading ? 1 : 0, Marker: "sh")
        {
            IsDone = kind == TextBlockKind.ListItem ? true : null,
        };

        foreach (AgentBlockRow row in new[] { new AgentBlockRow(2, 0, closed), open })
        {
            ReplyBlockView view = Show(new ReplyBlockView(kind), row);
            Label[] labels = [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>()];
            labels.ShouldContain(label => TextOf(label).Length > 0);

            view.BindingContext = null;

            labels.ShouldAllBe(label => TextOf(label).Length == 0 && string.IsNullOrEmpty(SemanticProperties.GetDescription(label)));
        }
    }

    /// <summary>A view used again measures the next table's words, not what is left of the last one's; the same for a table in a room of another width.</summary>
    [Fact]
    public void The_next_table_and_the_next_width_are_measured_from_their_own_words()
    {
        TextBlock first = TableOf(3, "a", new string('b', 30));
        TextBlock second = TableOf(3, new string('c', 200), "d");
        AgentBlockRow alone = new(2, 0, second);
        Show(ViewFor(alone), alone);
        AgentBlockRow after = new(2, 1, second);
        ReplyBlockView view = Shown(first);

        Show(view, after);

        HeightsOf(after).ShouldBe(HeightsOf(alone));
        after.TableLayout!.Widths.ShouldBe(alone.TableLayout!.Widths);

        LayOut(view, Width / 2);
        AgentBlockRow narrow = new(2, 2, second);
        ReplyBlockView other = ViewFor(narrow);
        other.BindingContext = narrow;
        LayOut(other, Width / 2);
        HeightsOf(after).ShouldBe(HeightsOf(narrow));
        after.TableLayout.Widths.ShouldBe(narrow.TableLayout!.Widths);
        after.TableLayout.Height.ShouldBeGreaterThan(alone.TableLayout.Height);
    }

    /// <summary>A column is measured as one text: the platform says how high each line is, and the rows are as high as that.</summary>
    [Fact]
    public void A_tables_rows_are_as_high_as_the_platform_says_their_lines_are()
    {
        AgentBlockRow row = new(2, 0, LongTable(4));
        ReplyBlockView view = ViewFor(row);
        LaidOut.Attach(view, lineHeights: (_, _) => [20, 50, 20, 30]);

        Show(view, row);

        HeightsOf(row).ShouldBe([LaidOut.LineHeight + Extra, 20 + Extra, 50 + Extra, 20 + Extra, 30 + Extra]);
    }

    /// <summary>A cell with a break of its own is more than one line of its column, so whose line is whose isn't known: each cell is measured by itself.</summary>
    [Fact]
    public void Heights_that_dont_match_the_rows_are_not_used()
    {
        AgentBlockRow row = new(2, 0, TableOf(3, "one\ntwo"));
        ReplyBlockView view = ViewFor(row);
        LaidOut.Attach(view, lineHeights: (label, _) => [.. Enumerable.Repeat(90d, TextOf(label).Split('\n').Length)]);

        Show(view, row);

        HeightsOf(row).ShouldBe([LaidOut.LineHeight + Extra, .. Enumerable.Repeat((2 * LaidOut.LineHeight) + Extra, 3)]);
    }

    /// <summary>D-22: a table is worked out once for its row, whichever view shows it, and no label that measured keeps its text.</summary>
    [Fact]
    public void A_table_that_comes_back_is_not_worked_out_again()
    {
        AgentBlockRow row = new(2, 0, Table());
        Show(new ReplyBlockView(TextBlockKind.Table), row);
        ReplyTableLayout layout = row.TableLayout.ShouldNotBeNull();
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), row);

        row.TableLayout.ShouldBeSameAs(layout);
        view.ShowPart(0, 5000);
        view.Table!.OfType<Label>().Where(label => !label.IsVisible).ShouldAllBe(label => TextOf(label).Length == 0);
    }

    /// <summary>AC-14: what measures is no part of the table for a screen reader.</summary>
    [Fact]
    public void Only_a_tables_cells_are_shown()
    {
        ReplyBlockView view = Shown(Table());
        view.ShowPart(0, 5000);

        view.Table!.OfType<Label>().Where(label => label.IsVisible).ShouldBe([.. view.Table!.CellsOf(0), .. view.Table.CellsOf(1)], ignoreOrder: true);
    }

    /// <summary>D-28: a table not measured yet is taken to be as high as its rows, and one that was is as high as it was.</summary>
    [Fact]
    public void A_tables_height_is_guessed_from_its_rows_until_it_is_known()
    {
        AgentBlockRow row = new(2, 0, LongTable(200));
        double gap = TranscriptRowTemplate.GapUnder(TextBlockKind.Table);

        TranscriptRowTemplate.Instance.GuessHeight(row).ShouldBe((201 * Metrics.ReplyTable.RowGuess) + gap);
        Show(new ReplyBlockView(TextBlockKind.Table), row);
        TranscriptRowTemplate.Instance.GuessHeight(row).ShouldBe(row.TableLayout!.Height + gap);
        TranscriptRowTemplate.Instance.GuessHeight(new AgentBlockRow(2, 1, Heading(1))).ShouldBeNull();
    }

    /// <summary>AC-14: rows take the views of rows that went, and are still read from the first to the last.</summary>
    [Fact]
    public void A_long_tables_rows_are_read_in_order_whichever_way_they_came()
    {
        ReplyBlockView view = Shown(LongTable(200));

        foreach (double top in new[] { 3000d, 3300, 2800, 0, 200 })
        {
            view.ShowPart(top, top + 600);

            Label[] cells = [.. view.Table!.ShownRows.Order().SelectMany(view.Table.CellsOf)];
            cells.Length.ShouldBeGreaterThan(20);
            LaidOut.ReadOrder(view.Table).OfType<Label>().Where(cells.Contains).ShouldBe(cells);
        }
    }

    [Fact]
    public void A_centred_column_is_centred()
    {
        TextTable table = new([ColumnAlignment.Center, ColumnAlignment.Left], [Cell("a"), Cell("b")], [[Cell("c"), Cell("d")]]);
        ReplyBlockView view = Shown(new TextBlock(TextBlockKind.Table, [new TextSpan("source")]) { Table = table });
        view.ShowPart(0, 5000);

        view.Table!.CellsOf(1).Select(cell => cell.HorizontalTextAlignment).ShouldBe([TextAlignment.Center, TextAlignment.Start]);
    }

    [Fact]
    public void Only_a_wide_table_has_room_under_it_for_its_bar()
    {
        AgentBlockRow wide = new(2, 0, WideTable());
        AgentBlockRow narrow = new(2, 1, Table());
        double gap = TranscriptRowTemplate.GapUnder(TextBlockKind.Table);

        Show(new ReplyBlockView(TextBlockKind.Table), wide).Frame.Height.ShouldBe(wide.TableLayout!.Height + Metrics.ReplyTable.BarRoom + gap);
        Show(new ReplyBlockView(TextBlockKind.Table), narrow).Frame.Height.ShouldBe(narrow.TableLayout!.Height + gap);
    }

    /// <summary>A view used again for another table starts at that table's left.</summary>
    [Fact]
    public void The_next_table_starts_at_its_left()
    {
        ReplyBlockView view = Shown(WideTable());
        ScrollView scroller = (ScrollView)view.OfType<ReplyTableFrame>().Single().Content!;
        ((IScrollViewController)scroller).SetScrolledPosition(300, 0);
        List<double> asked = [];
        ((IScrollViewController)scroller).ScrollToRequested += (_, args) => asked.Add(args.ScrollX);

        Show(view, new AgentBlockRow(2, 1, WideTable()));

        asked.ShouldBe([0]);
    }

    [Fact]
    public void Ctrl_C_on_a_table_copies_its_source_and_no_other_key_is_taken_from_a_narrow_one()
    {
        List<string> copied = [];
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), new AgentBlockRow(2, 0, Table()) { CopyTable = (_, source) => copied.Add(source) });
        KeyboardStop.Offer(KeyboardStop.Copy).ShouldBeFalse("the focus is somewhere else");

        KeyboardStop.SetFocused(view.OfType<ReplyTableFrame>().Single(), true);

        KeyboardStop.Offer(KeyboardStop.Copy).ShouldBeTrue();
        copied.ShouldBe([Source]);
        KeyboardStop.Offer(Left).ShouldBeFalse();
        KeyboardStop.Offer(Right).ShouldBeFalse();
    }

    /// <summary>DQ-518: beside a table narrower than its row, 8 from the table's own edge, so that it never covers a header's word.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Copied_stands_beside_a_table_that_leaves_it_room(double lacks, bool isBeside)
    {
        AgentBlockRow row = new(2, 0, Table()) { IsCopied = true };
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), row);
        CopiedMark mark = view.OfType<CopiedMark>().Single();
        ReplyTableFrame frame = view.OfType<ReplyTableFrame>().Single();
        double around = view.Width - frame.Frame.Width;
        double table = row.TableLayout!.Width;

        LayOut(view, table + 8 + mark.Frame.Width - lacks + around);

        row.TableLayout.Width.ShouldBe(table, "as wide as its words");
        mark.Frame.X.ShouldBe(isBeside ? frame.Frame.X + table + 8 : frame.Frame.Right - 8 - mark.Frame.Width, 0.001);
        mark.Frame.Y.ShouldBe(frame.Frame.Y + 7);
    }

    /// <summary>Feature 0047, DQ-367 and G-S17: over the table at its top right where the table leaves no room, saying nothing of what was copied, and moving nothing.</summary>
    [Fact]
    public void Copied_lies_over_the_tables_corner_while_its_row_says_so()
    {
        AgentBlockRow row = new(2, 0, WideTable());
        ReplyBlockView view = Show(new ReplyBlockView(TextBlockKind.Table), row);
        double height = view.Frame.Height;
        view.OfType<CopiedMark>().ShouldBeEmpty("most tables are never copied");

        row.IsCopied = true;
        LayOut(view);

        CopiedMark mark = view.OfType<CopiedMark>().Single();
        (mark.IsVisible, mark.InputTransparent, ((Label)mark.Content!).Text).ShouldBe((true, true, "Copied"));
        Rect table = view.OfType<ReplyTableFrame>().Single().Frame;
        (table.Right - mark.Frame.Right, mark.Frame.Y - table.Y).ShouldBe((8, 7));
        view.Frame.Height.ShouldBe(height);
        AutomationProperties.GetIsInAccessibleTree(mark).ShouldBe(false, "the copy itself is announced");

        row.IsCopied = false;
        mark.IsVisible.ShouldBeFalse();

        // The row is as high as it was, so nobody else has the mark given its place.
        int asked = LaidOut.MeasuresAsked(view);
        row.IsCopied = true;
        LaidOut.MeasuresAsked(view).ShouldBeGreaterThan(asked);
        Show(view, new AgentBlockRow(2, 1, Table()));
        mark.IsVisible.ShouldBeFalse("another table has not been copied");
    }

    [Fact]
    public void Left_and_Right_scroll_a_wide_table_as_far_as_it_goes()
    {
        ReplyBlockView view = Shown(WideTable());
        ReplyTableFrame frame = view.OfType<ReplyTableFrame>().Single();
        ScrollView scroller = (ScrollView)frame.Content!;
        List<double> asked = [];
        ((IScrollViewController)scroller).ScrollToRequested += (_, args) => asked.Add(args.ScrollX);
        KeyboardStop.SetFocused(frame, true);

        KeyboardStop.Offer(Right).ShouldBeTrue();
        ((IScrollViewController)scroller).SetScrolledPosition(5000, 0);
        KeyboardStop.Offer(Right).ShouldBeTrue();
        ((IScrollViewController)scroller).SetScrolledPosition(30, 0);
        KeyboardStop.Offer(Left).ShouldBeTrue();

        asked.ShouldBe([Metrics.ReplyTable.SidewaysStep, (20 * Metrics.ReplyTable.SmallestColumn) - (Width - (2 * Edge)), 0]);
        frame.Frame.Width.ShouldBe(Width - (2 * Edge), "the thread itself never scrolls sideways");
    }

    [Fact]
    public void Only_the_rows_near_the_view_have_views_and_they_are_used_again()
    {
        ReplyBlockView view = Shown(LongTable(200));
        double height = view.Frame.Height;
        double row = height / 201;

        view.ShowPart(-500, 10 * row);
        LayOut(view);
        int views = view.Table!.Count;
        int first = view.Table.ShownRows.Count;
        view.ShowPart(100 * row, 110 * row);
        LayOut(view);

        first.ShouldBeLessThan(15);
        view.Table.ShownRows.Min().ShouldBeInRange(98, 101);
        view.Table.ShownRows.Count.ShouldBeLessThan(15);
        TextOf(view.Table.CellsOf(105)[0]).ShouldBe("row 105");
        view.Table.Count.ShouldBeLessThanOrEqualTo(views + 6, "views let go are taken again");
        view.Frame.Height.ShouldBe(height, "its height never depends on the part");

        view.ShowPart(5000 + height, 6000 + height);
        view.Table.ShownRows.ShouldBeEmpty();
    }

    private static TextBlock Paragraph(string text, params TextContainer[] within) => new(TextBlockKind.Paragraph, [new TextSpan(text)]) { Within = within };

    private static TextBlock ListItem(string marker, params TextContainer[] within) => new(TextBlockKind.ListItem, [new TextSpan("words")], Marker: marker) { Within = within };

    private static TextBlock Heading(int level) => new(TextBlockKind.Heading, [new TextSpan("Words and "), new TextSpan("code", SpanStyle.Code)], Level: level);

    /// <summary>Which of the thread's styles the block's text follows.</summary>
    private static string StyleOf(ReplyBlockView view)
    {
        foreach (string name in new[] { TextStyles.ReplyHeading1, TextStyles.ReplyHeading2, TextStyles.ThreadHeading })
        {
            view.Resources[name] = new Style(typeof(Label));
        }

        return view.Resources.Single(resource => ReferenceEquals(resource.Value, TextIn(view).Style)).Key;
    }

    private static TableCell Cell(string text) => new([new TextSpan(text)]);

    private static TextBlock Table() =>
        new(TextBlockKind.Table, [new TextSpan(Source)]) { Table = new TextTable([ColumnAlignment.None, ColumnAlignment.Right], [Cell("State"), Cell("Means")], [[Cell("on"), Cell("runs")]]) };

    private static TextBlock WideTable()
    {
        TableCell[] cells = [.. Enumerable.Repeat(Cell(new string('a', 100)), 20)];
        return new TextBlock(TextBlockKind.Table, [new TextSpan("source")]) { Table = new TextTable([.. Enumerable.Repeat(ColumnAlignment.None, 20)], cells, [cells]) };
    }

    internal static TextBlock LongTable(int rows) => new(TextBlockKind.Table, [new TextSpan("source")])
    {
        Table = new TextTable([ColumnAlignment.None], [Cell("Name")], [.. Enumerable.Range(1, rows).Select(row => (IReadOnlyList<TableCell>)[Cell($"row {row}")])]),
    };

    private static ReplyBlockView Shown(TextBlock block)
    {
        AgentBlockRow row = new(2, 0, block);
        return Show(ViewFor(row), row);
    }

    /// <summary>The view the thread makes for a row, or one it uses again.</summary>
    private static ReplyBlockView ViewFor(AgentBlockRow row) => (ReplyBlockView)TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));

    /// <summary>What a row of a table has over the height of its words.</summary>
    private const double Extra = (2 * Metrics.ReplyTable.CellPaddingVertical) + Metrics.ReplyTable.Line;

    private static double[] HeightsOf(AgentBlockRow table) => [.. Enumerable.Range(0, table.Block!.Table!.Rows.Count + 1).Select(table.TableLayout!.HeightOf)];

    private static TextBlock TableOf(int rows, params string[] cells) => new(TextBlockKind.Table, [new TextSpan("source")])
    {
        Table = new TextTable([.. cells.Select(_ => ColumnAlignment.None)], [.. cells.Select(_ => Cell("h"))], [.. Enumerable.Repeat((IReadOnlyList<TableCell>)[.. cells.Select(Cell)], rows)]),
    };

    private static ReplyBlockView Show(ReplyBlockView view, AgentBlockRow row)
    {
        view.BindingContext = row;
        LayOut(view);
        return view;
    }

    private static void LayOut(ReplyBlockView view, double width = Width)
    {
        LaidOut.Attach(view);
        double height = ((IView)view).Measure(width, double.PositiveInfinity).Height;
        ((IView)view).Arrange(new Rect(0, 0, width, height));
    }

    private static Label TextIn(ReplyBlockView view) => view.OfType<Label>().Last();

    private static Label Marker(ReplyBlockView view) => view.OfType<Label>().First();

    private static BoxView[] Bars(ReplyBlockView view) => [.. view.OfType<BoxView>().Where(bar => bar.IsVisible)];

    private static string TextOf(Label label) =>
        label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;
}
