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

namespace Saffron.UI.Tests.Selecting;

/// <summary>Text of a dialog (feature 0048, part 3; AC-19 to AC-23): what it draws can be read out of it, no field is ever in that, and selecting answers nothing.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class DialogSelectionTests : IDisposable
{
    private const string Canary = "ghp_canary5e1f";
    private const string Address = "https://docs.example.com/guide?q=caf%C3%A9#start";

    private static readonly DialogRequest Token = new(
        "GitHub token", [new DialogRun("Saffron needs a token.")], [],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)], FocusedButton: 0, CancelButton: 0,
        Field: new DialogField("Token", IsPassword: true, SubmitButton: 1, Hint: "It is kept in the keychain.", Problem: "GitHub refused it."),
        Facts: new DialogFacts([("Contents", "Read and write"), ("Checks", "Read")], "Nothing else."));

    private static readonly DialogRequest Push = new(
        "Push to origin?", [new DialogRun("The branch "), new DialogRun("saffron/notes", DialogRunStyle.Mono), new DialogRun(" goes to GitHub.")], [[new DialogRun("Hooks are left out.")]],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Push", DialogButtonKind.Filled)], FocusedButton: 0, CancelButton: 0,
        Findings: [new DialogFinding(DialogFindingMark.Ok, 2, "files to go", ["a.cs", "b.cs"])], Check: new DialogCheck("Remember this", "For this project."))
    {
        Points = ["one reason", "another reason"],
        Closing = "It can't be undone.",
        Reminder = "Look at it first.",
    };

    private readonly Harness _harness = new();
    private readonly PrimaryDouble _primary = new();
    private readonly DialogHost _host;
    private readonly ShownPlace _shown;
    private int _keysLeft;

    static DialogSelectionTests() => PopoverHeightTests.Prepare();

    public DialogSelectionTests()
    {
        _harness.Dialogs.Selecting = _harness.Dialogs.Selecting! with { Primary = _primary };
        _host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        _shown = new ShownPlace(_harness, _host, () => _host.TextSurface, 960, 640);
        KeyboardFocus.LeaveInPlatform = () => _keysLeft++;
    }

    public void Dispose()
    {
        KeyboardFocus.LeaveInPlatform = null;
        KeyboardFocus.IsInTextInPlatform = null;
        KeyboardFocus.FieldInPlatform = null;
        KeyboardFocus.HolderInPlatform = null;
        KeyboardFocus.GiveToFieldInPlatform = null;
        KeyboardFocus.IsInPlatform = null;
        _harness.Ui.Run(() =>
        {
            _harness.Dialogs.Cancel();
            return true;
        });
        _harness.Dispose();
    }

    private Task<DialogAnswer> Ask(DialogRequest request)
    {
        Task<DialogAnswer> answer = _harness.Ui.Run(() => _harness.Dialogs.AskAsync(request));

        // Without a platform a button has no size of its own.
        _shown.Do(() =>
        {
            foreach (View button in _host.Buttons)
            {
                (button.WidthRequest, button.HeightRequest) = (80, 28);
            }
        });
        _shown.Settle();
        Wait();
        return answer;
    }

    private void Wait() => _harness.Time.Advance(CardPointerGuard.Length);

    private bool IsSelected => _harness.Ui.Run(() => _host.Selection is { Exists: true });

    private Point OnButton(int index) => _shown.MiddleOf(_host.Buttons[index]);

    private void Click(int index) => _shown.Do(() =>
    {
        PressStart.GetBegan((Button)_host.Buttons[index])?.Invoke(true);
        ((IButtonController)_host.Buttons[index]).SendClicked();
    });

    // The primary selection is put together by itself, not with the copy.
    private Task TakingAsync() => _harness.Ui.Run(() => _host.Selection!.Taking);

    private async Task<string> CopyAllAsync()
    {
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        return await _shown.CopyAsync();
    }

    // ---- What is copied (AC-14, AC-21, AC-23) ----

    [Fact]
    public async Task All_of_a_dialog_is_copied_in_the_order_it_is_read_and_no_button_checkbox_or_finding_is()
    {
        _ = Ask(Push);

        (await CopyAllAsync()).ShouldBe("""
            Push to origin?

            The branch saffron/notes goes to GitHub.

            - one reason
            - another reason

            Hooks are left out.

            It can't be undone.

            Look at it first.
            """.ReplaceLineEndings("\n"));
        await TakingAsync();
        _primary.Taken.ShouldBeEmpty();
    }

    /// <summary>AC-21: what is typed, and all that stands in its place, is nowhere in a selection, whatever has the keyboard.</summary>
    [Fact]
    public async Task What_is_typed_in_a_field_is_in_no_copy()
    {
        _ = Ask(Token);
        _shown.Do(() =>
        {
            _host.Field!.Text = Canary;
            _host.Field.Placeholder = Canary;
        });
        const string said = "GitHub token\n\nSaffron needs a token.\n\nContents  Read and write\nChecks  Read\n\nNothing else.\n\nToken\nIt is kept in the keychain.\nGitHub refused it.";

        (await CopyAllAsync()).ShouldBe(said);
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));
        (await CopyAllAsync()).ShouldBe(said);

        // With the keys in it, both are the password field's own, which copies nothing.
        KeyboardFocus.IsInTextInPlatform = static () => true;
        KeyboardFocus.FieldInPlatform = static () => FieldWithKeys.Password;
        _shown.Key(KeyModifiers.Primary, "A").ShouldBeFalse();
        int copies = _harness.Copied.Count;
        _shown.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
        _harness.Copied.Count.ShouldBe(copies);
        KeyboardFocus.IsInTextInPlatform = null;
        KeyboardFocus.FieldInPlatform = null;

        // From the title over the field to the buttons.
        _shown.Drag(_shown.PointOf("GitHub"), OnButton(1));
        await TakingAsync();
        (await _shown.CopyAsync()).ShouldBe(said);
        _primary.Taken.ShouldBe([said]);

        // As Markdown, and nothing of it in what a menu or a name says.
        _shown.Do(() => _host.Selection!.ToString()!.ShouldNotContain(Canary));
        _harness.Copied.ShouldAllBe(copy => !copy.Contains(Canary, StringComparison.Ordinal));
    }

    /// <summary>DQ-492: as in the thread, Ctrl+C is the field's when something in it is selected, and the dialog's selection has it otherwise.</summary>
    [Theory]
    [InlineData(FieldWithKeys.Selected, false)]
    [InlineData(FieldWithKeys.Password, false)]
    [InlineData(FieldWithKeys.NothingSelected, true)]
    [InlineData(FieldWithKeys.None, true)]
    public async Task Ctrl_C_in_a_field_is_the_fields_only_when_something_in_it_is_selected(FieldWithKeys field, bool isTheDialogs)
    {
        _ = Ask(Token);
        _shown.Drag(_shown.PointOf("GitHub"), _shown.PointOf("GitHub", 6));
        KeyboardFocus.IsInTextInPlatform = () => field != FieldWithKeys.None;
        KeyboardFocus.FieldInPlatform = () => field;

        if (isTheDialogs)
        {
            (await _shown.CopyAsync()).ShouldBe("GitHub");
        }
        else
        {
            _shown.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
            _harness.Copied.ShouldBeEmpty();
        }
    }

    /// <summary>DQ-494: at the foot it would lie over a button of a tall dialog.</summary>
    [Fact]
    public async Task The_notice_of_a_copy_stands_at_the_upper_edge_of_the_window()
    {
        _ = Ask(new DialogRequest(
            "Paste this?", [new DialogRun("rm\\u{200B}")], [], [new DialogButton("No", DialogButtonKind.Ghost)], 0, 0, Text: DialogText.Of("rm\u200b -r")));
        await CopyAllAsync();
        _shown.Settle();

        CopyNotice notice = _harness.Ui.Run(() => ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<CopyNotice>().Single());

        _harness.Ui.Run(() => (notice.IsVisible, notice.Y)).ShouldBe((true, 12));
        _harness.Ui.Run(() => _host.Selection!.Notice).ShouldContain(SelectionSentences.TextHoldsCodes);
    }

    // ---- Tab goes on from a pressed text (DQ-539) ----

    private string Stop => _harness.Ui.Run(() => _harness.Dialogs switch
    {
        { FieldFocused: true } => "field",
        { CheckFocused: true } => "check",
        { FocusedFinding: >= 0 and int finding } => $"finding {finding}",
        { FocusIndex: >= 0 and int button } => $"button {button}",
        _ => "text",
    });

    [Theory]
    [InlineData("The branch", false, "finding 0")]
    [InlineData("The branch", true, "button 1")]
    [InlineData("It was refused", false, "button 0")]
    [InlineData("It was refused", true, "check")]
    public void Tab_goes_to_the_next_stop_after_the_pressed_text_and_back_to_the_one_before(string pressed, bool isBack, string expected)
    {
        _ = Ask(Push with { Problem = "It was refused." });
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));

        _shown.Press(_shown.PointOf(pressed));
        _shown.Release();
        Stop.ShouldBe("button 1", "a press gives the keyboard to nothing");
        _shown.Key(isBack ? KeyModifiers.Shift : KeyModifiers.None, "Tab").ShouldBeTrue();

        Stop.ShouldBe(expected);
    }

    /// <summary>Once: from then on Tab goes on from what has the keyboard, and so it does when that has moved since the press.</summary>
    [Fact]
    public void Tab_goes_on_from_what_has_the_keyboard_once_it_has_moved()
    {
        object holder = new();
        KeyboardFocus.HolderInPlatform = () => holder;
        _ = Ask(Push with { Problem = "It was refused." });
        _shown.Press(_shown.PointOf("It was refused"));
        _shown.Release();
        _shown.Key(KeyModifiers.None, "Tab");
        Stop.ShouldBe("button 0");
        _shown.Key(KeyModifiers.None, "Tab");
        Stop.ShouldBe("button 1");

        _shown.Press(_shown.PointOf("The branch"));
        _shown.Release();
        holder = new object();
        _shown.Key(KeyModifiers.Shift, "Tab");
        Stop.ShouldBe("button 0");
    }

    /// <summary>No key of it answers: only the keyboard goes there.</summary>
    [Fact]
    public void Tab_from_a_pressed_text_answers_nothing_and_its_field_comes_first()
    {
        Task<DialogAnswer> answer = Ask(Token);
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));
        _shown.Press(_shown.PointOf("needs a token"));
        _shown.Release();

        _shown.Key(KeyModifiers.None, "Tab");

        Stop.ShouldBe("field");
        answer.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public void A_press_on_the_field_is_the_fields()
    {
        _ = Ask(Token);
        _shown.Do(() => (_host.Field!.WidthRequest, _host.Field.HeightRequest) = (200, 28));
        _shown.Settle();

        _shown.Press(_shown.MiddleOf(_host.Field!)).ShouldBe(TextPress.Passed);
        _shown.Move(_shown.PointOf("GitHub")).ShouldBeFalse();

        IsSelected.ShouldBeFalse();
    }

    [Fact]
    public async Task A_links_address_is_copied_as_it_is_opened_with_the_captions_that_say_what_is_what()
    {
        _ = Ask(new DialogRequest(
            "Open this link?", [new DialogRun("The agent wrote this link.")], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Open", DialogButtonKind.Filled)], 0, 0,
            DialogWidth.Link, Link: new DialogLink(Address, "xn--mnchen-3ya.example", "m\u00FCnchen.example", new string('w', 400), "a title", "A note."))
        {
            Problem = "It wasn't opened.",
        });

        string copied = await CopyAllAsync();

        string words = _shown.Drawn.Single(static text => text.StartsWith("www", StringComparison.Ordinal));
        words.Length.ShouldBeLessThan(400);
        words.ShouldEndWith(DrawnCells.Cut);
        copied.ShouldBe(
            $"Open this link?\n\nSite  xn--mnchen-3ya.example\n\nReads as  m\u00FCnchen.example\n\nA note.\n\nAddress\n{Address}\n\nThe agent wrote this link.\n\nLink text  {words}\n\nTitle  a title\n\nIt wasn't opened.");

        // Three presses take the address, and nothing else.
        _shown.Press(_shown.PointOf(Address, 3), count: 3);
        _shown.Release();
        (await _shown.CopyAsync()).ShouldBe(Address);
    }

    /// <summary>All of a dialog is one row: three presses take the line that was pressed, a caption with what stands beside it, and no other of the dialog's lines (review of round G).</summary>
    [Theory]
    [InlineData("Site", "Site  xn--mnchen-3ya.example")]
    [InlineData("xn--mnchen", "Site  xn--mnchen-3ya.example")]
    [InlineData("Reads as", "Reads as  m\u00FCnchen.example")]
    [InlineData("Link text", "Link text  the words")]
    [InlineData("the words", "Link text  the words")]
    [InlineData("a title", "Title  a title")]
    [InlineData("A warning", "A warning.")]
    public async Task Three_presses_take_the_line_of_a_link_that_was_pressed(string pressed, string line)
    {
        _ = Ask(new DialogRequest(
            "Open this link?", [new DialogRun("The agent wrote this link.")], [[new DialogRun("A warning.")]], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Open", DialogButtonKind.Filled)], 0, 0,
            DialogWidth.Link, Link: new DialogLink(Address, "xn--mnchen-3ya.example", "m\u00FCnchen.example", "the words", "a title", null)));

        (await ThreePressesAsync(pressed)).ShouldBe(line);
    }

    [Theory]
    [InlineData("Address", "Address  mcp.example")]
    [InlineData("account.example", "Signs you in at  account.example")]
    [InlineData("Client id", "Client id  saffron")]
    [InlineData("a scope", "a scope")]
    public async Task Three_presses_take_the_fact_that_was_pressed(string pressed, string line)
    {
        _ = Ask(new DialogRequest("Sign in?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Open", DialogButtonKind.Filled)], 0, 0, DialogWidth.Wide,
            Details: new DialogDetails(
                [
                    new DialogDetail(DialogDetailKind.Literal, "mcp.example", Label: "Address"),
                    new DialogDetail(DialogDetailKind.Literal, "account.example", Label: "Signs you in at"),
                    new DialogDetail(DialogDetailKind.Literal, "saffron", Label: "Client id"),
                    new DialogDetail(DialogDetailKind.Literal, "a scope"),
                ],
                "More below")));

        (await ThreePressesAsync(pressed)).ShouldBe(line);
    }

    [Theory]
    [InlineData("one reason", "- one reason")]
    [InlineData("another reason", "- another reason")]
    public async Task Three_presses_take_the_point_that_was_pressed(string pressed, string line)
    {
        _ = Ask(Push);

        (await ThreePressesAsync(pressed)).ShouldBe(line);
    }

    private async Task<string> ThreePressesAsync(string on)
    {
        _shown.Press(_shown.PointOf(on, 1), count: 3);
        _shown.Release();
        return await _shown.CopyAsync();
    }

    [Fact]
    public async Task A_text_to_read_is_copied_line_for_line_with_the_codes_it_is_drawn_with()
    {
        _ = Ask(new DialogRequest(
            "Paste this?", [new DialogRun("It has several lines.")], [], [new DialogButton("No", DialogButtonKind.Ghost), new DialogButton("Paste", DialogButtonKind.Filled)], 0, 0,
            Text: DialogText.Of(new string('x', 1_500) + "\n\nrm\u200b -r"))
        {
            Closing = "It runs at once.",
        });

        (await CopyAllAsync()).ShouldBe($"Paste this?\n\nIt has several lines.\n\n{new string('x', 1_500)}\n\nrm\\u{{200B}} -r\n\nIt runs at once.");
        _harness.Ui.Run(() => _host.Selection!.Notice).ShouldContain(SelectionSentences.TextHoldsCodes);
    }

    /// <summary>AC-26: what came from outside is code, Saffron's words are text.</summary>
    [Fact]
    public async Task As_Markdown_an_address_and_a_text_to_read_are_blocks_of_code()
    {
        _ = Ask(new DialogRequest(
            "Paste this?", [new DialogRun("It has several lines.")], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Paste", DialogButtonKind.Filled)], 0, 0, Text: DialogText.Of("# one\n```\n")));
        await CopyAllAsync();

        (await _shown.MarkdownAsync(_host.Selection!)).ShouldStartWith("text:Paste this?\n\nIt has several lines.|lines:# one\n```");
    }

    [Fact]
    public async Task A_file_is_copied_with_its_name_as_it_is_cut_and_not_the_words_beside_it()
    {
        string path = "docs/" + new string('p', 300) + "/plan.md";
        _ = Ask(new DialogRequest(
            path, [], [], [new DialogButton("Close", DialogButtonKind.Ghost)], 0, 0, DialogWidth.File, LiteralTitle: true, File: new DialogFile(FileViewSentences.LinesOf("# Plan\n\n  two\n")), TitleMark: "Read-only"));

        // All of it is the file alone (DQ-495); the path can be dragged over.
        (await CopyAllAsync()).ShouldBe("# Plan\n\n  two");
        string title = _shown.Drawn[0];
        title.Length.ShouldBeLessThan(path.Length);
        _shown.Drag(_shown.PointOf(title), _shown.PointOf("two", 3));
        (await _shown.CopyAsync()).ShouldBe(title + "\n\n# Plan\n\n  two");
    }

    [Fact]
    public async Task What_a_sign_in_asks_for_keeps_what_each_thing_is()
    {
        _ = Ask(new DialogRequest(
            "Sign in to docs?", [new DialogRun("It can act as you.")], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Open", DialogButtonKind.Filled)], 0, 0, DialogWidth.Wide,
            Details: new DialogDetails([DialogDetail.Fact("Service", "auth.example"), DialogDetail.Heading("What it asks for"), DialogDetail.Literal("read:all", "new"), DialogDetail.Warning("The service changed.")], "More below")));

        (await CopyAllAsync()).ShouldBe("Sign in to docs?\n\nIt can act as you.\n\nService  auth.example\n\nWhat it asks for\nread:all\nThe service changed.");
    }

    // ---- It answers nothing (AC-22, places 3 and 4) ----

    /// <summary>Place 3: a dialog's buttons are plain ones.</summary>
    [Fact]
    public void A_press_on_a_button_a_finding_or_the_checkbox_selects_nothing()
    {
        _ = Ask(Push);

        _shown.Press(OnButton(1)).ShouldBe(TextPress.Passed);
        _shown.Move(_shown.PointOf("Push to origin?")).ShouldBeFalse();
        _shown.Release();
        foreach (string words in new[] { "files to go", "Remember this" })
        {
            Label label = _harness.Ui.Run(() => ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Label>().First(label => label.Text == words));
            _shown.Press(_shown.MiddleOf(label)).ShouldBe(TextPress.Passed);
            _shown.Release();
        }

        // Also where one stands beside a line of text, in the smallest window.
        Point line = _shown.PointOf("Look at it first.");
        _shown.Do(() => _host.Buttons[1].TranslationY = line.Y - _host.TextSurface.BoundsOf(_host.Buttons[1]).Center.Y);
        _shown.Press(OnButton(1)).ShouldBe(TextPress.Passed);
        _shown.Move(_shown.PointOf("Push to origin?")).ShouldBeFalse();

        IsSelected.ShouldBeFalse();
    }

    /// <summary>Place 4: a selecting press leaves the keyboard where it is, on the screen as for the dialog.</summary>
    [Fact]
    public void Selecting_moves_no_focus_and_turns_and_opens_nothing()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));
        (int, int, bool, bool, bool) before = Now();

        _shown.Drag(_shown.PointOf("Push to origin?"), OnButton(1));

        IsSelected.ShouldBeTrue();
        Now().ShouldBe(before);
        _keysLeft.ShouldBe(0);
        answer.IsCompleted.ShouldBeFalse();

        (int, int, bool, bool, bool) Now() => _harness.Ui.Run(() =>
            (_harness.Dialogs.FocusIndex, _harness.Dialogs.FocusedFinding, _harness.Dialogs.CheckFocused, _harness.Dialogs.IsChecked, _harness.Dialogs.IsOpen(0)));
    }

    [Fact]
    public async Task Nothing_but_Cancel_is_answered_while_a_selection_is_made_nor_for_a_moment_after()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));
        _shown.Press(_shown.PointOf("Push to origin?"));
        _shown.Move(OnButton(1));

        Click(1);
        _shown.Key(KeyModifiers.None, KeyNames.Enter).ShouldBeTrue();
        answer.IsCompleted.ShouldBeFalse();

        _shown.Release();
        Click(1);
        _shown.Key(KeyModifiers.None, KeyNames.Enter).ShouldBeTrue();
        answer.IsCompleted.ShouldBeFalse();

        Wait();
        Click(1);
        (await answer).Button.ShouldBe(1);
    }

    /// <summary>A press that lets go of a selection is for the text too: the wait begins anew.</summary>
    [Fact]
    public async Task A_press_that_lets_go_of_a_selection_begins_the_wait_again()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));
        _shown.Drag(_shown.PointOf("one reason"), _shown.PointOf("one reason", 3));
        Wait();

        _shown.Press(_shown.PointOf("Look at it first."));
        _shown.Release();
        IsSelected.ShouldBeFalse();
        _shown.Key(KeyModifiers.None, KeyNames.Enter).ShouldBeTrue();
        Click(1);
        answer.IsCompleted.ShouldBeFalse();

        // One that has nothing to let go of begins none.
        Wait();
        _shown.Press(_shown.PointOf("Look at it first."));
        _shown.Release();
        Click(1);
        (await answer).Button.ShouldBe(1);
    }

    [Fact]
    public async Task Cancel_is_answered_at_any_time()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.Press(_shown.PointOf("Push to origin?"));
        _shown.Move(OnButton(1));

        Click(0);

        (await answer).Button.ShouldBe(0);
        _harness.Ui.Run(() => _host.Selection).ShouldBeNull();
    }

    // ---- Its keys and its menu (AC-6a, AC-19, AC-20) ----

    [Fact]
    public async Task Escape_lets_go_of_the_selection_and_the_next_press_cancels()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.Drag(_shown.PointOf("one reason"), _shown.PointOf("one reason", 3));

        _shown.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        (IsSelected, answer.IsCompleted).ShouldBe((false, false));

        // The same press, still held.
        _harness.Keyboard.IsRepeat = true;
        _shown.Key(KeyModifiers.None, KeyNames.Escape);
        answer.IsCompleted.ShouldBeFalse();
        _harness.Keyboard.IsRepeat = false;

        _shown.Key(KeyModifiers.None, KeyNames.Escape);
        (await answer).Button.ShouldBe(0);
    }

    [Fact]
    public void One_place_of_the_window_has_a_selection_and_the_dialogs_goes_with_it()
    {
        using ThreadViewModel thread = _harness.Ui.Run(() =>
        {
            ThreadViewModel made = new(_harness.Services, new ThreadId("under"));
            made.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
                new ThreadHeader(made.Id, "Thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
                [new UserMessageItem(1, "under it")], 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, [])))]));
            _ = made.Selection.SelectAllAsync();
            return made;
        });
        _ = Ask(Push);

        // With nothing selected in it, Ctrl+C is no copy of what is under it.
        _harness.Ui.Run(() => thread.Selection.Exists).ShouldBeTrue();
        _shown.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
        _harness.Copied.ShouldBeEmpty();

        _shown.Drag(_shown.PointOf("one reason"), _shown.PointOf("one reason", 3));
        _harness.Ui.Run(() => (IsSelected, thread.Selection.Exists)).ShouldBe((true, false));

        ThreadSelection selection = _host.Selection!;
        int cleared = _primary.Cleared;
        _shown.Do(_harness.Dialogs.Cancel);
        _harness.Ui.Run(() => (selection.Exists, _host.Selection)).ShouldBe((false, null));
        _primary.Cleared.ShouldBe(cleared + 1);
    }

    [Fact]
    public async Task Its_menu_is_of_the_selection_alone_and_no_key_or_press_answers_while_it_is_open()
    {
        Task<DialogAnswer> answer = Ask(Push);
        _shown.PressSecond(_shown.PointOf("one reason")).ShouldBeFalse();
        _shown.Drag(_shown.PointOf("one reason"), _shown.PointOf("one reason", 3));
        Wait();

        _shown.PressSecond(_shown.PointOf("one reason", 1)).ShouldBeTrue();
        _harness.Ui.Run(() => _host.TextMenu.Items.Select(static item => item.Text).ToArray()).ShouldBe([SelectionSentences.Copy, SelectionSentences.CopyAsMarkdown, SelectionSentences.SelectAll]);

        // Its rows have the keyboard: these are theirs.
        _shown.Key(KeyModifiers.None, KeyNames.Enter).ShouldBeFalse();
        _shown.Key(KeyModifiers.None, KeyNames.Tab).ShouldBeFalse();
        Click(1);
        answer.IsCompleted.ShouldBeFalse();

        _shown.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        (_harness.Ui.Run(() => _host.TextMenu.IsOpen), IsSelected, answer.IsCompleted).ShouldBe((false, true, false));
        _keysLeft.ShouldBe(0);
        Click(1);
        answer.IsCompleted.ShouldBeFalse("the press that closed it was for the menu");
        Wait();
        Click(1);
        (await answer).Button.ShouldBe(1);
    }

    /// <summary>A platform selects all of a field it gives the keyboard to, and that would let go of the dialog's selection.</summary>
    [Fact]
    public void A_field_gets_the_keyboard_back_with_nothing_selected_in_it()
    {
        List<VisualElement> given = [];
        KeyboardFocus.GiveToFieldInPlatform = field =>
        {
            given.Add(field);
            return true;
        };
        _ = Ask(Token);
        given.Clear();
        _shown.Drag(_shown.PointOf("GitHub"), _shown.PointOf("keychain"));

        _shown.PressSecond(_shown.PointOf("needs")).ShouldBeTrue();
        KeyboardFocus.IsInPlatform = static view => view is PopupMenuView;
        _shown.Key(KeyModifiers.None, "Escape").ShouldBeTrue();

        given.ShouldBe([_host.Field!]);
        IsSelected.ShouldBeTrue();
    }

    /// <summary>The platform moved the keyboard since, by itself: the menu gives it back to where it was, not to the button that had it before that.</summary>
    [Fact]
    public void The_menu_gives_the_keyboard_back_to_what_had_it_when_it_opened()
    {
        List<VisualElement> given = [];
        KeyboardFocus.GiveToFieldInPlatform = field =>
        {
            given.Add(field);
            return true;
        };
        _ = Ask(Token);
        _shown.Drag(_shown.PointOf("GitHub"), _shown.PointOf("keychain"));
        _shown.Do(() => _harness.Dialogs.FocusMoved(1));

        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _host.Field);
        _shown.PressSecond(_shown.PointOf("needs")).ShouldBeTrue();
        KeyboardFocus.IsInPlatform = static view => view is PopupMenuView;
        given.Clear();
        _shown.Key(KeyModifiers.None, "Escape").ShouldBeTrue();

        given.ShouldBe([_host.Field!]);
    }

    [Fact]
    public void A_new_dialog_has_nothing_of_the_one_before()
    {
        _ = Ask(Push);
        _shown.Drag(_shown.PointOf("one reason"), _shown.PointOf("one reason", 3));
        _shown.PressSecond(_shown.PointOf("one reason", 1)).ShouldBeTrue();
        _shown.Do(_harness.Dialogs.Cancel);

        _ = Ask(Token);

        (IsSelected, _harness.Ui.Run(() => _host.TextMenu.IsOpen)).ShouldBe((false, false));
        _shown.Drawn.ShouldNotContain("one reason");
    }
}
