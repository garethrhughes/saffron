using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, part 2: the menu of a thread's text; what opens it, what is in it, what an entry copies, and what it never does.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ThreadTextMenuTests : IDisposable
{
    private const double High = 900;
    private const string Canary = "canary-7f3a";

    public void Dispose()
    {
        KeyboardStop.Reset();
        KeyboardFocus.LeaveInPlatform = null;
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.HolderInPlatform = null;
        DialogHost.CaptureFocus = null;
    }

    private static UserMessageItem Message(long seq, string text) => new(seq, text);

    private static AgentMessageItem Reply(long seq, params string[] paragraphs) =>
        new(seq, [.. paragraphs.Select(text => new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)]))], IsStreaming: false, WasInterrupted: false);

    private static ApprovalCard Card(long seq) => new(seq, CallSeq: seq - 1, "Bash", ToolKind.Command, "npm install", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    private static ToolCallItem Ran(long seq, string command, CommandState state = CommandState.Exited, bool isWhole = true, bool codes = false, string? target = null) =>
        Command(seq, target ?? command, state == CommandState.Running ? ToolCallStatus.Running : ToolCallStatus.Succeeded) with
        {
            Run = new CommandRun(command, state, state == CommandState.Exited ? 0 : null, CommandActor.Assistant, ActorName: null) { IsWhole = isWhole, HoldsCodes = codes },
        };

    private static Point OnRow(ShownThread thread, int row) => new(100, thread.ViewOf(row).Y - thread.List.ScrollY + (thread.ViewOf(row).Height / 2));

    private static async Task<string> NoticeAsync(ShownThread thread, string entry)
    {
        int said = thread.Said.Count;
        thread.Choose(entry);
        await thread.Harness.Ui.Until(() => thread.Said.Count > said);
        return thread.Selection.Notice;
    }

    // ---- What is in it, and what opens it ----

    [Fact]
    public void Each_kind_of_row_has_its_own_entries()
    {
        using ShownThread thread = new(High, Message(1, "mine"), Reply(2, "theirs"), Ran(3, "ls"), new ToolCallItem(4, "Read", ToolKind.File, "a.txt", ToolCallStatus.Succeeded, null));

        EntriesOf(0).ShouldBe(["Copy message", "Select all"]);
        EntriesOf(1).ShouldBe(["Copy reply", "Copy reply as Markdown", "Select all"]);
        EntriesOf(2).ShouldBe(["Copy command", "Copy output", "Select all"]);
        EntriesOf(3).ShouldBe(["Copy call", "Select all"]);

        string[] EntriesOf(int row)
        {
            thread.PressSecond(OnRow(thread, row)).ShouldBeTrue();
            string[] entries = thread.Entries;
            thread.Menu.Items[^1].StartsGroup.ShouldBeTrue();
            thread.Do(thread.Menu.Close);
            return entries;
        }
    }

    /// <summary>AC-8b: on the selection nothing changes; beside it, it goes, and with it the primary selection.</summary>
    [Fact]
    public async Task A_right_press_on_the_selection_keeps_it_and_one_beside_it_lets_go()
    {
        using ShownThread thread = new(High, Message(1, "some text"), Message(2, "other"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        await thread.Selection.Taking;
        int cleared = thread.Primary.Cleared;

        thread.PressSecond(thread.PointOf(0, 2)).ShouldBeTrue();

        thread.Entries.ShouldBe(["Copy", "Copy as Markdown", "Select all"]);
        (thread.Primary.Taken.Count, thread.Primary.Cleared).ShouldBe((1, cleared));
        (await thread.ChooseCopyAsync("Copy")).ShouldBe("some");
        thread.Selection.Exists.ShouldBeTrue();

        thread.PressSecond(thread.PointOf(0, 7)).ShouldBeTrue();

        thread.Selection.Exists.ShouldBeFalse();
        thread.Entries.ShouldBe(["Copy message", "Select all"]);
        (thread.Primary.Taken.Count, thread.Primary.Cleared).ShouldBe((1, cleared + 1));
    }

    /// <summary>AC-7a: not on a card, nor in empty room; the selection goes as with any press beside it, and the press isn't taken from what is there.</summary>
    [Fact]
    public async Task It_opens_on_text_alone()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 6));

        thread.PressSecond(OnRow(thread, 1)).ShouldBeFalse();
        (thread.Menu.IsOpen, thread.Selection.Exists).ShouldBe((false, false));

        thread.PressSecond(new Point(100, High - 1)).ShouldBeFalse();
        thread.Menu.IsOpen.ShouldBeFalse();

        using ShownThread alone = new(High, Message(1, "before"));
        alone.PressSecond(new Point(100, High - 1)).ShouldBeFalse("the room below the last text");
        alone.Menu.IsOpen.ShouldBeFalse();
    }

    /// <summary>AC-6c: the main button is down; the drag goes on.</summary>
    [Fact]
    public async Task A_right_press_during_a_drag_is_nobodys()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));

        thread.PressSecond(thread.PointOf(0, 2)).ShouldBeTrue();

        (thread.Menu.IsOpen, thread.List.IsSelecting).ShouldBe((false, true));
        thread.Move(thread.PointOf(0, 9)).ShouldBeTrue();
        await thread.ReleaseAsync();
        (await thread.CopyAsync()).ShouldBe("some text");
    }

    [Theory]
    [InlineData(KeyModifiers.None, KeyNames.Menu)]
    [InlineData(KeyModifiers.Shift, KeyNames.F10)]
    public async Task The_keys_open_it_for_the_selection_or_for_the_newest_text_in_view(KeyModifiers modifiers, string key)
    {
        using ShownThread thread = new(High, Message(1, "some text"), Reply(2, "the last"));

        thread.Key(modifiers, key).ShouldBeTrue();
        thread.Entries.ShouldBe(["Copy reply", "Copy reply as Markdown", "Select all"]);
        thread.Menu.At.Y.ShouldBe(thread.ViewOf(1).Y + thread.ViewOf(1).Height - thread.List.ScrollY);
        thread.Do(thread.Menu.Close);

        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.Key(modifiers, key).ShouldBeTrue();
        thread.Entries.ShouldBe(["Copy", "Copy as Markdown", "Select all"]);
        thread.Menu.At.X.ShouldBe(thread.PointOf(0, 4).X);
    }

    [Fact]
    public void The_keys_open_it_for_the_row_that_has_the_keyboard_and_not_for_a_card()
    {
        using ShownThread thread = new(High, Ran(1, "ls"), Reply(2, "the last"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        View focused = thread.ViewOf(0);
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, focused) || ReferenceEquals(view, thread.List);

        thread.Key(KeyModifiers.None, KeyNames.Menu).ShouldBeTrue();
        thread.Entries[0].ShouldBe("Copy command");
        thread.Do(thread.Menu.Close);

        focused = thread.ViewOf(2);
        thread.Key(KeyModifiers.None, KeyNames.Menu).ShouldBeFalse();
        thread.Menu.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void The_keys_are_not_the_threads_while_something_else_has_the_keyboard()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        KeyboardFocus.IsInPlatform = static _ => false;
        KeyboardFocus.HolderInPlatform = static () => "a button in the side panel";

        thread.Key(KeyModifiers.Shift, KeyNames.F10).ShouldBeFalse();
        thread.Menu.IsOpen.ShouldBeFalse();
    }

    // ---- What an entry copies ----

    /// <summary>AC-4a and AC-4b: the command as it was approved, and not what the row shows of it.</summary>
    [Fact]
    public async Task Copy_command_is_the_whole_command_and_says_what_the_row_doesnt_show()
    {
        using ShownThread thread = new(High, Ran(1, "ls -la"), Ran(2, "echo one\necho two\n", target: "echo one echo two"), Ran(3, new string('x', 400)));

        thread.PressSecond(OnRow(thread, 0));
        (await thread.ChooseCopyAsync("Copy command")).ShouldBe("ls -la");
        thread.Selection.Notice.ShouldBeEmpty();
        thread.Said[^1].ShouldBe("Copied");

        thread.PressSecond(OnRow(thread, 1));
        (await thread.ChooseCopyAsync("Copy command")).ShouldBe("echo one\necho two");
        thread.Selection.Notice.ShouldBe("Copied 2 lines, more than the row shows.");

        thread.PressSecond(OnRow(thread, 2));
        (await thread.ChooseCopyAsync("Copy command")).Length.ShouldBe(400);
        thread.Selection.Notice.ShouldBe("Copied the whole command, more than the row shows.");
    }

    /// <summary>AC-4a.3.</summary>
    [Fact]
    public async Task A_copied_command_with_codes_says_that_it_isnt_the_one_that_ran()
    {
        using ShownThread thread = new(High, Ran(1, @"echo \u{202E}x", codes: true));
        thread.PressSecond(OnRow(thread, 0));

        (await thread.ChooseCopyAsync("Copy command")).ShouldBe(@"echo \u{202E}x");

        thread.Selection.Notice.ShouldBe("It holds codes for hidden characters, so it isn't the command as it ran.");
    }

    /// <summary>AC-4a.1 and AC-8c: dimmed, with why, told to a screen reader; choosing it does nothing and leaves the menu.</summary>
    [Theory]
    [InlineData(CommandState.NotStarted, true, "The command hasn't run.")]
    [InlineData(CommandState.NotStarted, false, "The command hasn't run.")]
    [InlineData(CommandState.Exited, false, "The whole command isn't kept.")]
    [InlineData(CommandState.Running, false, "The whole command isn't kept.")]
    public void Copy_command_is_dimmed_where_there_is_no_whole_command_that_ran(CommandState state, bool isWhole, string why)
    {
        using ShownThread thread = new(High, Ran(1, "ls", state, isWhole));
        thread.PressSecond(OnRow(thread, 0));

        thread.Menu.Items[0].DimmedBecause.ShouldBe(why);
        thread.Choose("Copy command");

        thread.Menu.IsOpen.ShouldBeTrue();
        thread.Harness.Copied.ShouldBeEmpty();
        thread.Said.ShouldBe([why]);

        PopupMenuView view = new() { Items = thread.Menu.Items };
        ContentButton button = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().First();
        SemanticProperties.GetDescription(button).ShouldBe("Copy command, " + why);
        button.IsEnabled.ShouldBeTrue("a disabled one can't be reached to hear it");
    }

    /// <summary>AC-4g: what the opened row would show, read without opening it.</summary>
    [Fact]
    public async Task Copy_output_reads_a_closed_rows_output_and_opens_nothing()
    {
        using ShownThread thread = new(High, Ran(1, "ls"), Ran(2, "big"), Ran(3, "quiet"));
        FakeOutputs(thread)[1] = new ToolOutput(["one", "two"], Truncated: false);
        FakeOutputs(thread)[2] = new ToolOutput(["one", "two"], Truncated: true);
        FakeOutputs(thread)[3] = new ToolOutput([], Truncated: false);

        thread.PressSecond(OnRow(thread, 0));
        (await thread.ChooseCopyAsync("Copy output")).ShouldBe("one\ntwo");
        thread.Selection.Notice.ShouldBe("Copied 2 lines, more than the screen shows.");
        ((ToolCallRow)thread.Row(0)).IsOpen.ShouldBeFalse();

        thread.PressSecond(OnRow(thread, 1));
        string cut = await thread.ChooseCopyAsync("Copy output");
        cut.ShouldBe(string.Join('\n', ToolCallRow.Kept(FakeOutputs(thread)[2]).Lines.Select(line => line.Text)));
        thread.Selection.Notice.ShouldEndWith("The output was cut: some of it isn't in the copy.");

        int copied = thread.Harness.Copied.Count;
        thread.PressSecond(OnRow(thread, 2));
        (await NoticeAsync(thread, "Copy output")).ShouldBe("Not copied. No output.");
        thread.Harness.Copied.Count.ShouldBe(copied);
    }

    /// <summary>AC-8c: with nothing to copy the reason is one of Saffron's own sentences.</summary>
    [Fact]
    public async Task Copy_output_says_why_there_is_none()
    {
        using ShownThread thread = new(High, Ran(1, "gone"), Ran(2, "build", CommandState.Running));

        thread.PressSecond(OnRow(thread, 0));
        (await NoticeAsync(thread, "Copy output")).ShouldBe("Not copied. No output kept.");
        thread.PressSecond(OnRow(thread, 1));
        (await NoticeAsync(thread, "Copy output")).ShouldBe("Not copied. No output yet.");

        thread.Harness.Copied.ShouldBeEmpty();
    }

    /// <summary>AC-4f: what is held at the press, for a command that goes on writing.</summary>
    [Fact]
    public async Task Copy_output_of_a_running_command_is_what_is_held_at_the_press()
    {
        using ShownThread thread = new(High, Ran(1, "build", CommandState.Running));
        thread.Apply(new ToolOutputChanged(1, "one\ntwo") { FirstLine = 7 });
        thread.PressSecond(OnRow(thread, 0));
        thread.Apply(new ToolOutputChanged(1, "one\ntwo\nthree") { FirstLine = 7 });

        (await thread.ChooseCopyAsync("Copy output")).ShouldBe("one\ntwo\nthree");

        thread.Selection.Notice.ShouldBe("Copied 3 lines, more than the screen shows. The output was cut: some of it isn't in the copy.");
        thread.Selection.NoticeWarns.ShouldBeTrue("not all of it is in the copy");
        ((ToolCallRow)thread.Row(0)).IsOpen.ShouldBeFalse();
    }

    /// <summary>AC-4e: a read that comes late is dropped once something else was copied.</summary>
    [Fact]
    public async Task The_last_copy_wins()
    {
        using ShownThread thread = new(High, Ran(1, "ls"));
        FakeOutputs(thread)[1] = new ToolOutput(["late"], Truncated: false);
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        thread.Harness.World.Threads.HoldToolOutput = hold;
        thread.PressSecond(OnRow(thread, 0));
        Task late = Task.CompletedTask;
        thread.Do(() => late = thread.Thread.Copies.OutputAsync(1, static _ => true));

        (await thread.ChooseCopyAsync("Copy command")).ShouldBe("ls");
        hold.SetResult();
        await late;

        thread.Harness.Copied.ShouldBe(["ls"]);
    }

    /// <summary>AC-4e: the most there is to a copy holds for each entry.</summary>
    [Theory]
    [InlineData("Copy command")]
    [InlineData("Copy output")]
    public async Task Too_much_is_not_copied(string entry)
    {
        using ShownThread thread = new(High, Ran(1, "a longer one"));
        FakeOutputs(thread)[1] = new ToolOutput(["a longer one"], Truncated: false);
        thread.Selection.MostCharacters = 5;
        thread.PressSecond(OnRow(thread, 0));

        (await NoticeAsync(thread, entry)).ShouldStartWith("Not copied: that is more than");

        thread.Harness.Copied.ShouldBeEmpty();
    }

    [Fact]
    public async Task Copy_reply_is_all_of_it_and_no_more()
    {
        using ShownThread thread = new(High, Reply(1, "before"), Ran(2, "ls"), Reply(3, "one", "two"), Message(4, "after"));
        thread.PressSecond(thread.PointOf(3, 1)).ShouldBeTrue();

        (await thread.ChooseCopyAsync("Copy reply")).ShouldBe("one\n\ntwo");
        thread.Selection.Exists.ShouldBeFalse();
        thread.Selection.Notice.ShouldBeEmpty();

        thread.PressSecond(thread.PointOf(3, 1));
        (await thread.ChooseCopyAsync("Copy reply as Markdown")).ShouldBe("block:Paragraph:one|+block:Paragraph:two");
        thread.PressSecond(thread.PointOf(4, 1));
        (await thread.ChooseCopyAsync("Copy message")).ShouldBe("after");
    }

    [Fact]
    public async Task Select_all_is_Ctrl_A_and_never_the_primary_selection()
    {
        using ShownThread thread = new(High, Message(1, "one"), Message(2, "two"));
        thread.PressSecond(thread.PointOf(0, 1));

        thread.Choose("Select all");

        (await thread.CopyAsync()).ShouldBe("one\n\ntwo");
        await thread.Selection.Taking;
        thread.Primary.Taken.ShouldBeEmpty();
    }

    /// <summary>AC-4f: by its item, wherever that is by now; and nothing at all once the text is another.</summary>
    [Fact]
    public async Task An_entry_is_for_what_the_menu_was_opened_on()
    {
        using ShownThread thread = new(High, Ran(1, "ls"), Message(2, "some text"));
        thread.PressSecond(OnRow(thread, 0));
        thread.Apply(new ItemReplaced(Ran(1, "rm")));

        (await NoticeAsync(thread, "Copy command")).ShouldBe("Not copied: the text has changed.");

        thread.PressSecond(OnRow(thread, 0));
        thread.Apply(new ItemReplaced(Ran(1, "rm", isWhole: false)));
        (await NoticeAsync(thread, "Copy command")).ShouldBe("Not copied: the text has changed.");

        await thread.DragAsync(thread.PointOf(1, 0), thread.PointOf(1, 4));
        thread.PressSecond(thread.PointOf(1, 2));
        thread.Do(thread.Selection.LetGo);
        thread.Do(() => thread.Selection.Select(At(thread.Row(1), 5), At(thread.Row(1), 9)));

        (await NoticeAsync(thread, "Copy")).ShouldBe("Not copied: the text has changed.");
        thread.Harness.Copied.ShouldBeEmpty();
    }

    // ---- What it never does ----

    /// <summary>AC-6b: nothing of a card is seen under it, none takes a press or a key, and both waits begin anew when it goes.</summary>
    [Fact]
    public void A_card_under_the_menu_is_not_seen_and_waits_again()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        // Nothing is laid out from here on: opening and closing are enough.
        thread.PressSecond(thread.PointOf(0, 2)).ShouldBeTrue();
        thread.Paint();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));

        thread.Harness.TakesPress(() => card.AcceptsPointerPress()).ShouldBe((false, false));
        thread.Harness.TakesPress(() => card.AcceptsKeyPress()).ShouldBe((false, false));

        thread.Do(thread.Menu.Close);
        thread.Paint();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse("its 400 ms begin now");
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    /// <summary>AC-6b: a card that comes while the menu is open takes no press behind it, and waits once it is closed.</summary>
    [Fact]
    public void A_card_that_comes_under_the_menu_takes_no_press()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.PressSecond(thread.PointOf(0, 2));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        thread.Harness.TakesPress(() => card.AcceptsPointerPress()).ShouldBe((false, false));

        thread.Do(thread.Menu.Close);
        thread.Settle();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse("its 400 ms begin now");
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    [Fact]
    public async Task A_right_press_beside_the_menu_only_closes_it()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.PressSecond(thread.PointOf(0, 2));

        thread.PressSecond(thread.PointOf(0, 7)).ShouldBeTrue();

        (thread.Menu.IsOpen, thread.Selection.Exists).ShouldBe((false, true));
    }

    /// <summary>AC-6d.</summary>
    [Fact]
    public async Task Escape_closes_the_menu_alone_and_a_held_one_does_nothing_more()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.PressSecond(thread.PointOf(0, 2));

        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        (thread.Menu.IsOpen, thread.Selection.Exists).ShouldBe((false, true));

        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue("nobody else has it");
        thread.Selection.Exists.ShouldBeTrue();

        thread.Harness.Keyboard.IsRepeat = false;
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        thread.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>AC-6c: the key that chose an entry goes on repeating as what had the keyboard has it again, such as a call's row, which would open and close.</summary>
    [Theory]
    [InlineData(KeyNames.Enter)]
    [InlineData(KeyNames.Space)]
    public void The_key_that_chose_an_entry_presses_nothing_else_while_it_is_held(string key)
    {
        using ShownThread thread = new(High, Ran(1, "ls"));
        thread.PressSecond(OnRow(thread, 0));
        thread.Key(KeyModifiers.None, key).ShouldBeFalse("it is the entry's");
        thread.Choose("Copy command");

        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, key).ShouldBeTrue("nobody else has it");
        thread.Harness.Keyboard.IsRepeat = false;
        thread.Key(KeyModifiers.None, key).ShouldBeFalse("pressed anew it is for what has the keyboard");
        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, key).ShouldBeFalse("and so is what it goes on to do");
    }

    /// <summary>AC-6e.</summary>
    [Theory]
    [InlineData("another thread")]
    [InlineData("hidden")]
    [InlineData("a dialog")]
    public void It_closes_when_the_thread_goes_or_a_dialog_comes(string what)
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.PressSecond(thread.PointOf(0, 2));

        switch (what)
        {
            case "another thread":
                thread.Leave();
                break;
            case "hidden":
                thread.Do(() => thread.List.IsVisible = false);
                break;
            default:
                thread.Do(() => AskSomething(thread));
                break;
        }

        (thread.Menu.IsOpen, thread.List.HasMenu).ShouldBe((false, false));
        thread.Harness.Copied.ShouldBeEmpty();
    }

    /// <summary>AC-6c: back to where it was, before the menu goes; to nothing where that has gone or a dialog takes it.</summary>
    [Theory]
    [InlineData("still there", "back")]
    [InlineData("gone", "back left")]
    [InlineData("a dialog comes", "left")]
    [InlineData("the user took it elsewhere", "")]
    public void The_keyboard_goes_back_where_it_was(string what, string expected)
    {
        List<string> did = [];
        using ShownThread thread = new(High, Message(1, "some text"));
        DialogHost.CaptureFocus = () => () =>
        {
            thread.Menu.IsOpen.ShouldBeTrue("what is hidden gives its keyboard to the next that takes it");
            did.Add("back");
            return what != "gone";
        };
        KeyboardFocus.LeaveInPlatform = () => did.Add("left");
        thread.PressSecond(thread.PointOf(0, 2));
        did.Clear();

        if (what == "a dialog comes")
        {
            thread.Do(() => AskSomething(thread));
        }
        else
        {
            thread.Menu.HasKeys = () => what != "the user took it elsewhere";
            thread.Do(thread.Menu.Close);
        }

        string.Join(' ', did).ShouldBe(expected);
    }

    /// <summary>AC-6c: a list uses its views again, and the one that had the keyboard may be another row's by now.</summary>
    [Fact]
    public void The_keyboard_isnt_given_to_a_view_that_shows_another_row()
    {
        List<string> did = [];
        using ShownThread thread = new(High, Ran(1, "ls"), Ran(2, "rm"));
        View focused = thread.ViewOf(0);
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, focused) || ReferenceEquals(view, thread.List) || ReferenceEquals(view, thread.List.Content);
        DialogHost.CaptureFocus = () => () =>
        {
            did.Add("back");
            return true;
        };
        KeyboardFocus.LeaveInPlatform = () => did.Add("left");
        thread.Key(KeyModifiers.None, KeyNames.Menu).ShouldBeTrue();

        thread.Do(() => focused.BindingContext = thread.Row(1));
        thread.Do(thread.Menu.Close);

        did.ShouldBe(["left"]);
    }

    [Fact]
    public async Task The_keys_of_its_entries_choose_them_and_others_do_nothing()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.PressSecond(thread.PointOf(0, 2));

        (await thread.CopyAsync()).ShouldBe("some");
        thread.Menu.IsOpen.ShouldBeFalse();

        thread.PressSecond(thread.PointOf(0, 7));
        thread.Key(KeyModifiers.Primary, "C").ShouldBeTrue();
        thread.Menu.IsOpen.ShouldBeTrue("a message's menu has no entry with that key");
        thread.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        thread.Menu.IsOpen.ShouldBeFalse();
        thread.Selection.Exists.ShouldBeTrue();
        thread.Harness.Copied.ShouldBe(["some"]);
    }

    /// <summary>AC-8a and AC-8c: neither the menu, what it says nor the log ever holds the text.</summary>
    [Fact]
    public async Task Nothing_of_the_menu_says_the_text()
    {
        using ShownThread thread = new(High, Message(1, Canary), Reply(2, Canary), Ran(3, Canary));
        FakeOutputs(thread)[3] = new ToolOutput([Canary], Truncated: false);
        for (int row = 0; row < 3; row++)
        {
            thread.PressSecond(OnRow(thread, row));
            foreach (string entry in thread.Entries.Where(entry => entry != "Select all"))
            {
                if (!thread.Menu.IsOpen)
                {
                    thread.PressSecond(OnRow(thread, row));
                }

                foreach (PopupMenuItem item in thread.Menu.Items)
                {
                    item.ToString().ShouldNotContain(Canary);
                }

                (await thread.ChooseCopyAsync(entry)).ShouldContain(Canary);
                thread.Said.ShouldAllBe(said => !said.Contains(Canary));
                thread.Selection.Notice.ShouldNotContain(Canary);
            }
        }

        thread.Menu.ToString()!.ShouldNotContain(Canary);
        thread.Harness.Failures.ShouldBeEmpty();
        new ThreadCopy(Canary).ToString().ShouldNotContain(Canary);
    }

    /// <summary>AC-4e: a link's address goes the one way too, so a copy still being put together doesn't take its place.</summary>
    [Fact]
    public async Task A_slow_copy_does_not_take_the_place_of_a_links_address()
    {
        const string address = "https://example.test/p";
        using ShownThread thread = new(High, new AgentMessageItem(1, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("a link", Link: new TextLink(address, "example.test"))])], IsStreaming: false, WasInterrupted: false));
        TaskCompletionSource<ThreadCopy> made = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task slow = thread.Harness.Ui.Run(() => thread.Selection.CopyAsync(() => made.Task));

        thread.Do(() =>
        {
            AgentBlockRow row = (AgentBlockRow)thread.Row(0);
            row.OpenLink!(row.Block!.Spans[0].Link!, "a link");
        });
        thread.Do(() => thread.Harness.Dialogs.Choose(ReplyLinkSentences.CopyButton));
        await thread.Harness.Ui.Until(() => thread.Harness.Copied.Count > 0);
        made.SetResult(new ThreadCopy("the slow one"));
        await slow;

        thread.Harness.Copied.ShouldBe([address]);
        thread.Said.ShouldContain("Copied");
    }

    private static void AskSomething(ShownThread thread) =>
        _ = thread.Harness.Dialogs.AskAsync(new DialogRequest("Delete it?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0));

    private static Dictionary<long, ToolOutput> FakeOutputs(ShownThread thread) => thread.Harness.World.Threads.ToolOutputs;
}
