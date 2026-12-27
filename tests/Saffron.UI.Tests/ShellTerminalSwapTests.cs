using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What belongs to one shell and ends with it, what only the user's own act does, and what a failure leaves (the reviews of stream B, 2026-12-27).</summary>
public sealed partial class ShellTerminalTests
{
    private static readonly ShellKey PasteKey = ShellKey.Of("V", ShellModifiers.Control | ShellModifiers.Shift);

    // ---- Another shell in the view ----

    [Fact]
    public async Task Nothing_of_a_shell_stays_when_another_comes_or_none()
    {
        await ShownAsync();
        _shells.SelectAll(_shell);
        await SettleAsync();
        ShellId second = Open();
        List<(bool HasSelection, string Last)> changes = [];
        _view.SelectionChanged += () => changes.Add((_view.HasSelection, _surface.Told[^1]));

        // The platform is told before anything of the next one is asked for.
        Do(() =>
        {
            _view.Shell = second;
            _surface.Told[^1].ShouldBe("clear");
            changes.ShouldBe([(false, "clear")]);
        });

        Do(() => _view.Shell = null);
        _surface.Told[^1].ShouldBe("clear");
        _view.Session.ShouldBeNull();
        _view.HasSelection.ShouldBeFalse();
    }

    [Fact]
    public async Task A_yes_to_a_paste_is_only_for_the_shell_it_was_asked_of()
    {
        await ShownAsync();
        ShellPasteQuestion? asked = null;
        _view.PasteAsked += question => asked = question;
        _shells.NextPasteAsks = true;
        Do(() => _view.Dropped("ls\n"));
        await _ui.Until(() => asked is not null);
        ShellId second = Open();

        // The other shell has a question of its own, and the fake gives both the same name.
        Do(() => _view.Shell = second);
        ShellPasteQuestion first = asked!;
        _shells.NextPasteAsks = true;
        Do(() => _view.Dropped("rm\n"));
        await _ui.Until(() => asked!.Shell == second);
        Do(() => _view.ConfirmPaste(first.Shell, first.Asks.Id));
        Input.ShouldBeEmpty();

        Do(() => _view.ConfirmPaste(second, asked!.Asks.Id));
        await _ui.Until(() => Input.Any());
        Input.ShouldBe([new FakeUserShells.TextPasted(second, "rm\n", Confirmed: true)]);
    }

    [Fact]
    public async Task A_frame_and_speech_of_the_shell_before_that_come_late_are_not_shown()
    {
        await ShownAsync();
        Do(_view.Read);
        ShellId second = Open();
        _shells.Show(second, "second");
        ShellSession first = _view.Session!;
        IDisposable held = _ui.Hold();
        Task queued = _ui.QueuedAsync();
        _shells.Show(_shell, "late");
        await queued;
        queued = _ui.QueuedAsync();
        _shells.Speak(_shell, new ShellSpoken("late", 4));
        await queued;

        _view.Shell = second;
        held.Dispose();
        await first.Watching.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await SettleAsync();

        _surface.Pictures.ShouldAllBe(picture => picture.Frame.Rows[0].Runs.Length == 0 || picture.Frame.Rows[0].Runs[0].Text != "late");
        _surface.Spoken.ShouldAllBe(spoken => spoken.Text != "late");
    }

    [Fact]
    public async Task A_paste_that_waits_ends_with_its_shell_and_so_does_what_was_typed_after_it()
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        Do(() =>
        {
            _view.Pressed(PasteKey);
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
        });
        ShellId second = Open();

        int posts = _ui.Posts;
        Do(() => _view.Shell = second);
        _surface.Cancelled.ShouldBeTrue();
        await _ui.Until(() => _ui.Posts > posts);
        clipboard.SetResult("late");
        Do(() => _view.Pressed(ShellKey.Of("x")));

        Input.ShouldBe([new FakeUserShells.KeySent(second, ShellKey.Of("x"))]);
    }

    /// <summary>The paste was made, and the view hears of it only once another shell is in it.</summary>
    [Fact]
    public async Task What_was_typed_after_a_paste_goes_to_no_shell_once_the_view_has_left_it()
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        Do(() =>
        {
            _view.Pressed(PasteKey);
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
        });
        ShellId second = Open();
        IDisposable held = _ui.Hold();
        Task queued = _ui.QueuedAsync();
        clipboard.SetResult("rm");
        await queued;

        _view.Shell = second;
        held.Dispose();

        Input.ShouldBe([new FakeUserShells.TextPasted(_shell, "rm", Confirmed: false)]);
    }

    [Fact]
    public async Task Scrolling_past_the_edge_ends_with_the_shell()
    {
        await ShownAsync();
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3), -30, ShellModifiers.None));
        _time.ArmedTimers.ShouldBe(1);

        Do(() => _view.Shell = null);

        _time.ArmedTimers.ShouldBe(0);
    }

    // ---- The desktop's own selection: only when the user selects ----

    [Theory]
    [InlineData(-6.0)]
    [InlineData(6.0)]
    public async Task A_press_above_or_under_the_text_selects_nothing(double beyond)
    {
        await ShownAsync();
        double y = beyond < 0 ? 10 + beyond : 10 + ShellGrid.RowTop(5) + beyond;

        Do(() => _view.PressedAt(X(3), y, ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3) + 1, y + 1, ShellModifiers.None));
        _time.ArmedTimers.ShouldBe(0);
        Do(() => _view.LetGoAt(X(3) + 1, y + 1, ShellMouseButton.Left, ShellModifiers.None));

        Now().Selection.ShouldBeNull();
    }

    [Fact]
    public async Task Output_that_scrolls_under_a_press_selects_nothing()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { TopLine = 40, EndLine = 45 });
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));

        await ShowAsync(frame => frame with { TopLine = 43, EndLine = 48 });
        Do(() => _view.LetGoAt(X(3), Y(2), ShellMouseButton.Left, ShellModifiers.None));

        Now().Selection.ShouldBeNull();
    }

    [Fact]
    public async Task A_selection_that_was_there_before_is_not_offered_again()
    {
        SlowSelection screens = new();
        await ShownWithAsync(screens);
        _view.HasSelection.ShouldBeTrue();

        // A press alone, whose frame hasn't come: the view still shows the old one as the button goes up.
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.LetGoAt(X(3), Y(2), ShellMouseButton.Left, ShellModifiers.None));

        screens.Uses.ShouldBeEmpty();
    }

    /// <summary>Infosec L-1, as in a thread (feature 0048): all of a shell at once is nothing the user picked out, so the desktop's other programs don't get it. What was selected by hand before is there still.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Select_all_is_not_offered_to_the_desktop(bool hasSelected)
    {
        await ShownAsync();
        if (hasSelected)
        {
            Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
            Do(() => _view.MovedTo(X(9), Y(2), ShellModifiers.None));
            _shells.SetSelectionText(_shell, "by hand");
            Do(() => _view.LetGoAt(X(9), Y(2), ShellMouseButton.Left, ShellModifiers.None));
            await SettleAsync();
            await _ui.Until(() => _surface.Written.Count > 0);
        }

        _shells.SetSelectionText(_shell, "all");
        Do(_view.SelectAll);
        await SettleAsync();
        _view.HasSelection.ShouldBeTrue();

        // Everything is written in its order: a copy made after it is there, and no "all" for the middle button before it.
        Do(_view.Copy);
        await _ui.Until(() => _surface.Written.Any(written => written.Item1 == ShellClipboard.Copied));
        _surface.Written.ShouldBe(hasSelected ? [(ShellClipboard.Selected, "by hand"), (ShellClipboard.Copied, "all")] : [(ShellClipboard.Copied, "all")]);
    }

    [Fact]
    public async Task Once_the_button_is_up_nothing_more_is_selected_or_scrolled()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { TopLine = 40, EndLine = 45 });
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3), -30, ShellModifiers.None));
        _time.ArmedTimers.ShouldBe(1);

        Do(() => _view.LetGoAt(X(3), -30, ShellMouseButton.Left, ShellModifiers.None));
        _time.ArmedTimers.ShouldBe(0);
        ShellSelection made = Now().Selection!;

        Do(() => _view.MovedTo(X(9), Y(3), ShellModifiers.None));
        Now().Selection.ShouldBe(made);
    }

    [Fact]
    public async Task The_step_past_the_edge_ends_when_the_pointer_comes_back()
    {
        await ShownAsync();
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3), -30, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3), Y(1), ShellModifiers.None));

        _time.ArmedTimers.ShouldBe(0);
    }

    [Fact]
    public async Task A_new_selection_and_its_end_are_told()
    {
        await ShownAsync();
        List<bool> told = [];
        _view.SelectionChanged += () => told.Add(_view.HasSelection);

        _shells.SelectAll(_shell);
        await SettleAsync();
        await ShowAsync(frame => frame with { Cursor = null });
        _shells.ClearSelection(_shell);
        await SettleAsync();

        told.ShouldBe([true, false]);
    }

    // ---- What a paste holds up ----

    [Theory]
    [InlineData("asks", "keys", true)]
    [InlineData("asks", "wheel", false)]
    [InlineData("refused", "keys", true)]
    [InlineData("refused", "nothing", false)]
    [InlineData("refused", "scroll", false)]
    [InlineData("late", "text", true)]
    public async Task What_was_typed_after_a_paste_that_is_not_made_is_said_to_be_dropped(string outcome, string after, bool isDropped)
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        List<bool> said = [];
        _view.PasteAsked += question => said.Add(question.IsTypingDropped);
        _view.PasteRefused += failure => said.Add(failure.IsTypingDropped);
        _shells.NextPasteAsks = outcome == "asks";
        Do(() =>
        {
            _view.Pressed(PasteKey);
            switch (after)
            {
                case "keys":
                    _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
                    break;
                case "scroll":
                    _view.Pressed(ShellKey.Of(ShellKeyName.PageUp, ShellModifiers.Shift));
                    break;
                case "text":
                    _view.Typed("é");
                    break;
                case "wheel":
                    _view.Wheeled(3, X(1), Y(1), ShellModifiers.None);
                    break;
                default:
                    break;
            }
        });

        if (outcome == "late")
        {
            ShellSession.ClipboardPatience.ShouldBe(TimeSpan.FromSeconds(2));
            _time.Advance(ShellSession.ClipboardPatience);
        }
        else
        {
            clipboard.SetResult(outcome == "asks" ? "ls\n" : new string('a', ShellLimits.MostPasteCharacters + 1));
        }

        await _ui.Until(() => said.Count > 0);
        said.ShouldBe([isDropped]);
        Input.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_mouse_and_the_wheel_wait_for_a_paste_in_their_order()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Mouse = ShellMouseReports.Drags });
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        Do(() =>
        {
            _view.Pressed(PasteKey);
            _view.PressedAt(X(1.5), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None);
            _view.Wheeled(3, X(1.5), Y(0), ShellModifiers.None);
            _view.MovedTo(X(2.5), Y(0), ShellModifiers.None);
            _view.LetGoAt(X(2.5), Y(0), ShellMouseButton.Left, ShellModifiers.None);
            _view.Pressed(ShellKey.Of("x"));
        });
        Input.ShouldBeEmpty();

        clipboard.SetResult("one");
        await _ui.Until(() => Input.OfType<FakeUserShells.KeySent>().Any());

        Input.ShouldBe(
        [
            new FakeUserShells.TextPasted(_shell, "one", false),
            new FakeUserShells.MouseSent(_shell, new ShellMouse(ShellMouseAction.Press, ShellMouseButton.Left, 1, 0, ShellModifiers.None)),
            new FakeUserShells.WheelSent(_shell, 3, 1, 0, ShellModifiers.None),
            new FakeUserShells.MouseSent(_shell, new ShellMouse(ShellMouseAction.Move, ShellMouseButton.Left, 2, 0, ShellModifiers.None)),
            new FakeUserShells.MouseSent(_shell, new ShellMouse(ShellMouseAction.Release, ShellMouseButton.Left, 2, 0, ShellModifiers.None)),
            new FakeUserShells.KeySent(_shell, ShellKey.Of("x")),
        ]);
    }

    [Theory]
    [InlineData("ctrl c")]
    [InlineData("asks")]
    [InlineData("swap")]
    [InlineData("swap while held")]
    public async Task A_button_the_program_saw_go_down_is_let_go_of_whatever_becomes_of_the_paste(string end)
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Mouse = ShellMouseReports.Presses });
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        _shells.NextPasteAsks = true;
        Do(() =>
        {
            _view.PressedAt(X(1.5), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None);
            _view.Pressed(PasteKey);
            if (end != "swap while held")
            {
                _view.LetGoAt(X(1.5), Y(0), ShellMouseButton.Left, ShellModifiers.None);
            }

            // The program never sees this one go down, so it isn't told that it goes up.
            _view.PressedAt(X(4.5), Y(1), ShellMouseButton.Right, 1, ShellModifiers.None);
            _view.LetGoAt(X(4.5), Y(1), ShellMouseButton.Right, ShellModifiers.None);
        });

        switch (end)
        {
            case "ctrl c":
                Do(() => _view.Pressed(ShellKey.Of("c", ShellModifiers.Control)));
                break;
            case "asks":
                bool asked = false;
                _view.PasteAsked += _ => asked = true;
                clipboard.SetResult("ls\n");
                await _ui.Until(() => asked);
                break;
            default:
                Do(() => _view.Shell = null);
                break;
        }

        Input.OfType<FakeUserShells.MouseSent>().Select(act => (act.Mouse.Action, act.Mouse.Button, act.Mouse.Column)).ShouldBe(
            [(ShellMouseAction.Press, ShellMouseButton.Left, 1), (ShellMouseAction.Release, ShellMouseButton.Left, 1)]);
    }

    /// <summary>With Caps Lock the same key types a capital.</summary>
    [Theory]
    [InlineData("c")]
    [InlineData("C")]
    public async Task Ctrl_c_gives_up_a_paste_in_either_case(string letter)
    {
        await ShownAsync();
        _surface.Holds();
        ShellKey interrupt = ShellKey.Of(letter, ShellModifiers.Control);
        Do(() =>
        {
            _view.Pressed(PasteKey);
            _view.Pressed(interrupt);
        });

        Input.ShouldBe([new FakeUserShells.KeySent(_shell, interrupt)]);
    }

    [Fact]
    public async Task Lines_to_attach_are_asked_for_as_a_message_and_lines_to_copy_as_the_clipboards()
    {
        SlowSelection screens = new();
        await ShownWithAsync(screens);

        _ = _view.ReadSelectionAsync();
        Do(_view.Copy);

        screens.Uses.ShouldBe([ShellTextFor.Message, ShellTextFor.Clipboard]);
    }

    // ---- Failures ----

    [Fact]
    public async Task An_error_in_the_engines_stream_shows_the_shell_as_ended_and_says_its_type_alone()
    {
        FailingScreens screens = new();
        List<ShellId> failed = [];
        _view.WatchFailed += failed.Add;
        await ShownWithAsync(screens);
        _surface.Pictures[^1].Frame.Cursor.ShouldNotBeNull();

        Do(_view.Drawn);
        await _ui.Until(() => failed.Count > 0);

        failed.ShouldBe([_shell]);
        _surface.Failures.ShouldBe([nameof(InvalidDataException)]);
        _surface.Pictures[^1].Frame.Cursor.ShouldBeNull();
        _surface.Pictures[^1].Frame.Rows[0].Runs[0].Text.ShouldBe("abc");
        await _view.Session!.Watching.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
    }

    /// <summary>N-2: the picture stands still, so nobody would see what they type into a shell that may run on.</summary>
    [Theory]
    [InlineData(ShellMouseReports.None)]
    [InlineData(ShellMouseReports.Moves)]
    public async Task A_shell_shown_as_ended_is_sent_nothing_more(ShellMouseReports mouse)
    {
        FailingScreens screens = new() { Mouse = mouse };
        bool failed = false;
        int left = 0;
        _view.WatchFailed += _ => failed = true;
        _view.LeaveRequested += () => left++;
        await ShownWithAsync(screens);
        _surface.Holds();
        Do(() =>
        {
            _view.SetKeys(true);
            _view.PressedAt(X(1), Y(1), ShellMouseButton.Left, 1, ShellModifiers.None);
            _view.Pressed(PasteKey);
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
        });
        int read = _surface.Read.Count;

        Do(_view.Drawn);
        await _ui.Until(() => failed);

        // What waited for the paste is dropped; what the program was in the middle of is ended.
        _surface.Cancelled.ShouldBeTrue();
        screens.Sent.Where(sent => sent.StartsWith("mouse", StringComparison.Ordinal)).ShouldBe(mouse == ShellMouseReports.None ? [] : ["mouse Press", "mouse Release"]);
        screens.Sent[^1].ShouldBe("focus False");
        screens.Sent.ShouldNotContain("key");
        screens.Sent.Clear();

        Do(() =>
        {
            _view.LetGoAt(X(4), Y(2), ShellMouseButton.Left, ShellModifiers.None);
            _view.Pressed(ShellKey.Of("x"));
            _view.Typed("\u00e9");
            _view.Pressed(PasteKey);
            _view.Paste();
            _view.Dropped("ls");
            _view.ConfirmPaste(_shell, "question");
            _view.PressedAt(X(1), Y(1), ShellMouseButton.Left, 2, ShellModifiers.None);
            _view.MovedTo(X(4), -30, ShellModifiers.None);
            _view.LetGoAt(X(4), -30, ShellMouseButton.Left, ShellModifiers.None);
            _view.PressedAt(X(1), Y(1), ShellMouseButton.Middle, 1, ShellModifiers.Shift);
            _view.LetGoAt(X(1), Y(1), ShellMouseButton.Middle, ShellModifiers.Shift);
            _view.Wheeled(3, X(1), Y(1), ShellModifiers.None);
            _view.SelectAll();
            _view.SetKeys(false);
            _view.SetKeys(true);
        });
        screens.Sent.ShouldBeEmpty();
        _surface.Read.Count.ShouldBe(read);
        _time.ArmedTimers.ShouldBe(0);

        Do(() => _view.Pressed(ShellKey.Of("`", ShellModifiers.Control)));
        left.ShouldBe(1);

        // Another shell is another matter.
        Do(() => _view.Shell = Open());
        await _ui.Until(() => _view.Session?.Frame is not null);
        Do(() => _view.Pressed(ShellKey.Of("x")));
        screens.Sent.ShouldBe(["focus True", "key"]);
    }

    [Fact]
    public async Task An_error_in_what_is_spoken_is_logged_and_the_shell_goes_on()
    {
        FailingScreens screens = new() { OnlySpeech = true };
        bool failed = false;
        _view.WatchFailed += _ => failed = true;
        await ShownWithAsync(screens);

        Do(_view.Read);
        await _ui.Until(() => _surface.Failures.Count > 0);

        _surface.Failures.ShouldBe([nameof(InvalidDataException)]);
        failed.ShouldBeFalse();
    }

#if DEBUG
    [Fact]
    public async Task A_view_taken_out_and_not_let_go_of_is_told_of_in_a_debug_build()
    {
        Grid page = [], other = [];
        page.Children.Add(_view);
        await ShownAsync();

        // Moved to another place: no leak.
        using (_ui.Hold())
        {
            page.Children.Remove(_view);
            other.Children.Add(_view);
        }

        _surface.LeftBehind.ShouldBe(0);
        Do(() => other.Children.Remove(_view));
        _surface.LeftBehind.ShouldBe(1);
    }

    [Fact]
    public async Task A_view_that_is_let_go_of_is_not_told_of()
    {
        Grid page = [];
        page.Children.Add(_view);
        await ShownAsync();

        using (_ui.Hold())
        {
            page.Children.Remove(_view);
            _view.Attach(null);
        }

        _surface.LeftBehind.ShouldBe(0);
    }
#endif

    /// <summary>One frame, then an error whose message is the user's.</summary>
    private sealed class FailingScreens : StubScreens
    {
        public bool OnlySpeech { get; init; }

        public ShellMouseReports Mouse { get; init; }

        public override async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return FakeUserShells.FrameOf(Size, "abc") with { Cursor = new ShellCursor(1, 0, 1, ShellCursorShape.Block, false), Mouse = Mouse };
            if (OnlySpeech)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            throw new InvalidDataException("abc");
        }

        public override async IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ShellSpoken("abc", 0);
            await Task.CompletedTask;
            throw new InvalidDataException("abc");
        }
    }
}
