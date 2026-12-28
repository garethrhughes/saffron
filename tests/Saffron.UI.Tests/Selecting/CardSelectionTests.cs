using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SaidRows;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-11 to AC-13 and AC-16 to AC-17: a card's text is selected as any other, and nothing of that answers the card, moves the keyboard or counts as reading it.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class CardSelectionTests : IDisposable
{
    private const double High = 4_000;
    private readonly List<View> _focused = [];

    public CardSelectionTests() => KeyboardStop.FocusRequested = view =>
    {
        _focused.Add(view);
        return true;
    };

    public void Dispose()
    {
        ContentButton.KeyboardFocused?.SetKeyboardFocus(false);
        KeyboardFocus.IsInPlatform = null;
        KeyboardStop.Reset();
    }

    public static TheoryData<string> Cards => [.. AllCards.Keys];

    private static Dictionary<string, ThreadDelta> AllCards { get; } = new()
    {
        ["command"] = new ApprovalChanged(Command(50) with { Allowance = ThreadAllowance.Reading }),
        ["project command"] = new ApprovalChanged(Command(50) with { Offer = ApprovalOfferKind.ForThread }),
        ["network"] = new ApprovalChanged(Command(50) with { Offer = ApprovalOfferKind.Network, Reason = "I need the list." }),
        ["connection"] = new ApprovalChanged(Connection(50)),
        ["changed connection"] = new ApprovalChanged(MuchToRead(50)),
        ["commands"] = new GateCardChanged(Commands(50)),
        ["gate"] = new GateCardChanged(Gate(50)),
        ["check"] = new GateCardChanged(Gate(50) with { Kind = GateCardKind.CheckFailsBefore }),
        ["rounds"] = new RoundsCardChanged(new RoundsCard(50, 3, "reviewer")),
        ["blocked"] = new RoundsCardChanged(new RoundsCard(50, 2, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("I can't go on.", []) }),
    };

    /// <summary>AC-11: a drag from the card's text that ends on a button, each of them, presses none; a press that begins on one is that button's.</summary>
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task No_button_of_a_card_is_pressed_by_a_selection_nor_selects(string kind)
    {
        using ShownThread thread = Ready(kind);
        ContentButton[] buttons = [.. ButtonsOf(thread, 1)];
        buttons.Length.ShouldBeGreaterThanOrEqualTo(2);

        foreach (ContentButton button in buttons)
        {
            Point on = CentreOf(thread, button);
            string name = SemanticProperties.GetDescription(button);

            thread.Press(on).ShouldBe(TextPress.Passed, name);
            thread.Selection.Exists.ShouldBeFalse(name);

            thread.Press(thread.PointOf(1, 2)).ShouldBe(TextPress.MayBecome);
            thread.Move(on).ShouldBeTrue(name);
            await thread.ReleaseAsync();
            thread.Selection.Exists.ShouldBeTrue(name);
            thread.Do(thread.Selection.LetGo);
        }

        NothingHappened(thread);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task Several_presses_on_a_cards_text_select_and_answer_nothing(string kind)
    {
        using ShownThread thread = Ready(kind);

        thread.Press(thread.PointOf(1, 1));
        thread.Press(thread.PointOf(1, 1), count: 2).ShouldBe(TextPress.Selects);
        await thread.ReleaseAsync();
        (await thread.CopyAsync()).ShouldNotContain(" ");
        thread.Press(thread.PointOf(1, 1), count: 3).ShouldBe(TextPress.Selects);
        await thread.ReleaseAsync();
        (await thread.CopyAsync()).ShouldBe(thread.Selection.TextOf(thread.Row(1))!.Parts[0].Text);

        NothingHappened(thread);
    }

    /// <summary>AC-11: the failure card and the error row have buttons of another kind.</summary>
    [Fact]
    public void A_press_on_a_button_of_the_failure_card_is_the_buttons()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new FailureChanged(new FailureCard(RunErrorKind.RuntimeMissing, CanRetry: true, null, 0)));
        thread.Settle();
        Button[] buttons = [.. ((IVisualTreeElement)thread.ViewOf(1)).GetVisualTreeDescendants().OfType<Button>().Where(button => IsShown(button, thread.ViewOf(1)))];
        buttons.ShouldNotBeEmpty();

        foreach (Button button in buttons)
        {
            // The stand-in for the platform gives such a button no size of its own.
            thread.Do(() =>
            {
                (button.WidthRequest, button.HeightRequest) = (80, 30);
                ((IView)button).Measure(80, 30);
                ((IView)button).Arrange(new Rect(button.X, button.Y - 15, 80, 30));
            });
            thread.Press(CentreOf(thread, button)).ShouldBe(TextPress.Passed, button.Text);
        }

        thread.Press(thread.PointOf(1, 1)).ShouldBe(TextPress.MayBecome);
    }

    /// <summary>AC-12: a command longer than the window, selected from end to end, was read by nobody.</summary>
    [Fact]
    public async Task A_command_that_a_drag_scrolls_through_is_not_seen()
    {
        using ShownThread thread = new(300, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Command(50, string.Join('\n', Enumerable.Range(1, 60).Select(line => "line " + line)))));
        thread.Settle();
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        card.Sight.IsHeld.ShouldBeTrue();
        thread.Do(() => thread.ScrollTo(0));
        thread.Frame();
        thread.Harness.Keyboard.FramePassed = () => thread.Harness.Time.Advance(TimeSpan.FromMilliseconds(16));
        thread.Press(thread.PointOf(1, 0, CardTexts.Command));
        thread.Move(new Point(ShownThread.Width, 420));
        thread.Settle();
        thread.List.ScrollY.ShouldBe(thread.List.Extent - thread.List.Height, 1);
        await thread.ReleaseAsync();
        thread.Settle();

        (card.Sight.IsWhole, card.Sight.IsHeld).ShouldBe((false, true));
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        thread.Harness.Ui.Run(card.AllowsPointerPress).ShouldBeFalse();
        thread.Harness.Ui.Run(card.AllowsKeyPress).ShouldBeFalse();
        (await thread.CopyAsync()).ShouldStartWith("line 1\nline 2\n");
        NothingHappened(thread);
    }

    /// <summary>AC-12: nor is what a drag scrolled a box through.</summary>
    [Fact]
    public async Task A_box_that_a_drag_scrolls_to_its_end_is_not_seen()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(AllCards["changed connection"]);
        thread.Frame();
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        ReadBox box = BoxesOf(thread, 1).Single(box => box.IsScrolling);
        thread.Harness.Keyboard.FramePassed = () => thread.Harness.Time.Advance(TimeSpan.FromMilliseconds(16));

        thread.Press(thread.PointOf(1, 0, CardTexts.Input));
        thread.Move(new Point(ShownThread.Width, High - 10));
        thread.Settle();
        box.Offset.ShouldBe(box.ContentHeight - box.Pane.Height, 1);
        thread.List.IsSelecting.ShouldBeTrue();
        card.Sight.FirstUnseenIn(2).ShouldBe(0, "nothing of it was seen");
        await thread.ReleaseAsync();
        thread.Settle();

        card.Sight.IsWhole.ShouldBeFalse();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        thread.Harness.Ui.Run(card.AllowsPointerPress).ShouldBeFalse();
        (await thread.CopyAsync()).ShouldBe(MuchToRead(50).Input);
    }

    /// <summary>AC-12: the same way over the card and its box, and as long: read by who scrolls, and by nobody while a selection is held, by the pointer or by Shift.</summary>
    [Theory]
    [InlineData("command", "nothing", true)]
    [InlineData("command", "pointer", false)]
    [InlineData("command", "Shift", false)]
    [InlineData("changed connection", "nothing", true)]
    [InlineData("changed connection", "pointer", false)]
    [InlineData("changed connection", "Shift", false)]
    public async Task What_comes_by_while_a_selection_is_held_is_not_read(string kind, string held, bool isRead)
    {
        using ShownThread thread = new(200, Message(1, "before"));
        thread.Apply(AllCards[kind]);
        thread.Frame();
        thread.Do(() => thread.ScrollTo(0));
        thread.Frame();
        CardSight sight = SightOf(thread);
        sight.IsWhole.ShouldBeFalse();
        if (held == "pointer")
        {
            thread.Press(thread.PointOf(0, 0));
            thread.Move(thread.PointOf(0, 4));
        }
        else if (held == "Shift")
        {
            thread.Do(() => thread.Selection.Select(new SelectionEnd(thread.Row(0), new TextPlace(0, 0)), new SelectionEnd(thread.Row(0), new TextPlace(0, 3))));
            thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        }

        for (double at = 0; at < thread.List.Extent; at += 60)
        {
            See(() => thread.ScrollTo(at));
            foreach (ReadBox box in BoxesOf(thread, 1).Where(box => box.IsScrolling))
            {
                for (double inside = 0; inside < box.ContentHeight; inside += 60)
                {
                    See(() => ((IScrollViewController)box.Pane).SetScrolledPosition(0, Math.Min(inside, box.ContentHeight - box.Pane.Height)));
                }
            }
        }

        sight.IsWhole.ShouldBe(isRead);
        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        await (held == "pointer" ? thread.ReleaseAsync() : Task.CompletedTask);
        sight.IsWhole.ShouldBe(isRead);

        void See(Action scroll)
        {
            thread.Do(scroll);
            thread.Settle();
            thread.Harness.Time.Advance(CardWatch.LongEnough);
            thread.Settle();
        }
    }

    /// <summary>AC-12: what is only highlighted is as high as before, and neither read by that nor to be read again.</summary>
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task A_highlight_changes_no_size_and_nothing_of_what_was_seen(string kind)
    {
        using ShownThread thread = Ready(kind);
        View view = thread.ViewOf(1);
        Size before = thread.Harness.Ui.Run(() => ((IView)view).Measure(ShownThread.Width, double.PositiveInfinity));
        bool wasSeen = SightOf(thread).IsWhole;
        bool accepted = Accepts(thread);

        await thread.Harness.Ui.RunAsync(thread.Selection.SelectAllAsync);
        thread.Settle();

        thread.Row(1).Selected.ShouldNotBeNull();
        thread.Harness.Ui.Run(() => ((IView)view).Measure(ShownThread.Width, double.PositiveInfinity)).ShouldBe(before);
        (SightOf(thread).IsWhole, Accepts(thread)).ShouldBe((wasSeen, accepted));
    }

    /// <summary>AC-13: with the keyboard on a button that allows, the selection's keys press nothing and leave it where it is.</summary>
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task The_keys_of_a_selection_answer_no_card(string kind)
    {
        using ShownThread thread = Ready(kind);
        ContentButton button = ButtonsOf(thread, 1).First();
        thread.Do(() => button.SetKeyboardFocus(true));
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, button) || ReferenceEquals(view, thread.List) || ReferenceEquals(view, thread.ViewOf(1));

        thread.Key(KeyModifiers.None, KeyNames.Menu).ShouldBeFalse("nothing is selected, and a card has no entries of its own");
        thread.Key(KeyModifiers.Shift, KeyNames.F10).ShouldBeFalse();
        thread.Key(KeyModifiers.Primary, "C").ShouldBeFalse();

        // Feature 0047, H-S22: with nothing selected, on each of its buttons and on its own words.
        foreach (VisualElement on in ButtonsOf(thread, 1).Cast<VisualElement>().Concat(((IDrawsSelection)thread.ViewOf(1)).Texts.Select(static text => text.Label)))
        {
            KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, on) || ReferenceEquals(view, thread.List) || ReferenceEquals(view, thread.ViewOf(1));
            foreach (string key in new[] { KeyboardStop.Right, KeyboardStop.Down, KeyboardStop.End, KeyboardStop.Left, KeyboardStop.Up })
            {
                thread.Key(KeyModifiers.Shift, key).ShouldBeFalse(key);
            }

            (thread.Selection.Exists, thread.List.IsSelecting).ShouldBe((false, false));
        }

        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, button) || ReferenceEquals(view, thread.List) || ReferenceEquals(view, thread.ViewOf(1));
        thread.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        await thread.Harness.Ui.Until(() => thread.Said.Count > 0);
        (await thread.CopyAsync()).ShouldStartWith("before\n\n" + thread.Selection.TextOf(thread.Row(1))!.Parts[0].Text);
        thread.Key(KeyModifiers.Shift, KeyboardStop.Left).ShouldBeTrue();
        thread.Do(thread.Harness.Keyboard.ReleaseShift);

        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue("the first lets go of the selection");
        thread.Selection.Exists.ShouldBeFalse();
        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue("the same press, held");
        thread.Harness.Keyboard.IsRepeat = false;
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeFalse("a new one is somebody else's");

        ContentButton.KeyboardFocused.ShouldBeSameAs(button);
        NothingHappened(thread);
    }

    // ---- AC-16 ----

    /// <summary>The card is made again as another request waits behind it: what is selected of it stays, where it is still the same.</summary>
    [Fact]
    public async Task A_card_made_again_for_the_same_request_keeps_the_selection()
    {
        using ShownThread thread = Ready("connection");
        TranscriptRow before = thread.Row(1);
        await thread.DragAsync(thread.PointOf(0, 2), thread.PointOf(1, 4, CardTexts.PlainInput));
        string copied = await thread.CopyAsync();
        copied.ShouldEndWith("\n\nInput\n{\"q\"");

        thread.Apply(new ApprovalChanged(Connection(50) with { MoreWaiting = 1 }));

        thread.Row(1).ShouldNotBeSameAs(before);
        before.Selected.ShouldBeNull();
        (await thread.CopyAsync()).ShouldBe(copied);
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        (await thread.CopyAsync()).ShouldBe(copied + ":");
    }

    [Theory]
    [InlineData("a request behind it")]
    [InlineData("another request")]
    [InlineData("answered")]
    [InlineData("another kind")]
    public async Task A_card_that_says_another_thing_or_is_gone_lets_go_of_it(string what)
    {
        using ShownThread thread = Ready("command");
        await thread.Harness.Ui.RunAsync(thread.Selection.SelectAllAsync);
        (int, int) version = thread.Selection.Version;
        if (what != "a request behind it")
        {
            thread.Do(() => thread.Selection.Select(new SelectionEnd(thread.Row(1), new TextPlace(CardTexts.Command, 0)), new SelectionEnd(thread.Row(1), new TextPlace(CardTexts.Command, 5))));
        }

        if (what == "another kind")
        {
            thread.Apply(new ApprovalChanged(null), new GateCardChanged(Commands(50)));
        }

        thread.Apply(what switch
        {
            // "The agent is paused" was selected too, and it is "1 more waiting" now.
            "a request behind it" => new ApprovalChanged(((ApprovalChanged)AllCards["command"]).Card! with { MoreWaiting = 1 }),
            "another request" => new ApprovalChanged(((ApprovalChanged)AllCards["command"]).Card! with { RequestSeq = 60 }),
            "answered" => new ApprovalChanged(null),
            _ => new ChangesRecordingChanged(false),
        });

        thread.Selection.Exists.ShouldBeFalse();
        thread.Selection.Version.ShouldNotBe(version);
    }

    /// <summary>AC-16: another request's card never has the selection of the one before, also when it says the same.</summary>
    [Theory]
    [InlineData("gate")]
    [InlineData("commands")]
    [InlineData("rounds")]
    public void Another_request_that_says_the_same_does_not_get_the_selection(string kind)
    {
        ThreadDelta Asked(long seq) => kind switch
        {
            "gate" => new GateCardChanged(Gate(seq)),
            "commands" => new GateCardChanged(Commands(seq)),
            _ => new RoundsCardChanged(new RoundsCard(seq, 3, "reviewer")),
        };
        using ShownThread thread = new(High, Message(1, "before"));
        void Select() => thread.Do(() => thread.Selection.Select(new SelectionEnd(thread.Row(1), TextPlace.Start), new SelectionEnd(thread.Row(1), TextPlace.End)));
        thread.Apply(Asked(50));
        Select();

        thread.Apply(Asked(50));
        thread.Selection.Exists.ShouldBeTrue("the same request's");

        thread.Apply(Asked(60));
        thread.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>A card made again for the same request is as long to read as it was; another's isn't said to be before it is drawn.</summary>
    [Theory]
    [InlineData(50, true)]
    [InlineData(60, false)]
    public void Only_the_same_request_is_known_to_have_much_to_read(long seq, bool isKnown)
    {
        ApprovalCardRow before = Approval(Connection(50));
        before.InputScrolls = true;

        ApprovalCardRow now = Approval(Connection(seq));
        now.KeepGuardOf(before);

        now.InputScrolls.ShouldBe(isKnown);
    }

    /// <summary>The line over the buttons comes and goes by itself, and takes nothing with it.</summary>
    [Fact]
    public async Task The_line_that_says_a_part_was_not_seen_comes_and_goes()
    {
        ApprovalCardRow row = Approval(Command(50));
        using SelectionBench bench = new(SelectionBench.Paragraph(1, "before"), row);
        bench.Selection.Select(SelectionBench.StartOf(bench.Rows[0]), SelectionBench.EndOf(row));
        string? before = await bench.CopyAsync();

        row.Sight.Hold();
        row.TellSight();

        (await bench.CopyAsync()).ShouldBe(before!.Replace("\n\nThe agent is paused", "\n\nPart of this command is out of view.\n\nThe agent is paused", StringComparison.Ordinal));
    }

    // ---- AC-17 ----

    /// <summary>On a card, a divider, a header and a returned block there is nothing to copy but what is selected.</summary>
    [Fact]
    public async Task The_menu_has_the_selections_entries_on_a_card_and_none_of_its_own()
    {
        using ShownThread thread = new(High, Message(1, "before"), new UserMessageItem(2, "note") { IsRetry = true }, new StepHeaderItem(3, 1, "build", "developer", "opus"), new ReturnedItem(4, Fields));
        thread.Apply(AllCards["command"]);
        thread.Settle();

        for (int row = 1; row < thread.Thread.Rows.Rows.Count; row++)
        {
            Point at = thread.PointOf(row, 1, thread.Row(row) is RetriedRow ? DividerTexts.Words : 0);
            thread.PressSecond(at).ShouldBeFalse(thread.Row(row).GetType().Name);
            thread.Menu.IsOpen.ShouldBeFalse();
        }

        await thread.Harness.Ui.RunAsync(thread.Selection.SelectAllAsync);
        for (int row = 1; row < thread.Thread.Rows.Rows.Count; row++)
        {
            thread.PressSecond(thread.PointOf(row, 1, 0)).ShouldBeTrue();
            thread.Entries.ShouldBe(["Copy", "Copy as Markdown", "Select all"]);
            thread.Do(thread.Menu.Close);
        }

        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 3));
        thread.PressSecond(thread.PointOf(thread.Thread.Rows.Rows.Count - 1, 1)).ShouldBeFalse();
        thread.Selection.Exists.ShouldBeFalse("a press beside it lets go of it");
        NothingHappened(thread);
    }

    /// <summary>Each kind is named in the code: a new one without it has no entries, and this turns red.</summary>
    [Fact]
    public void Every_kind_of_row_says_whether_it_has_entries_of_its_own()
    {
        TranscriptRow[] rows =
        [
            .. Makers.Values.Select(make => make()), SelectionBench.Paragraph(1, "a"), SelectionBench.Call(2, "ls"), new UserMessageRow(3, "mine"),
            new WritingRow(4), new ModelLineRow(5, "Claude", "opus"), new RoundsFoldRow([new WritingRow(6)], 1, _ => { }),
        ];
        Type[] kinds = [.. typeof(TranscriptRow).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(TranscriptRow)) && !type.IsAbstract)];

        rows.Select(row => row.GetType()).Distinct().ShouldBe(kinds, ignoreOrder: true);
        rows.ShouldAllBe(row => ThreadSelector.HasEntries(row) != null);
        rows.Where(row => ThreadSelector.HasEntries(row) == true).Select(row => row.GetType()).Distinct().ShouldBe([typeof(AgentBlockRow), typeof(ToolCallRow), typeof(UserMessageRow)], ignoreOrder: true);
    }

    // ---- AC-20, in the thread ----

    /// <summary>What is on top has the keys: with a dialog open, Escape and Ctrl+C aren't the thread's, whatever is selected in it.</summary>
    [Fact]
    public async Task Under_a_dialog_copy_and_Escape_are_not_the_threads()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.Do(() => _ = thread.Thread.Dialogs.ShowAsync(new DialogRequest("Title", [new DialogRun("Body")], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0)));

        thread.Key(KeyModifiers.Primary, "C").ShouldBeFalse("the thread takes no key of the dialog's");
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue("the dialog's");

        thread.Thread.Dialogs.Current.ShouldBeNull();
        thread.Selection.Exists.ShouldBeTrue();

        // It is still held: that press was for the dialog.
        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, KeyNames.Escape);
        thread.Selection.Exists.ShouldBeTrue();
        thread.Harness.Keyboard.IsRepeat = false;
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        thread.Selection.Exists.ShouldBeFalse();
    }

    private static UserMessageItem Message(long seq, string text) => new(seq, text);

    // The card is the second row, seen whole, with its waits over.
    private static ShownThread Ready(string kind)
    {
        ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(AllCards[kind]);
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        return thread;
    }

    private static CardSight SightOf(ShownThread thread) => thread.Row(1) is ApprovalCardRow approval ? approval.Sight : ((QuestionCardRow)thread.Row(1)).Sight;

    private static bool Accepts(ShownThread thread) => thread.Harness.Ui.Run(() => thread.Row(1) is ApprovalCardRow approval ? approval.AllowsPointerPress() : ((QuestionCardRow)thread.Row(1)).AllowsPointerPress());

    private static IEnumerable<ContentButton> ButtonsOf(ShownThread thread, int row) =>
        ((IVisualTreeElement)thread.ViewOf(row)).GetVisualTreeDescendants().OfType<ContentButton>().Where(button => IsShown(button, thread.ViewOf(row)));

    private static IEnumerable<ReadBox> BoxesOf(ShownThread thread, int row) =>
        ((IVisualTreeElement)thread.ViewOf(row)).GetVisualTreeDescendants().OfType<ReadBox>().Where(box => IsShown(box, thread.ViewOf(row)));

    private static bool IsShown(Element? at, View view)
    {
        for (; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }

            if (ReferenceEquals(element, view))
            {
                return true;
            }
        }

        return false;
    }

    private static Point CentreOf(ShownThread thread, View view) => thread.Harness.Ui.Run(() => new TextOnScreen(thread.List).BoundsOf(view).Center);

    private void NothingHappened(ShownThread thread)
    {
        FakeAnswers(thread).ShouldBe(0);
        _focused.ShouldBeEmpty();
        if (thread.Thread.Rows.Rows[^1] is ApprovalCardRow approval)
        {
            (approval.IsPending, approval.Pressed).ShouldBe((true, null));
        }
        else if (thread.Thread.Rows.Rows[^1] is QuestionCardRow question)
        {
            (question.IsPending, question.Pressed).ShouldBe((true, null));
        }
    }

    private static int FakeAnswers(ShownThread thread) =>
        thread.Harness.World.Threads.Answers.Count + thread.Harness.World.Threads.RoundsAnswers.Count + thread.Harness.World.Threads.GateAnswers.Count;
}
