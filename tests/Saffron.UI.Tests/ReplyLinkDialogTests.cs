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

/// <summary>
/// What is shown before a reply's link is opened, and what its three answers do (feature 0041, AC-11 to AC-13b). The browser is a stand-in: no test opens a page.
/// </summary>
public sealed class ReplyLinkDialogTests : IDisposable
{
    private const string Address = "https://docs.example.com/guide?q=caf%C3%A9#start";
    private const string Sentence = "The agent wrote this link. The site gets everything in this address, which can include text from this thread.";

    private static readonly TextLink Plain = new(Address, "docs.example.com") { IsEncrypted = true };
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);

    private readonly Harness _harness = new();
    private readonly DialogHost _host;
    private LaidOut.Letters? _letters;

    public ReplyLinkDialogTests()
    {
        ManualDispatch.Begin();
        _host = new DialogHost { Presenter = _harness.Dialogs };
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>Presses the link; what comes back ends when its dialog is answered and the answer carried out.</summary>
    private Task Press(TextLink link, string text = "the guide")
    {
        Task done = new ReplyLinkDialog(_harness.Services, _harness.Copied.Add).OpenAsync(link, text);
        LayOut();
        return done;
    }

    private void LayOut(double width = Metrics.MinimumWindow.Width, double height = Metrics.MinimumWindow.Height)
    {
        ManualDispatch.Pump();
        LaidOut.Attach(_host, letters: _letters);
        // Twice, as a platform does when the first tells the dialog its room and it takes another size for it.
        for (int pass = 0; pass < 2; pass++)
        {
            _ = ((IView)_host).Measure(width, height);
            ((IView)_host).Arrange(new Rect(0, 0, width, height));
            ManualDispatch.Pump();
        }
    }

    private void Wait() => _harness.Time.Advance(CardPointerGuard.Length);

    private string[] Texts() => [.. Labels().Select(TextOf)];

    private IEnumerable<Label> Labels() => ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Label>().Where(label => label.IsVisible && TextOf(label).Length > 0);

    private static string TextOf(Label label) => label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;

    private Button ButtonOf(string text) => _host.Buttons.OfType<Button>().Single(button => button.Text == text);

    private void Click(string text) => ((IButtonController)ButtonOf(text)).SendClicked();

    [Fact]
    public void A_press_opens_nothing_and_shows_where_the_link_goes()
    {
        _ = Press(Plain);

        _harness.Links.Opened.ShouldBeEmpty();
        Texts().ShouldBe(["Open this link?", "Site", "docs.example.com", "Address", Address, Sentence, "Link text", "the guide"]);
        _host.Buttons.OfType<Button>().Select(button => button.Text).ShouldBe(["Cancel", "Copy address", "Open in browser"]);
        (_harness.Dialogs.FocusIndex, _harness.Dialogs.Current!.CancelButton).ShouldBe((0, 0));
    }

    [Fact]
    public void The_address_and_the_host_are_literal_wrap_inside_themselves_and_gain_no_hyphen()
    {
        _ = Press(Plain);

        Label[] literal = [.. Labels().Where(label => TextOf(label) is Address or "docs.example.com")];
        literal.Length.ShouldBe(2);
        foreach (Label label in literal)
        {
            label.LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
            label.StyleClass.ShouldContain(ControlClasses.NoHyphens);
        }
    }

    public static TheoryData<TextLink, string, string[]> Variants => new()
    {
        { Plain with { Port = 8443 }, "x", ["docs.example.com:8443"] },
        { Plain with { Host = "xn--mnchen-3ya.example", ReadableHost = "münchen.example" }, "x", ["xn--mnchen-3ya.example", "Reads as", "münchen.example"] },
        { Plain with { IsEncrypted = false }, "x", ["This connection isn't encrypted."] },
        { Plain with { IsLocal = true }, "x", ["This address is on this computer or the local network."] },
        { Plain with { OtherHost = "bank.example" }, "bank.example", ["The link's text names another site: bank.example"] },
        { Plain with { Title = "The guide's title" }, "x", ["Title", "The guide's title"] },
        { Plain, Address, [] },
        { Plain with { Title = Address }, Address, [] },
    };

    [Theory]
    [MemberData(nameof(Variants))]
    public void What_else_there_is_to_say_is_said_and_nothing_more(TextLink link, string text, string[] said)
    {
        _ = Press(link, text);

        string[] ordinary = ["Open this link?", "Site", "docs.example.com", "Address", Address, Sentence, "Link text", "x", "bank.example"];
        Texts().Except(ordinary).ShouldBe(said);
        Texts().Contains("Link text").ShouldBe(text != Address);
    }

    /// <summary>What the agent wrote is labelled, on one line's worth of words, and never makes the dialog long.</summary>
    [Fact]
    public void The_agents_words_are_cut_and_can_not_add_lines()
    {
        _ = Press(Plain with { Title = new string('t', 5000) }, "a\nb\n" + new string('x', 5000));

        string text = Texts().Single(text => text.StartsWith("a b xxx", StringComparison.Ordinal));
        text.ShouldEndWith("…");
        Texts().Single(title => title.StartsWith("ttt", StringComparison.Ordinal)).ShouldEndWith("…");
        DialogLink link = _harness.Dialogs.Current!.Link!;
        (link.Text!.Length, link.Title!.Length).ShouldBe((ReplyLinkSentences.LongestWords, ReplyLinkSentences.LongestWords));
    }

    [Fact]
    public void A_long_address_scrolls_in_its_own_area_and_the_rest_stays_in_view()
    {
        TextLink link = new("https://example.com/" + new string('a', 2028), new string('h', 253), new string('r', 253), new string('t', 5000)) { OtherHost = new string('o', 253), IsLocal = true };

        _ = Press(link, new string('x', 5000));
        LayOut();

        Texts().ShouldContain(link.Address);
        Texts().ShouldContain("2,048 characters");
        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        Border edge = area.Parent.ShouldBeOfType<Border>();
        edge.StrokeThickness.ShouldBe(1);
        edge.Resources = new ResourceDictionary { ["Color.BorderColor"] = Colors.Olive, ["Color.BorderLight"] = Colors.Red };
        ((edge.Stroke as SolidColorBrush)?.Color).ShouldBe(Colors.Olive, "it is told from the dialog in every theme (DQ-519)");
        area.HeightRequest.ShouldBeGreaterThanOrEqualTo(Metrics.LinkDialog.AddressLeast);
        _host.Buttons[^1].Handler.ShouldNotBeNull();
        View box = ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Border>().First();
        box.Frame.Top.ShouldBeGreaterThanOrEqualTo(0);
        box.Frame.Bottom.ShouldBeLessThanOrEqualTo(Metrics.MinimumWindow.Height);
        ((IView)box).Measure(double.PositiveInfinity, double.PositiveInfinity).Height.ShouldBeLessThanOrEqualTo(Metrics.MinimumWindow.Height);
    }

    // Geist Mono at 13 as GTK draws it: the widest letters the dialog has, on its highest lines.
    private static readonly LaidOut.Letters Drawn = new(_ => 7.8, 19.5);

    // 249 characters, all of them needed to know the site.
    private static readonly string LongestHost = string.Join('.', Enumerable.Repeat("xn--" + new string('m', 43), 5)) + ".test.local";

    public static TheoryData<TextLink, string> LongLinks => new()
    {
        {
            new TextLink("http://" + LongestHost + ":8443/" + new string('p', 1500), LongestHost, string.Concat(Enumerable.Repeat("m\u00fcnchen", 28)), "A title the agent wrote")
            {
                Port = 8443, IsLocal = true, OtherHost = "github.com",
            },
            "github.com/example/adapters"
        },
        {
            new TextLink("http://" + new string('h', 253) + ":65535/" + new string('p', 1500), new string('h', 253), new string('r', 253), new string('t', 5000))
            {
                Port = 65535, IsLocal = true, OtherHost = new string('o', 253),
            },
            new string('x', 5000)
        },
    };

    /// <summary>
    /// G-S15, AC-4: whatever the link, the site, its other reading, every warning, why it wasn't opened and the buttons are in the smallest window. Only the address scrolls.
    /// </summary>
    [Theory]
    [MemberData(nameof(LongLinks))]
    public void The_longest_link_leaves_everything_in_the_smallest_window(TextLink link, string text)
    {
        LongestHost.Length.ShouldBeInRange(249, 253);
        _letters = Drawn;
        _ = Press(link, text);
        AllIsInTheWindow(link, isFailed: false);
        _harness.Dialogs.Choose(ReplyLinkSentences.CancelButton);

        _ = _harness.Dialogs.ShowAsync(ReplyLinkSentences.DialogFor(link, text, failed: true));
        LayOut();
        AllIsInTheWindow(link, isFailed: true);
    }

    /// <summary>Feature 0050, AC-11b: Formatted shows a link's whole title, and says so where it doesn't. A reply's stays as it was.</summary>
    [Theory]
    [InlineData(101, 'i', true, true)]
    [InlineData(100, 'i', true, false)]
    [InlineData(99, 'W', true, true)]
    [InlineData(20, 'W', true, false)]
    [InlineData(101, 'i', false, false)]
    [InlineData(99, 'W', false, false)]
    public void Of_a_files_link_it_is_said_when_the_title_is_cut_by_count_or_by_width(int length, char letter, bool isOfFile, bool isSaid)
    {
        _ = _harness.Dialogs.ShowAsync(ReplyLinkSentences.DialogFor(Plain with { Title = new string(letter, length) }, "the guide", isOfFile: isOfFile));
        LayOut();

        Texts().Contains("The title is cut. Source shows all of it.").ShouldBe(isSaid);
        Texts().ShouldContain(text => text.StartsWith(letter + new string(letter, 10), StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(LongLinks))]
    public void With_that_said_too_everything_is_still_in_the_smallest_window(TextLink link, string text)
    {
        _letters = Drawn;
        _ = _harness.Dialogs.ShowAsync(ReplyLinkSentences.DialogFor(link with { Title = new string('W', 5000) }, text, failed: true, isOfFile: true));
        LayOut();

        Texts().ShouldContain("The title is cut. Source shows all of it.");
        AllIsInTheWindow(link, isFailed: true, ReplyLinkSentences.WhatTheSiteGetsOfFile);
    }

    /// <summary>What was given up for room comes back with it.</summary>
    [Fact]
    public void A_larger_window_gives_the_sheets_layout_back()
    {
        _letters = Drawn;
        (TextLink link, string text) = LongLinks.Last().Data;
        _ = Press(link, text);
        Border dialog = ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Border>().First();
        double Gap() => ((VerticalStackLayout)dialog.Content!).Spacing;
        double narrow = dialog.Width;
        (narrow > Metrics.LinkDialog.Width, Gap()).ShouldBe((true, Metrics.LinkDialog.TightGap));

        LayOut(1440, 1400);
        (dialog.Width, Gap()).ShouldBe((Metrics.LinkDialog.Width, Metrics.LinkDialog.Gap));
        _host.AddressArea!.HeightRequest.ShouldBeGreaterThanOrEqualTo(Metrics.LinkDialog.AddressLeast);

        LayOut();
        dialog.Width.ShouldBe(narrow);
        AllIsInTheWindow(link, isFailed: false);
    }

    private void AllIsInTheWindow(TextLink link, bool isFailed, string sentence = ReplyLinkSentences.WhatTheSiteGets)
    {
        Rect window = new(0, 0, Metrics.MinimumWindow.Width, Metrics.MinimumWindow.Height);
        List<View> parts = [.. _host.Buttons, .. Labels().Where(label => TextOf(label) != link.Address)];
        string[] said = [.. parts.OfType<Label>().Select(TextOf)];
        foreach (string? words in (string?[])[link.Site, link.ReadableHost, ReplyLinkSentences.Local, ReplyLinkSentences.NotEncrypted, sentence, isFailed ? ReplyLinkSentences.NotOpened : null])
        {
            if (words is not null)
            {
                said.ShouldContain(words);
            }
        }

        said.ShouldContain(words => words.StartsWith(ReplyLinkSentences.OtherHost, StringComparison.Ordinal));
        parts.Add(_host.AddressArea!);
        foreach (View part in parts)
        {
            string name = part is Label label ? TextOf(label)[..Math.Min(20, TextOf(label).Length)] : part.GetType().Name;
            Rect box = BoxOf(part);
            window.Contains(box).ShouldBeTrue($"{name} is at {box}");
            if (part is Label { LineBreakMode: not LineBreakMode.TailTruncation } words)
            {
                // All of its lines, not only the top of it.
                ((IView)words).Measure(words.Width, double.PositiveInfinity).Height.ShouldBeLessThanOrEqualTo(words.Height + 0.01, name);
            }
        }

        _host.AddressArea!.HeightRequest.ShouldBeGreaterThanOrEqualTo(Metrics.LinkDialog.TextLeast);
        View dialog = ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Border>().First();
        ((IView)dialog).Measure(double.PositiveInfinity, double.PositiveInfinity).Height.ShouldBeLessThanOrEqualTo(Metrics.MinimumWindow.Height);
    }

    private Rect BoxOf(VisualElement part)
    {
        Rect box = part.Frame;
        for (Element? at = part.Parent; at is VisualElement parent && !ReferenceEquals(parent, _host); at = parent.Parent)
        {
            box = box.Offset(parent.Frame.X, parent.Frame.Y);
        }

        return box;
    }

    /// <summary>Whatever kind of site it is, it is drawn the same, and only words tell more of it: no mark or colour says that one is safe (infosec, round G).</summary>
    [Fact]
    public void Every_site_is_drawn_alike_and_with_no_mark()
    {
        foreach (TextLink link in (TextLink[])[Plain with { Host = "github.com" }, Plain with { Host = "xn--mnchen-3ya.example" }, Plain with { IsEncrypted = false }])
        {
            _ = Press(link);
            Label site = Labels().Single(label => TextOf(label) == link.Site);
            site.Resources = new ResourceDictionary { ["Color.TitleInk"] = Colors.Olive, [TextStyles.LinkSite] = new Style(typeof(Label)) { Setters = { new Setter { Property = Label.FontSizeProperty, Value = 41.0 } } } };
            site.TextColor.ShouldBe(Colors.Olive);
            site.FontSize.ShouldBe(41);
            site.FontAttributes.ShouldBe(FontAttributes.None);
            ((Layout)site.Parent).Children.ShouldAllBe(part => part is Label);
            _harness.Dialogs.Choose(ReplyLinkSentences.CancelButton);
            ManualDispatch.Pump();
        }
    }

    [Fact]
    public void A_short_address_has_no_count_and_its_area_is_as_high_as_it_needs()
    {
        _ = Press(Plain);

        Texts().ShouldNotContain(text => text.EndsWith("characters", StringComparison.Ordinal));
        _host.AddressArea!.HeightRequest.ShouldBe(LaidOut.LineHeight + Metrics.LinkDialog.AddressPadding.VerticalThickness);
    }

    [Fact]
    public async Task Open_in_browser_opens_the_string_that_was_shown()
    {
        Task done = Press(Plain);
        string shown = Texts().Single(text => text.StartsWith("https", StringComparison.Ordinal));
        Wait();

        Click("Open in browser");
        await done;

        _harness.Links.Opened.ShouldBe([shown]);
        _harness.Copied.ShouldBeEmpty();
        _harness.Dialogs.Current.ShouldBeNull();
    }

    [Fact]
    public async Task Copy_address_copies_the_string_that_was_shown_and_opens_nothing()
    {
        Task done = Press(Plain);
        Wait();
        Click("Copy address");
        await done;

        _harness.Ui.Run(() => _harness.Copied.ToArray()).ShouldBe([Address]);
        _harness.Links.Opened.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Enter_and_Escape_cancel_at_first(bool enter)
    {
        Task done = Press(Plain);

        _harness.Keyboard.Press(enter ? Enter : Escape).ShouldBeTrue();
        await done;

        (_harness.Links.Opened.Count, _harness.Copied.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task By_the_keyboard_it_is_two_tabs_and_Enter()
    {
        Task done = Press(Plain);
        _harness.Keyboard.Press(Tab);
        _harness.Keyboard.Press(Tab);
        Wait();
        _harness.Keyboard.Press(Enter);
        await done;

        _harness.Links.Opened.ShouldBe([Address]);
    }

    /// <summary>AC-13b: the second press of a double press lands where the button has just come up.</summary>
    [Fact]
    public async Task A_press_from_before_the_dialog_could_be_seen_does_not_open()
    {
        Task done = new ReplyLinkDialog(_harness.Services, _harness.Copied.Add).OpenAsync(Plain, "the guide");
        Click("Open in browser");
        ManualDispatch.Pump();
        _harness.Time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        Click("Open in browser");

        _harness.Links.Opened.ShouldBeEmpty();
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Dialogs.FocusIndex.ShouldBe(0);

        _harness.Time.Advance(TimeSpan.FromMilliseconds(1));
        Click("Open in browser");
        await done;
        _harness.Links.Opened.ShouldBe([Address]);
    }

    /// <summary>D-37: a press counts from when it was made. The window can stand still just after it drew the dialog, and handle Tab, Tab, Enter long after.</summary>
    [Theory]
    [InlineData("pointer")]
    [InlineData("Enter")]
    [InlineData("Space")]
    public async Task A_press_made_too_early_and_handled_late_does_not_open(string by)
    {
        Task done = Press(Plain);
        _harness.Keyboard.PressAge = CardPointerGuard.Length;
        _harness.Time.Advance(CardPointerGuard.Length + CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        _harness.Keyboard.Press(Tab);
        _harness.Keyboard.Press(Tab);

        One();
        _harness.Links.Opened.ShouldBeEmpty();
        _harness.Dialogs.Current.ShouldNotBeNull();

        _harness.Keyboard.PressAge -= TimeSpan.FromMilliseconds(1);
        One();
        await done;
        _harness.Links.Opened.ShouldBe([Address]);

        void One()
        {
            if (by == "Enter")
            {
                _harness.Keyboard.Press(Enter);
                return;
            }

            BeginPress(isPointer: by == "pointer");
            Click("Open in browser");
        }
    }

    /// <summary>D-37, infosec L-1: the keys wait as the pointer does. Enter is the dialog's own key, Space the button's, which presses it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_from_before_the_dialog_could_be_read_does_not_open(bool enter)
    {
        Task done = Press(Plain);
        _harness.Keyboard.Press(Tab);
        _harness.Keyboard.Press(Tab);
        _harness.Time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));

        Key().ShouldBeTrue("nothing behind the dialog gets it");
        _harness.Links.Opened.ShouldBeEmpty();
        (_harness.Dialogs.Current is null, _harness.Dialogs.FocusIndex).ShouldBe((false, ReplyLinkSentences.OpenButton), "the focus the user moved there stays");

        _harness.Time.Advance(TimeSpan.FromMilliseconds(1));
        Key();
        await done;
        _harness.Links.Opened.ShouldBe([Address]);

        bool Key()
        {
            if (enter)
            {
                return _harness.Keyboard.Press(Enter);
            }

            Click("Open in browser");
            return true;
        }
    }

    /// <summary>
    /// Infosec L-3 and L-5: the platform gives a button the keyboard as it is pressed, before the click, says so or not, and brings no click when the pointer is let go
    /// elsewhere. After a press that doesn't count, Enter and Space must cancel as before it.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_press_that_does_not_count_leaves_the_keyboard_where_it_was(bool isTold, bool ends)
    {
        List<VisualElement> focused = [];
        LaidOut.Attach(_host, view =>
        {
            focused.Add(view);
            GiveKeyboard(view);
        });
        Task done = Press(Plain);
        focused.Clear();

        BeginPress(isPointer: true);
        if (isTold)
        {
            RaiseFocused("Open in browser");
        }

        _harness.Dialogs.FocusIndex.ShouldBe(ReplyLinkSentences.CancelButton, "while the pointer is down, too");
        focused.ShouldBeEmpty("the platform is still moving it");
        ManualDispatch.Pump();
        focused.ShouldBe([ButtonOf("Cancel")]);
        Wait();
        if (ends)
        {
            Click("Open in browser");
        }

        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Keyboard.Press(Enter).ShouldBeTrue();
        _harness.Dialogs.Current.ShouldBeNull();

        // What the answer does comes later than the answer.
        await done;
        _harness.Links.Opened.ShouldBeEmpty();
    }

    /// <summary>Infosec L-5: once the keyboard is back, a screen reader that goes to Open isn't sent away; nor is Tab before that.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_keyboard_can_still_go_to_open_after_a_press_that_does_not_count(bool byTab)
    {
        _ = Press(Plain);
        BeginPress(isPointer: true);
        if (byTab)
        {
            _harness.Keyboard.Press(Tab);
            _harness.Keyboard.Press(Tab);
        }
        else
        {
            ManualDispatch.Pump();
        }

        RaiseFocused("Open in browser");
        ManualDispatch.Pump();
        _harness.Dialogs.FocusIndex.ShouldBe(ReplyLinkSentences.OpenButton);

        // The pointer has been down all the while.
        Wait();
        Click("Open in browser");
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Links.Opened.ShouldBeEmpty();
    }

    /// <summary>Infosec L-2: a pointer held, or Space, whose click the platform sends later, counts from when it was pressed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_press_counts_from_when_it_began(bool isPointer)
    {
        Task done = Press(Plain);
        _harness.Time.Advance(CardPointerGuard.Length - TimeSpan.FromMilliseconds(1));
        BeginPress(isPointer);
        Wait();
        Click("Open in browser");
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Links.Opened.ShouldBeEmpty();

        BeginPress(isPointer);
        Click("Open in browser");
        await done;
        _harness.Links.Opened.ShouldBe([Address]);
    }

    /// <summary>Infosec L-2: a key that is only still held answers nothing, however long the dialog has been there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_held_key_does_not_open(bool enter)
    {
        Task done = Press(Plain);
        _harness.Keyboard.Press(Tab);
        _harness.Keyboard.Press(Tab);
        Wait();

        _harness.Keyboard.IsRepeat = true;
        Key();
        _harness.Dialogs.Current.ShouldNotBeNull();
        _harness.Links.Opened.ShouldBeEmpty();

        _harness.Keyboard.IsRepeat = false;
        Key();
        await done;
        _harness.Links.Opened.ShouldBe([Address]);

        void Key()
        {
            if (enter)
            {
                _harness.Keyboard.Press(Enter).ShouldBeTrue();
                return;
            }

            BeginPress(isPointer: false);
            Click("Open in browser");
        }
    }

    /// <summary>What the platform says as a press of Open in browser begins.</summary>
    private void BeginPress(bool isPointer) => PressStart.GetBegan(ButtonOf("Open in browser")).ShouldNotBeNull()(isPointer);

    private void RaiseFocused(string text) => GiveKeyboard(ButtonOf(text));

    // A window has one keyboard: what had it is told that it is gone.
    private void GiveKeyboard(VisualElement to)
    {
        foreach (VisualElement button in _host.Buttons.Where(button => !ReferenceEquals(button, to)))
        {
            ((IView)button).IsFocused = false;
        }

        ((IView)to).IsFocused = true;
    }

    /// <summary>The guard starts again with each dialog.</summary>
    [Fact]
    public async Task The_next_link_is_guarded_too()
    {
        Task first = Press(Plain);
        Wait();
        Click("Cancel");
        await first;

        _ = Press(Plain);
        Click("Open in browser");

        // Nothing opened alone would say nothing: what the answer does comes later than the answer.
        _harness.Dialogs.Current.ShouldNotBeNull("still asking");
        _harness.Links.Opened.ShouldBeEmpty();
    }

    /// <summary>The time starts when the dialog is on the screen, not when it was asked for: a window that was busy meanwhile has shown nothing.</summary>
    [Fact]
    public void Time_before_the_dialog_was_drawn_does_not_count()
    {
        _harness.Keyboard.HoldsFrames = true;
        _ = new ReplyLinkDialog(_harness.Services, _harness.Copied.Add).OpenAsync(Plain, "the guide");
        LayOut();
        Wait();
        _harness.Keyboard.Paint();

        Click("Open in browser");
        _harness.Dialogs.Current.ShouldNotBeNull();

        Wait();
        Click("Open in browser");
        _harness.Dialogs.Current.ShouldBeNull();
    }

    /// <summary>A page keeps a whole line of the one before, as it is drawn: Geist Mono at 12.5 with a line of 1.6 is 20 high. With less, a line is cut in both.</summary>
    [Fact]
    public void A_page_of_an_address_keeps_a_line_as_it_is_drawn() => Metrics.LinkDialog.AddressPageKeeps.ShouldBeGreaterThanOrEqualTo(20);

    /// <summary>AC-11: the keyboard reaches all of a long address.</summary>
    [Fact]
    public void The_keys_scroll_a_long_address()
    {
        _ = Press(Plain with { Address = "https://docs.example.com/" + new string('a', 2400) });
        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        double most = area.ContentSize.Height - area.Height;
        double page = area.HeightRequest - Metrics.LinkDialog.AddressPageKeeps;
        double at = 0;
        area.ScrollToRequested += (_, asked) => ((IScrollView)area).VerticalOffset = at = asked.ScrollY;
        most.ShouldBeGreaterThan(page + (2 * Metrics.LinkDialog.AddressLine));

        After(KeyboardStop.PageDown).ShouldBe(page);
        After(KeyboardStop.Down).ShouldBe(page + Metrics.LinkDialog.AddressLine);
        After(KeyboardStop.PageUp).ShouldBe(Metrics.LinkDialog.AddressLine);
        After(KeyboardStop.Up).ShouldBe(0);
        After(KeyboardStop.Up).ShouldBe(0, "no further than its start");
        After(KeyboardStop.End).ShouldBe(most);
        After(KeyboardStop.PageDown).ShouldBe(most, "no further than its end");
        After(KeyboardStop.Home).ShouldBe(0);

        double After(string key)
        {
            _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, key)).ShouldBeTrue();
            ManualDispatch.Pump();
            return at;
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Links_can_be_pressed_only_where_they_can_be_copied_and_opened(bool copies, bool opens, bool expected)
    {
        ThreadServices services = _harness.Services with { LinkOpener = opens ? _harness.Links : null };

        new ReplyLinkDialog(services, copies ? _harness.Copied.Add : null).CanOpen.ShouldBe(expected);
    }

    [Fact]
    public async Task When_the_browser_can_not_be_opened_the_dialog_says_so_and_still_copies()
    {
        _harness.Links.Opens = false;
        TaskCompletionSource again = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task done = Press(Plain);
        Wait();
        _harness.Dialogs.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DialogPresenter.Current) && _harness.Dialogs.Current is not null)
            {
                again.TrySetResult();
            }
        };

        Click("Open in browser");
        await again.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        string[] texts = _harness.Ui.Run(Texts);
        texts.ShouldContain("Your browser couldn't be opened. You can copy the address instead.");
        texts.ShouldContain(Address);
        _harness.Ui.Run(() =>
        {
            Wait();
            Click("Copy address");
            return 0;
        });
        await done;
        _harness.Ui.Run(() => _harness.Copied.ToArray()).ShouldBe([Address]);
    }

    /// <summary>Feature 0047, DQ-371 and G-S15: right over the buttons with the cross, and the way out has the keyboard; everything there was to beware of is still there.</summary>
    [Fact]
    public void After_a_failure_the_sentence_is_over_the_buttons_copy_has_the_focus_and_every_warning_stays()
    {
        TextLink worst = Plain with { Port = 8443, ReadableHost = "r\u00e9.example", IsEncrypted = false, IsLocal = true, OtherHost = "bank.example", Title = "T" };
        _ = Press(worst);
        string[] before = Texts();
        _harness.Dialogs.Cancel();
        ManualDispatch.Pump();

        _ = _harness.Dialogs.ShowAsync(ReplyLinkSentences.DialogFor(worst, "the guide", failed: true));
        LayOut();

        string[] after = Texts();
        after.ShouldBe([.. before, ReplyLinkSentences.NotOpened]);
        (_harness.Dialogs.FocusIndex, _harness.Dialogs.Current!.CancelButton).ShouldBe((ReplyLinkSentences.CopyButton, ReplyLinkSentences.CancelButton));
        SemanticProperties.GetHint(ButtonOf("Copy address")).ShouldStartWith("Site: docs.example.com:8443. ");
        SemanticProperties.GetHint(ButtonOf("Cancel")).ShouldBeNull();
        ManualDispatch.Pump();
    }

    /// <summary>Feature 0047, DQ-370 and G-S14: nothing here is the button to press, so none is filled, and Cancel has the keyboard.</summary>
    [Fact]
    public void No_button_is_filled_and_cancel_has_the_focus_at_first()
    {
        DialogRequest request = ReplyLinkSentences.DialogFor(Plain, "x");

        request.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Copy address", DialogButtonKind.Raised), ("Open in browser", DialogButtonKind.Raised)]);
        request.FocusedButton.ShouldBe(ReplyLinkSentences.CancelButton);
    }

    /// <summary>
    /// G-S15: the key that pressed Open in browser is still down when the dialog comes back with the focus on Copy address. It isn't a press of that, however long it is held.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_still_held_from_the_open_that_failed_does_not_copy(bool enter)
    {
        _harness.Links.Opens = false;
        TaskCompletionSource again = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task done = Press(Plain);
        Wait();
        _harness.Keyboard.Press(Tab);
        _harness.Keyboard.Press(Tab);
        _harness.Dialogs.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DialogPresenter.Current) && _harness.Dialogs.Current is not null)
            {
                again.TrySetResult();
            }
        };
        Key("Open in browser");
        await again.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Ui.Run(() =>
        {
            LayOut();
            Wait();
            _harness.Dialogs.FocusIndex.ShouldBe(ReplyLinkSentences.CopyButton);
            _harness.Keyboard.IsRepeat = true;
            Key("Copy address");
            Key("Copy address");
            _harness.Dialogs.Current.ShouldNotBeNull("still asking");
            _harness.Keyboard.IsRepeat = false;
            return 0;
        });
        _harness.Ui.Run(() => _harness.Copied.Count).ShouldBe(0);

        _harness.Ui.Run(() =>
        {
            Key("Copy address");
            return 0;
        });
        await done;
        _harness.Ui.Run(() => _harness.Copied.ToArray()).ShouldBe([Address]);

        void Key(string button)
        {
            if (enter)
            {
                _harness.Keyboard.Press(Enter).ShouldBeTrue();
                return;
            }

            PressStart.GetBegan(ButtonOf(button)).ShouldNotBeNull()(false);
            Click(button);
        }
    }

    /// <summary>The address is long: the keys that scroll a file scroll it, with the focus still on Cancel.</summary>
    [Fact]
    public void The_scroll_keys_are_the_dialogs()
    {
        List<ListKey> asked = [];
        _harness.Dialogs.ScrollRequested += asked.Add;
        _ = Press(Plain);

        _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.PageDown)).ShouldBeTrue();

        asked.ShouldBe([ListKey.PageDown]);
    }

    /// <summary>A log or a crash record can hold what a record prints.</summary>
    [Fact]
    public void Nothing_the_dialog_is_made_of_prints_the_address()
    {
        DialogRequest request = ReplyLinkSentences.DialogFor(Plain with { Title = Address }, Address);

        request.ToString().ShouldNotContain("example");
        request.Buttons.ShouldAllBe(button => !button.ToString().Contains("example", StringComparison.Ordinal), "Cancel's hint names the site");
        request.Warnings.SelectMany(line => line).Concat(request.Body).Append(new DialogRun(Address)).ShouldAllBe(run => run.ToString() == nameof(DialogRun));
    }

    /// <summary>
    /// Infosec L-3: a screen reader says the title and the button that has the focus. So that one tells where the link goes and what there is to beware of,
    /// never the address.
    /// </summary>
    [Fact]
    public void Cancel_tells_a_screen_reader_the_site_and_every_warning()
    {
        TextLink worst = Plain with { Host = "xn--mnchen-3ya.example", ReadableHost = "münchen.example", Port = 8443, IsEncrypted = false, IsLocal = true, OtherHost = "bank.example" };

        HintOf(worst, failed: true).ShouldBe(
            "Site: xn--mnchen-3ya.example:8443. Reads as münchen.example. This address is on this computer or the local network. "
            + "Your browser couldn't be opened. You can copy the address instead. The link's text names another site: bank.example. This connection isn't encrypted.");
        HintOf(Plain).ShouldBe("Site: docs.example.com.");

        _ = Press(Plain);
        SemanticProperties.GetHint(ButtonOf("Cancel")).ShouldBe("Site: docs.example.com.");
        SemanticProperties.GetHint(ButtonOf("Open in browser")).ShouldBeNull();

        static string? HintOf(TextLink link, bool failed = false) => ReplyLinkSentences.DialogFor(link, "x", failed) is var asked ? asked.Buttons[asked.FocusedButton].Hint : null;
    }

    /// <summary>PIA 0008: no announcement beyond the dialog itself.</summary>
    [Fact]
    public void The_dialog_is_announced_by_its_title_alone() => ReplyLinkSentences.DialogFor(Plain, "x").Title.ShouldBe("Open this link?");
}
