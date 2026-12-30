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

/// <summary>Feature 0047, round G (DQ-344, DQ-369; G-S5 to G-S13): the site a link leads to, shown for the link under the pointer or with the keyboard, and for no other.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ReplyLinkSiteTests : IDisposable
{
    private const double Width = 800;
    private static readonly TextLink One = new("https://one.example/a", "one.example", Title: "github.com") { IsEncrypted = true };
    private static readonly TextLink Two = new("https://xn--mnchen-3ya.example:8443/b", "xn--mnchen-3ya.example", "m\u00fcnchen.example") { IsEncrypted = true, Port = 8443 };
    private static readonly TimeSpan Hover = TimeSpan.FromMilliseconds(TooltipPresenter.HoverDelayMilliseconds);

    private readonly Harness _harness = new();
    private readonly TooltipPresenter _tips;
    private readonly TooltipLayer _layer = new();
    private readonly List<TextLink> _pressed = [];

    // Held: a view knows its parent only as long as something else keeps it.
    private readonly List<object> _held = [];

    public ReplyLinkSiteTests()
    {
        _tips = new TooltipPresenter(_harness.Time, _harness.Ui, _harness.Keyboard);
        Tooltip.Presenter = _tips;
    }

    public void Dispose()
    {
        // A layer follows whichever presenter there is, also another test's.
        _layer.Handler = null;
        Tooltip.Presenter = null;
        KeyboardStop.Reset();
        _harness.Dispose();
    }

    private AgentBlockRow Row(TextBlock block, int index = 0) => new(2, index, block) { OpenLink = (link, _) => _pressed.Add(link) };

    // "a github.com and other": the first link's text is another site's name.
    private static TextBlock TwoLinks { get; } = new(TextBlockKind.Paragraph, [new TextSpan("a "), new TextSpan("github.com", Link: One), new TextSpan(" and "), new TextSpan("other", Link: Two)]);

    private ReplyBlockView Show(TextBlock block, ReplyBlockView? view = null)
    {
        if (view is null)
        {
            view = new ReplyBlockView(block.Kind);
            Grid holder = [view];
            _held.Add(holder);
        }

        view.BindingContext = Row(block);
        LayOut(view);
        return view;
    }

    private static void LayOut(ReplyBlockView view)
    {
        LaidOut.Attach(view);
        double height = ((IView)view).Measure(Width, double.PositiveInfinity).Height;
        ((IView)view).Arrange(new Rect(0, 0, Width, height));
        view.ShowPart(0, height);
        LaidOut.Attach(view);
        ((IView)view).Arrange(new Rect(0, 0, Width, height));
    }

    private static SelectableLabel TextIn(ReplyBlockView view) => view.OfType<SelectableLabel>().Last();

    private static ContentButton[] StopsIn(ReplyBlockView view) => [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<LinkStops>().SelectMany(stops => stops.Shown)];

    /// <summary>The pointer is over the character at <paramref name="index"/>.</summary>
    private static void Point(SelectableLabel label, int index)
    {
        IPressableParts parts = label.PressableParts.ShouldNotBeNull();
        parts.Over(parts.PartAt(index));
    }

    private string? Shown => _tips.Showing?.Text;

    [Fact]
    public void The_pointer_on_a_link_shows_its_site_and_nothing_else()
    {
        ReplyBlockView view = Show(TwoLinks);

        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);

        TooltipContent shown = _tips.Showing.ShouldNotBeNull();
        (shown.Text, shown.Keys, shown.IsLiteral).ShouldBe(("one.example", string.Empty, true));
        shown.Anchor.ShouldBeSameAs(StopsIn(view)[0], "under this link, not under the paragraph");
        shown.ToString().ShouldNotContain("example", Case.Insensitive, "a log or an exception must never hold it");
        _pressed.ShouldBeEmpty();
    }

    [Fact]
    public void Two_links_on_a_line_each_show_their_own()
    {
        SelectableLabel label = TextIn(Show(TwoLinks));
        Point(label, 4);
        _harness.Time.Advance(Hover);

        Point(label, 18);
        Shown.ShouldBeNull("the other link's isn't left while this one's is waited for");
        _harness.Time.Advance(Hover);
        Shown.ShouldBe("xn--mnchen-3ya.example:8443", "in ASCII, with its port: never the host in its own script");

        Point(label, 13);
        Shown.ShouldBeNull("between them there is no link");
        Point(label, 4);
        Point(label, -1);
        _harness.Time.Advance(Hover);
        Shown.ShouldBeNull("it left before the time was up");
    }

    [Fact]
    public void The_keyboard_on_a_link_shows_its_site_at_once_and_a_screen_reader_has_it_from_the_link()
    {
        ReplyBlockView view = Show(TwoLinks);
        ContentButton[] stops = StopsIn(view);
        stops.Select(SemanticProperties.GetHint).ShouldBe(["one.example", "xn--mnchen-3ya.example:8443"]);

        stops[1].KeyboardFocusVisible = true;
        Shown.ShouldBe("xn--mnchen-3ya.example:8443");

        stops[1].KeyboardFocusVisible = false;
        Shown.ShouldBeNull();
    }

    [Fact]
    public void A_link_in_a_tables_cell_shows_its_site_too()
    {
        ReplyBlockView view = Show(new TextBlock(TextBlockKind.Table, [new TextSpan("source")])
        {
            Table = new TextTable([ColumnAlignment.None], [new TableCell([new TextSpan("A")])], [[new TableCell([new TextSpan("one", Link: One)])], [new TableCell([new TextSpan("two", Link: Two)])]]),
        });

        Point(view.Table!.CellsOf(2)[0], 1);
        _harness.Time.Advance(Hover);
        Shown.ShouldBe("xn--mnchen-3ya.example:8443");

        StopsIn(view)[0].KeyboardFocusVisible = true;
        Shown.ShouldBe("one.example");
    }

    /// <summary>G-S11: an old site never stands over a new link, whether it shows already or is on its way.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_view_that_has_another_text_now_shows_no_site_of_before(bool isShown, bool byKeyboard)
    {
        ReplyBlockView view = Show(TwoLinks);
        Point(TextIn(view), 4);
        if (byKeyboard)
        {
            StopsIn(view)[0].KeyboardFocusVisible = true;
        }
        else if (isShown)
        {
            _harness.Time.Advance(Hover);
        }

        (Shown is not null).ShouldBe(isShown);
        IPressableParts before = TextIn(view).PressableParts!;

        // The same words in the same places, so that nothing moves: only the address is another.
        Show(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a "), new TextSpan("github.com", Link: Two), new TextSpan(" and "), new TextSpan("other", Link: One)]), view);

        Shown.ShouldBeNull();
        _harness.Time.Advance(Hover);
        Shown.ShouldBeNull("the wait was for the link that was there");
        before.Over(0);
        _harness.Time.Advance(Hover);
        Shown.ShouldBeNull("what the platform still says of the old text is of no link now");
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);
        Shown.ShouldBe("xn--mnchen-3ya.example:8443");
    }

    [Fact]
    public void A_view_let_go_keeps_no_site()
    {
        ReplyBlockView view = Show(TwoLinks);
        ContentButton[] stops = StopsIn(view);
        stops[0].KeyboardFocusVisible = true;

        view.BindingContext = null;

        Shown.ShouldBeNull();
        stops.ShouldAllBe(stop => Tooltip.GetText(stop).Length == 0 && SemanticProperties.GetHint(stop) == null);
    }

    /// <summary>G-S11: the link has gone from under the pointer. With the keyboard on it, the site goes with its link: the focus itself scrolls it into view.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Scrolling_takes_the_site_from_the_pointer_and_moves_it_with_the_keyboard(bool sideways)
    {
        ReplyBlockView view = Show(TwoLinks);
        ScrollView list = new() { Content = (View)view.Parent };
        _held.Add(list);
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);

        // A button the pointer was on before says only now that it left.
        _tips.PointerOver(new ContentButton(), false);
        Scroll(10);
        Shown.ShouldBeNull();
        _harness.Time.Advance(Hover);
        Shown.ShouldBeNull("nothing says that the pointer is still on the link");

        // Neither is it a hover that begins again for the link, when another control says only now that it was left.
        _tips.PointerOver(new ContentButton(), false);
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);
        Shown.ShouldBe("one.example", "the pointer moved on the link again");

        Scroll(20);
        Point(TextIn(view), 4);
        Scroll(30);
        _harness.Time.Advance(Hover);
        Shown.ShouldBeNull("the wait for it ended with the scroll");

        StopsIn(view)[0].KeyboardFocusVisible = true;
        int placed = 0;
        _tips.Changed += () => placed++;
        Scroll(40);
        (Shown, placed > 0).ShouldBe(("one.example", true));

        void Scroll(double to) => ((IScrollViewController)list).SetScrolledPosition(sideways ? to : 0, sideways ? 0 : to);
    }

    /// <summary>The site moves with a link the keyboard is on, but has nothing to stand beside while the link is scrolled out of view.</summary>
    [Fact]
    public void A_link_out_of_view_has_no_site_drawn()
    {
        ReplyBlockView view = Show(TwoLinks);
        ScrollView list = new() { Content = (View)view.Parent };
        Grid window = [list, _layer];
        _held.Add(window);
        LaidOut.Attach(window);
        _ = ((IView)window).Measure(Width, 100);
        ((IView)window).Arrange(new Rect(0, 0, Width, 100));
        StopsIn(view)[0].KeyboardFocusVisible = true;
        _layer.Surface.IsVisible.ShouldBeTrue();

        ((IScrollViewController)list).SetScrolledPosition(0, 400);
        (Shown, _layer.Surface.IsVisible).ShouldBe(("one.example", false));

        ((IScrollViewController)list).SetScrolledPosition(0, 0);
        _layer.Surface.IsVisible.ShouldBeTrue("it is back in view");
    }

    /// <summary>A site says where a link leads and never that it is safe: a known host, one in another script and one that isn't encrypted are drawn alike (infosec, round G).</summary>
    [Fact]
    public void Every_site_is_drawn_alike_and_with_no_mark()
    {
        TextLink[] links = [One with { Host = "github.com" }, Two, One with { Address = "http://one.example/a", IsEncrypted = false }];
        ReplyBlockView view = Show(new TextBlock(TextBlockKind.Paragraph, [.. links.Select(link => new TextSpan("a link ", Link: link))]));
        ((Grid)view.Parent).Children.Remove(view);
        Grid window = [view, _layer];
        _held.Add(window);
        LaidOut.Attach(window);
        Label? first = null;
        for (int index = 0; index < links.Length; index++)
        {
            StopsIn(view)[index].KeyboardFocusVisible = true;
            Element[] drawn = [.. ((IVisualTreeElement)_layer.Surface).GetVisualTreeDescendants().OfType<VisualElement>().Where(part => part.IsVisible && part is Label or Microsoft.Maui.Controls.Shapes.Path or Image)];
            Label site = drawn.ShouldHaveSingleItem().ShouldBeOfType<Label>();
            site.Text.ShouldBe(links[index].Site);
            site.ShouldBeSameAs(first ??= site, "one label, with one style, for every site");
            (site.FormattedText, site.TextDecorations, site.FontAttributes).ShouldBe((null, TextDecorations.None, FontAttributes.None));
        }
    }

    /// <summary>DQ-517: under the last line of a link that wraps, and centred on what is on that line, so that it never lies over the link; its ring stays on the first.</summary>
    [Fact]
    public void The_site_of_a_link_that_wraps_stands_under_its_last_line()
    {
        const int Words = 150;
        ReplyBlockView view = Show(new TextBlock(TextBlockKind.Paragraph, [new TextSpan(new string('b', 60)), new TextSpan(new string('w', Words), Link: One), new TextSpan(" on")]));
        ContentButton stop = StopsIn(view)[0];
        int fits = (int)(TextIn(view).Width / LaidOut.CharacterWidth);
        int last = (60 + Words - 1) / fits;
        last.ShouldBeGreaterThan(0);

        Rect under = Tooltip.GetUnder(stop).ShouldNotBeNull();
        stop.Height.ShouldBe(LaidOut.LineHeight);
        (under.Y, under.Bottom).ShouldBe((0, (last + 1) * LaidOut.LineHeight));
        (stop.X + under.X, under.Width).ShouldBe((0, (60 + Words - (last * fits)) * LaidOut.CharacterWidth));

        // The layer stands it there.
        ((Grid)view.Parent).Children.Remove(view);
        Grid window = [view, _layer];
        _held.Add(window);
        LaidOut.Attach(window);
        Rect anchor = TooltipLayer.AnchorBox(stop, window).ShouldNotBeNull();
        (anchor.Bottom - PopoverPosition.BoxIn(stop, window)!.Value.Y, anchor.Width).ShouldBe((under.Height, under.Width));
    }

    [Fact]
    public void The_site_of_a_link_on_one_line_stands_under_all_of_it()
    {
        ContentButton stop = StopsIn(Show(TwoLinks))[0];

        Tooltip.GetUnder(stop).ShouldBe(new Rect(0, 0, stop.Width, stop.Height));
    }

    /// <summary>What streams above or into the thread can move the row with nothing scrolled.</summary>
    [Fact]
    public void A_row_that_moves_takes_the_site_with_it()
    {
        ReplyBlockView view = Show(TwoLinks);
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);

        ((IView)view).Arrange(new Rect(0, 60, Width, view.Height));

        Shown.ShouldBeNull();
    }

    /// <summary>G-S12: the press is still the dialog's, whatever shows.</summary>
    [Fact]
    public void A_press_takes_the_site_away_and_opens_the_dialog()
    {
        ReplyBlockView view = Show(TwoLinks);
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);

        TextIn(view).PressableParts!.Press(0);

        Shown.ShouldBeNull();
        _pressed.ShouldBe([One]);
    }

    /// <summary>G-S13: the only thing here that could reach a site is the opener, and it isn't asked before Open in browser.</summary>
    [Fact]
    public async Task Nothing_is_opened_by_drawing_pointing_focusing_or_asking()
    {
        ManualDispatch.Begin();
        DialogHost host = new() { Presenter = _harness.Dialogs };
        ReplyLinkDialog dialog = new(_harness.Services, _harness.Copied.Add);
        Task done = Task.CompletedTask;
        ReplyBlockView view = new(TextBlockKind.Paragraph) { BindingContext = new AgentBlockRow(2, 0, TwoLinks) { OpenLink = (link, text) => done = dialog.OpenAsync(link, text) } };
        _held.Add(new Grid { view });
        LayOut(view);
        Point(TextIn(view), 4);
        _harness.Time.Advance(Hover);
        StopsIn(view)[0].KeyboardFocusVisible = true;
        TextIn(view).PressableParts!.Press(1);
        ManualDispatch.Pump();
        LaidOut.Attach(host);
        _ = ((IView)host).Measure(Width, Width);
        ((IView)host).Arrange(new Rect(0, 0, Width, Width));
        ManualDispatch.Pump();
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Links.Opened.ShouldBeEmpty();

        ((IButtonController)host.Buttons.OfType<Button>().Single(button => button.Text == ReplyLinkSentences.Open)).SendClicked();
        await done;

        _harness.Links.Opened.ShouldBe([Two.Address]);
    }

    /// <summary>G-S7: a host can have 253 characters. All of it is there, on as many lines as it needs, within the smallest window.</summary>
    [Fact]
    public void The_longest_site_is_whole_and_wraps()
    {
        string host = string.Join('.', Enumerable.Repeat(new string('a', 63), 3)) + "." + new string('b', 53) + ".evil.ex";
        host.Length.ShouldBe(253);
        ReplyBlockView view = Show(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("x", Link: new TextLink($"https://{host}:65535/", host) { Port = 65535 })]));
        ((Grid)view.Parent).Children.Remove(view);
        Grid window = [view, _layer];
        _held.Add(window);
        LaidOut.Attach(window);
        StopsIn(view)[0].KeyboardFocusVisible = true;
        _ = ((IView)window).Measure(Metrics.MinimumWindow.Width, Metrics.MinimumWindow.Height);
        ((IView)window).Arrange(new Rect(0, 0, Metrics.MinimumWindow.Width, Metrics.MinimumWindow.Height));

        Label site = ((IVisualTreeElement)_layer).GetVisualTreeDescendants().OfType<Label>().Single(label => label.IsVisible);
        (site.Text, site.LineBreakMode).ShouldBe((host + ":65535", LineBreakMode.CharacterWrap));
        site.WidthRequest.ShouldBeLessThanOrEqualTo(Metrics.Tooltip.MaxWidth);
        double lines = Math.Ceiling(site.Text.Length / Math.Floor(site.WidthRequest / LaidOut.CharacterWidth));
        ((IView)site).Measure(site.WidthRequest, double.PositiveInfinity).Height.ShouldBe(lines * LaidOut.LineHeight);

        view.BindingContext = null;
        site.Text.ShouldBeEmpty("nothing of a reply stays in what isn't shown");
    }
}
