using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0045, stream B: a shell in its view, with the platform and the engine stood in for. What GTK does with it is <c>scripts/fidelity/check-shell.sh</c>'s to show.</summary>
// Which shell has the keys is one place for the whole program, which a dialog looks at as it opens.
[Collection(nameof(KeyboardStopTests))]
public sealed partial class ShellTerminalTests : IDisposable
{
    private static readonly ShellSize Size = new(20, 5);

    // Room for exactly that many cells.
    private const double Width = 32 + (20 * 7.2);
    private const double Height = 20 + (5 * 20.4);

    private readonly TestDispatcher _ui = new();
    private readonly ManualTimeProvider _time = new();
    private readonly FakeUserShells _shells = new();
    private readonly Surface _surface = new();
    private readonly ShellTerminal _view;
    private readonly ShellId _shell;

    public ShellTerminalTests()
    {
        _shell = Open();
        _view = new ShellTerminal(_ui, _time) { Screens = _shells, Shell = _shell };
        _surface.View = _view;
    }

    public void Dispose() => _ui.Run(() => { _view.Attach(null); return true; });

    private ShellId Open() => ((ShellOpened)_shells.OpenAsync(new ShellOpenRequest(new ThreadId("t1"), Size), CancellationToken.None).Result).Shell;

    private void Do(Action act) => _ui.Run(() => { act(); return true; });

    /// <summary>The view as a platform shows it: with a theme, a size, and the first frame drawn.</summary>
    private async Task ShownAsync()
    {
        Do(() =>
        {
            Themes.Apply(_view.Resources, SaffronPalette.Dark);
            _view.Sized(Width, Height);
            _view.Attach(_surface);
        });
        await _ui.Until(() => _surface.Pictures.Count > 0);
        await SettleAsync();
    }

    /// <summary>Draws what there is until the view shows the engine's own frame.</summary>
    /// <param name="drawn">False: that frame isn't drawn yet, so the view asks for no other.</param>
    private async Task SettleAsync(bool drawn = true)
    {
        ShellFrame now = Now();

        // Asked at once: the view can have that frame already, and it is then not drawn here.
        await _ui.Until(() =>
        {
            if (ReferenceEquals(_view.Session?.Frame, now))
            {
                return true;
            }

            _view.Drawn();
            return false;
        });
        if (drawn)
        {
            Do(_view.Drawn);
        }
    }

    private ShellFrame Now()
    {
        IAsyncEnumerator<ShellFrame> frames = _shells.ObserveAsync(_view.Shell!.Value, CancellationToken.None).GetAsyncEnumerator(CancellationToken.None);
        frames.MoveNextAsync().AsTask().Result.ShouldBeTrue();
        return frames.Current;
    }

    private async Task ShowAsync(Func<ShellFrame, ShellFrame> change)
    {
        _shells.Show(_shell, change(Now()));
        await SettleAsync();
    }

    private IEnumerable<FakeUserShells.ShellAct> Input => _shells.Acts.Where(act => act is not (FakeUserShells.Resized or FakeUserShells.FocusSet));

    private static double X(double column) => 16 + (column * 7.2);

    private static double Y(int row) => 10 + ShellGrid.RowTop(row) + 5;

    // ---- AC-7, AC-11: frames ----

    [Fact]
    public async Task The_next_frame_is_asked_for_only_once_the_last_was_drawn()
    {
        CountedScreens counted = new();
        Do(() =>
        {
            Themes.Apply(_view.Resources, SaffronPalette.Dark);
            _view.Screens = counted;
            _view.Sized(Width, Height);
            _view.Attach(_surface);
        });
        await _ui.Until(() => _surface.Pictures.Count == 1);

        // The engine has more, and isn't asked: nothing was drawn yet.
        counted.Asked.ShouldBe(1);
        Do(_view.Drawn);
        await _ui.Until(() => _surface.Pictures.Count == 2);
        counted.Asked.ShouldBe(2);

        // Drawn again for another reason (a cursor that blinks): it counts once. In one turn: between two, the next frame can come and be the one that is drawn.
        Do(() =>
        {
            _view.Drawn();
            _view.Drawn();
        });
        await _ui.Until(() => _surface.Pictures.Count == 3);
        counted.Asked.ShouldBe(3);
    }

    [Fact]
    public async Task Frames_are_asked_for_off_the_ui_thread()
    {
        CountedScreens counted = new();
        int ui = 0;
        Do(() =>
        {
            ui = Environment.CurrentManagedThreadId;
            Themes.Apply(_view.Resources, SaffronPalette.Dark);
            _view.Screens = counted;
            _view.Attach(_surface);

            // Asked for while the UI thread is still busy here.
            counted.FirstAsked.Task.Wait(TestDispatcher.Patience).ShouldBeTrue();
        });
        await _ui.Until(() => _surface.Pictures.Count == 1);

        counted.Threads.ShouldNotContain(ui);
    }

    [Fact]
    public async Task The_shell_is_told_its_size_in_cells_and_only_when_it_changes()
    {
        await ShownAsync();
        Do(() => _view.Sized(Width + 3, Height + 3));
        Do(() => _view.Sized(Width + 7.2, Height - 20.4));

        _shells.Acts.OfType<FakeUserShells.Resized>().Select(act => act.Size).ShouldBe([Size, new ShellSize(21, 4)]);
    }

    [Fact]
    public async Task Another_shell_in_the_view_ends_the_watch_of_the_first()
    {
        await ShownAsync();
        ShellSession first = _view.Session!;
        ShellId second = Open();
        _shells.Show(second, "second");

        Do(() => _view.Shell = second);
        await first.Watching.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await SettleAsync();

        _view.Session!.Shell.ShouldBe(second);
        _surface.Pictures[^1].Frame.Rows[0].Runs[0].Text.ShouldBe("second");
    }

    [Fact]
    public async Task A_theme_changes_the_colours_and_the_engine_is_told_them()
    {
        await ShownAsync();
        _surface.Pictures[^1].Look.Background.ShouldBe(Rgb(SaffronPalette.Dark.TermBg));

        Do(() => Themes.Apply(_view.Resources, SaffronPalette.Light));
        await _ui.Until(() => _surface.Pictures[^1].Look.Background == Rgb(SaffronPalette.Light.TermBg));

        ShellColours told = _shells.Colours!;
        told.Background.ShouldBe(Rgb(SaffronPalette.Light.TermBg));
        told.Foreground.ShouldBe(Rgb(SaffronPalette.Light.TextPrimary));
        told.Sixteen.Count.ShouldBe(16);
        told.Sixteen[2].ShouldBe(Rgb(SaffronPalette.Light.Ok));
    }

    private static int Rgb(Color colour)
    {
        colour.ToRgb(out byte red, out byte green, out byte blue);
        return (red << 16) | (green << 8) | blue;
    }

    // ---- AC-10, AC-10a: keys ----

    public static TheoryData<string, ShellModifiers, ShellKeyUse> Kept => new()
    {
        { "C", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Copy },
        { "v", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Paste },
        { "M", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Menu },
        { "m", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Menu },
        { "m", ShellModifiers.Control, ShellKeyUse.Shell },
        { "D", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Saffron },
        { "`", ShellModifiers.Control, ShellKeyUse.Leave },
        { "c", ShellModifiers.Control, ShellKeyUse.Shell },
        { "d", ShellModifiers.Control, ShellKeyUse.Shell },
        { "k", ShellModifiers.Control, ShellKeyUse.Shell },
        { "C", ShellModifiers.Shift, ShellKeyUse.Shell },
        { "C", ShellModifiers.Control | ShellModifiers.Shift | ShellModifiers.Alt, ShellKeyUse.Shell },
        { "!", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Shell },
        { " ", ShellModifiers.Control | ShellModifiers.Shift, ShellKeyUse.Shell },
        { "`", ShellModifiers.None, ShellKeyUse.Shell },
    };

    [Theory]
    [MemberData(nameof(Kept))]
    public void Only_ctrl_shift_with_a_letter_and_ctrl_backquote_are_saffrons(string text, ShellModifiers modifiers, ShellKeyUse use) =>
        ShellKeys.UseOf(ShellKey.Of(text, modifiers)).ShouldBe(use);

    [Theory]
    [InlineData(ShellKeyName.Escape, ShellModifiers.None)]
    [InlineData(ShellKeyName.Tab, ShellModifiers.Control)]
    [InlineData(ShellKeyName.PageUp, ShellModifiers.Shift)]
    [InlineData(ShellKeyName.F1, ShellModifiers.Control | ShellModifiers.Shift)]
    public void Every_named_key_is_the_shells(ShellKeyName name, ShellModifiers modifiers) => ShellKeys.UseOf(ShellKey.Of(name, modifiers)).ShouldBe(ShellKeyUse.Shell);

    [Fact]
    public void The_windows_own_chords_are_held_back_but_for_those()
    {
        KeyModifiers both = KeyModifiers.Primary | KeyModifiers.Shift;
        ShellKeys.IsSaffrons(new KeyChord(both, "D")).ShouldBeTrue();
        KeyChord?[] shells =
        [
            null, new(KeyModifiers.Primary, "K"), new(KeyModifiers.Primary, "N"), new(KeyModifiers.None, KeyNames.Escape), new(both, KeyNames.Enter), new(both, "1"), new(KeyModifiers.None, "PageUp"),
            new(both | KeyModifiers.Alt, "D"),
        ];
        shells.Where(ShellKeys.IsSaffrons).ShouldBeEmpty();
    }

    [Fact]
    public async Task Keys_and_text_reach_the_shell_in_order_and_ctrl_backquote_leaves()
    {
        await ShownAsync();
        int left = 0;
        _view.LeaveRequested += () => left++;

        Do(() =>
        {
            _view.Pressed(ShellKey.Of("l"));
            _view.Typed("é");
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
            _view.Pressed(ShellKey.Of("D", ShellModifiers.Control | ShellModifiers.Shift));
            _view.Pressed(ShellKey.Of("`", ShellModifiers.Control));
        });

        Input.ShouldBe(
        [
            new FakeUserShells.KeySent(_shell, ShellKey.Of("l")), new FakeUserShells.TextSent(_shell, "é"), new FakeUserShells.KeySent(_shell, ShellKey.Of(ShellKeyName.Enter)),
        ]);
        left.ShouldBe(1);
    }

    [Fact]
    public async Task The_view_takes_the_keys_for_a_press_and_for_nothing_the_engine_does()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Cursor = new ShellCursor(1, 0, 1, ShellCursorShape.Block, false) });
        _shells.End(_shell);
        _shells.Speak(_shell, new ShellSpoken("$", 1));
        _surface.FocusTaken.ShouldBe(0);

        Do(() => _view.PressedAt(X(1), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None));

        _surface.FocusTaken.ShouldBe(1);
    }

    [Fact]
    public async Task The_shell_is_told_when_it_has_the_keys_and_another_one_shown_in_its_place_too()
    {
        await ShownAsync();
        ShellId second = Open();

        Do(() => _view.SetKeys(true));
        Do(() => _view.SetKeys(true));
        Do(() => _view.Shell = second);
        Do(() => _view.SetKeys(false));

        _shells.Acts.OfType<FakeUserShells.FocusSet>().ShouldBe(
        [
            new FakeUserShells.FocusSet(_shell, true), new FakeUserShells.FocusSet(_shell, false), new FakeUserShells.FocusSet(second, true), new FakeUserShells.FocusSet(second, false),
        ]);
    }

    // ---- AC-10, AC-14: copy and paste ----

    private static readonly ShellModifiers CtrlShift = ShellModifiers.Control | ShellModifiers.Shift;

    [Fact]
    public async Task Ctrl_shift_c_copies_the_selection_that_is_seen()
    {
        await ShownAsync();
        _shells.SelectAll(_shell);
        await SettleAsync();
        _shells.SetSelectionText(_shell, "what is drawn");
        _view.HasSelection.ShouldBeTrue();

        Do(() => _view.Pressed(ShellKey.Of("C", CtrlShift)));
        await _ui.Until(() => _surface.Written.Any(written => written.To == ShellClipboard.Copied));

        _surface.Written.ShouldContain((ShellClipboard.Copied, "what is drawn"));
        Input.ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_is_copied_without_a_selection_or_when_its_text_changed_since()
    {
        await ShownAsync();
        (await _view.ReadSelectionAsync()).ShouldBeNull();
        _shells.SelectAll(_shell);
        await SettleAsync(drawn: false);
        _shells.SetSelectionText(_shell, "newer than what is drawn");
        _shells.SelectAll(_shell);

        // The view still shows the first: its number is no longer the engine's.
        (await _view.ReadSelectionAsync()).ShouldBeNull();
    }

    [Theory]
    [InlineData("keys")]
    [InlineData("menu")]
    [InlineData("middle")]
    [InlineData("drop")]
    public async Task Every_way_in_is_the_same_paste(string way)
    {
        await ShownAsync();
        _surface.Clipboards[ShellClipboard.Copied] = "ls -l";
        _surface.Clipboards[ShellClipboard.Selected] = "ls -l";

        Do(() =>
        {
            switch (way)
            {
                case "keys":
                    _view.Pressed(ShellKey.Of("V", CtrlShift));
                    break;
                case "menu":
                    _view.Paste();
                    break;
                case "middle":
                    _view.PressedAt(X(1), Y(1), ShellMouseButton.Middle, 1, ShellModifiers.None);
                    break;
                default:
                    _view.Dropped("ls -l");
                    break;
            }
        });
        await _ui.Until(() => _shells.Acts.OfType<FakeUserShells.TextPasted>().Any());

        Input.ShouldBe([new FakeUserShells.TextPasted(_shell, "ls -l", Confirmed: false)]);
        _surface.Read.ShouldBe(way switch { "middle" => [ShellClipboard.Selected], "drop" => [], _ => [ShellClipboard.Copied] });
    }

    [Theory]
    [InlineData("keys")]
    [InlineData("menu")]
    [InlineData("middle")]
    [InlineData("drop")]
    public async Task A_paste_with_a_line_end_is_asked_about_and_sent_once_the_user_says_yes(string way)
    {
        await ShownAsync();
        _surface.Clipboards[ShellClipboard.Copied] = _surface.Clipboards[ShellClipboard.Selected] = "ls\n";
        List<ShellPasteQuestion> asked = [];
        _view.PasteAsked += asked.Add;
        _shells.NextPasteAsks = true;

        Do(() =>
        {
            Action paste = way switch
            {
                "keys" => () => _view.Pressed(ShellKey.Of("V", CtrlShift)),
                "menu" => _view.Paste,
                "middle" => () => _view.PressedAt(X(1), Y(1), ShellMouseButton.Middle, 1, ShellModifiers.None),
                _ => () => _view.Dropped("ls\n"),
            };
            paste();
        });
        await _ui.Until(() => asked.Count > 0);
        asked.ShouldHaveSingleItem().Asks.Text.ShouldBe("ls\n");
        (asked[0].Shell, asked[0].IsTypingDropped).ShouldBe((_shell, false));
        Input.ShouldBeEmpty();

        Do(() => _view.ConfirmPaste(_shell, asked[0].Asks.Id));
        await _ui.Until(() => _shells.Acts.OfType<FakeUserShells.TextPasted>().Any());
        Input.ShouldBe([new FakeUserShells.TextPasted(_shell, "ls\n", Confirmed: true)]);
    }

    [Fact]
    public async Task What_is_typed_while_the_clipboard_answers_goes_after_the_paste()
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        Do(() =>
        {
            _view.Pressed(ShellKey.Of("a"));
            _view.Pressed(ShellKey.Of("V", CtrlShift));
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
            _view.Typed("é");
        });
        Input.ShouldBe([new FakeUserShells.KeySent(_shell, ShellKey.Of("a"))]);

        clipboard.SetResult("pasted");
        await _ui.Until(() => _shells.Acts.OfType<FakeUserShells.TextSent>().Any());

        Input.ShouldBe(
        [
            new FakeUserShells.KeySent(_shell, ShellKey.Of("a")), new FakeUserShells.TextPasted(_shell, "pasted", false),
            new FakeUserShells.KeySent(_shell, ShellKey.Of(ShellKeyName.Enter)), new FakeUserShells.TextSent(_shell, "é"),
        ]);
    }

    /// <summary>"rm -rf ~/", a paste of "old\n" and Return: without the paste, the Return would run what is before it.</summary>
    [Fact]
    public async Task What_is_typed_after_a_paste_that_is_asked_about_is_not_sent_without_it()
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        _shells.NextPasteAsks = true;
        int asked = 0;
        _view.PasteAsked += _ => asked++;
        Do(() =>
        {
            _view.Pressed(ShellKey.Of("V", CtrlShift));
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
        });

        clipboard.SetResult("old\n");
        await _ui.Until(() => asked == 1);

        Input.ShouldBeEmpty();
        Do(() => _view.Pressed(ShellKey.Of("x")));
        Input.ShouldBe([new FakeUserShells.KeySent(_shell, ShellKey.Of("x"))]);
    }

    [Fact]
    public async Task Ctrl_c_gives_up_a_paste_that_waits_and_gets_through()
    {
        await ShownAsync();
        TaskCompletionSource<string?> clipboard = _surface.Holds();
        Do(() =>
        {
            _view.Pressed(ShellKey.Of("V", CtrlShift));
            _view.Pressed(ShellKey.Of(ShellKeyName.Enter));
            _view.Pressed(ShellKey.Of("c", ShellModifiers.Control));
        });
        Input.ShouldBe([new FakeUserShells.KeySent(_shell, ShellKey.Of("c", ShellModifiers.Control))]);

        // The clipboard answers after all: nothing comes of it.
        int posts = _ui.Posts;
        clipboard.SetResult("late");
        await _ui.Until(() => _ui.Posts > posts || _surface.Cancelled);
        Do(() => _view.Pressed(ShellKey.Of("x")));
        Input.Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_clipboard_that_never_answers_is_given_up_after_a_time_and_says_so()
    {
        await ShownAsync();
        _surface.Holds();
        List<ShellPasteFailure> refused = [];
        _view.PasteRefused += refused.Add;
        Do(() => _view.Pressed(ShellKey.Of("V", CtrlShift)));

        _time.Advance(ShellSession.ClipboardPatience);
        await _ui.Until(() => refused.Count > 0);

        refused.ShouldBe([new ShellPasteFailure(_shell, null, false)]);
        Do(() => _view.Pressed(ShellKey.Of("x")));
        Input.ShouldBe([new FakeUserShells.KeySent(_shell, ShellKey.Of("x"))]);
    }

    [Fact]
    public async Task An_empty_clipboard_says_nothing_and_a_paste_that_is_too_long_does()
    {
        await ShownAsync();
        List<ShellPasteFailure> refused = [];
        _view.PasteRefused += refused.Add;
        Do(() =>
        {
            _view.Paste();
            _view.Pressed(ShellKey.Of("x"));
        });
        await _ui.Until(() => Input.Any());
        refused.ShouldBeEmpty();

        Do(() => _view.Dropped(new string('a', ShellLimits.MostPasteCharacters + 1)));
        await _ui.Until(() => refused.Count > 0);
        refused.ShouldBe([new ShellPasteFailure(_shell, ShellPasteRefusal.TooLong, false)]);
    }

    // ---- The mouse ----

    [Fact]
    public async Task A_drag_selects_from_the_edge_nearest_to_the_press_and_a_press_alone_selects_nothing()
    {
        await ShownAsync();
        Do(() => _view.PressedAt(X(2.2), Y(1), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.LetGoAt(X(2.2), Y(1), ShellMouseButton.Left, ShellModifiers.None));
        Now().Selection.ShouldBeNull();

        Do(() => _view.PressedAt(X(2.2), Y(1), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(5.6), Y(3), ShellModifiers.None));

        ShellSelection selection = Now().Selection!;
        (selection.Start.Line, selection.Start.Column, selection.End.Line, selection.End.Column).ShouldBe((1, 2, 3, 6));
        Input.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1, ShellSelectionUnit.Character)]
    [InlineData(2, ShellSelectionUnit.Word)]
    [InlineData(3, ShellSelectionUnit.Line)]
    [InlineData(4, ShellSelectionUnit.Character)]
    public async Task Two_presses_take_a_word_and_three_a_line(int presses, ShellSelectionUnit unit)
    {
        SelectionScreens screens = new();
        await ShownWithAsync(screens);

        // Past the middle of the third cell: the word is that cell's, not the next one's.
        Do(() => _view.PressedAt(X(2.7), Y(1), ShellMouseButton.Left, presses, ShellModifiers.None));
        Do(() => _view.LetGoAt(X(2.7), Y(1), ShellMouseButton.Left, ShellModifiers.None));

        screens.Selections.ShouldBe([$"begin {unit} {(unit == ShellSelectionUnit.Character ? 3 : 2)}"]);
    }

    private async Task ShownWithAsync(IShellScreens screens)
    {
        Do(() =>
        {
            Themes.Apply(_view.Resources, SaffronPalette.Dark);
            _view.Screens = screens;
            _view.Sized(Width, Height);
            _view.Attach(_surface);
        });
        await _ui.Until(() => _surface.Pictures.Count > 0);
    }

    [Fact]
    public async Task Shift_and_a_press_takes_the_selection_there()
    {
        await ShownAsync();
        Do(() => _view.PressedAt(X(1), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.LetGoAt(X(3), Y(0), ShellMouseButton.Left, ShellModifiers.None));
        await SettleAsync();

        Do(() => _view.PressedAt(X(6), Y(2), ShellMouseButton.Left, 1, ShellModifiers.Shift));

        ShellSelection selection = Now().Selection!;
        (selection.Start.Column, selection.End.Line, selection.End.Column).ShouldBe((1, 2, 6));
    }

    [Fact]
    public async Task A_selection_is_there_for_the_middle_button_once_the_button_is_up()
    {
        await ShownAsync();
        Do(() => _view.PressedAt(X(1), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(4), Y(0), ShellModifiers.None));
        _shells.SetSelectionText(_shell, "abc");
        await SettleAsync();
        _surface.Written.ShouldBeEmpty();

        Do(() => _view.LetGoAt(X(4), Y(0), ShellMouseButton.Left, ShellModifiers.None));
        await _ui.Until(() => _surface.Written.Count > 0);

        _surface.Written.ShouldBe([(ShellClipboard.Selected, "abc")]);
    }

    [Fact]
    public async Task A_drag_past_the_edge_scrolls_until_it_comes_back()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { TopLine = 40, EndLine = 45 });
        Do(() => _view.PressedAt(X(3), Y(2), ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(X(3), -30, ShellModifiers.None));

        _time.Advance(ShellSession.EdgeStep);
        await SettleAsync();
        long top = _shells.Acts.OfType<FakeUserShells.Scrolled>().ShouldHaveSingleItem().TopLine;
        top.ShouldBe(38);

        // What came into view is selected with it.
        await SettleAsync();
        ShellPoint start = Now().Selection!.Start;
        (start.Line, start.Column).ShouldBe((38, 0));

        Do(() => _view.MovedTo(X(3), Y(1), ShellModifiers.None));
        _time.Advance(ShellSession.EdgeStep * 3);
        _shells.Acts.OfType<FakeUserShells.Scrolled>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_program_that_wants_the_mouse_gets_it_and_shift_selects_instead()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Mouse = ShellMouseReports.Drags });

        Do(() =>
        {
            _view.MovedTo(X(1.5), Y(0), ShellModifiers.None);
            _view.PressedAt(X(1.5), Y(0), ShellMouseButton.Left, 1, ShellModifiers.None);
            _view.MovedTo(X(1.9), Y(0), ShellModifiers.None);
            _view.MovedTo(X(4.1), Y(2), ShellModifiers.None);
            _view.LetGoAt(X(4.1), Y(2), ShellMouseButton.Left, ShellModifiers.None);
        });

        Input.OfType<FakeUserShells.MouseSent>().Select(act => act.Mouse).ShouldBe(
        [
            new ShellMouse(ShellMouseAction.Press, ShellMouseButton.Left, 1, 0, ShellModifiers.None),
            new ShellMouse(ShellMouseAction.Move, ShellMouseButton.Left, 4, 2, ShellModifiers.None),
            new ShellMouse(ShellMouseAction.Release, ShellMouseButton.Left, 4, 2, ShellModifiers.None),
        ]);
        Now().Selection.ShouldBeNull();

        Do(() => _view.PressedAt(X(1), Y(0), ShellMouseButton.Left, 1, ShellModifiers.Shift));
        Do(() => _view.MovedTo(X(3), Y(0), ShellModifiers.Shift));
        Now().Selection.ShouldNotBeNull();
        Input.Count().ShouldBe(3);
    }

    [Fact]
    public async Task Every_move_is_told_only_to_a_program_that_asks_and_once_a_cell()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Mouse = ShellMouseReports.Presses });
        Do(() => _view.MovedTo(X(1.5), Y(0), ShellModifiers.None));
        Input.ShouldBeEmpty();

        await ShowAsync(frame => frame with { Mouse = ShellMouseReports.Moves });
        Do(() =>
        {
            _view.MovedTo(X(1.5), Y(0), ShellModifiers.None);
            _view.MovedTo(X(1.7), Y(0), ShellModifiers.None);
            _view.MovedTo(X(2.7), Y(0), ShellModifiers.None);
        });

        Input.OfType<FakeUserShells.MouseSent>().Select(act => (act.Mouse.Button, act.Mouse.Column)).ShouldBe([(ShellMouseButton.None, 1), (ShellMouseButton.None, 2)]);
    }

    [Fact]
    public async Task The_wheel_is_told_in_whole_lines_and_parts_add_up()
    {
        await ShownAsync();
        Do(() =>
        {
            _view.Wheeled(3, X(2.5), Y(1), ShellModifiers.None);
            _view.Wheeled(0.4, X(2.5), Y(1), ShellModifiers.None);
            _view.Wheeled(0.4, X(2.5), Y(1), ShellModifiers.None);
            _view.Wheeled(0.4, X(2.5), Y(1), ShellModifiers.None);
            _view.Wheeled(-0.9, X(2.5), Y(1), ShellModifiers.None);
            _view.Wheeled(-0.2, X(2.5), Y(1), ShellModifiers.Shift);
        });

        Input.ShouldBe(
        [
            new FakeUserShells.WheelSent(_shell, 3, 2, 1, ShellModifiers.None), new FakeUserShells.WheelSent(_shell, 1, 2, 1, ShellModifiers.None),
            new FakeUserShells.WheelSent(_shell, -1, 2, 1, ShellModifiers.Shift),
        ]);
    }

    [Fact]
    public async Task The_scroll_bar_is_dragged_and_a_press_beside_the_thumb_goes_there()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { TopLine = 45, EndLine = 50 });
        Rect thumb = _surface.Pictures[^1].Thumb!.Value;

        Do(() => _view.PressedAt(thumb.Center.X, thumb.Top + 2, ShellMouseButton.Left, 1, ShellModifiers.None));
        Do(() => _view.MovedTo(thumb.Center.X, 2, ShellModifiers.None));
        Do(() => _view.LetGoAt(thumb.Center.X, 2, ShellMouseButton.Left, ShellModifiers.None));
        Do(() => _view.MovedTo(thumb.Center.X, 60, ShellModifiers.None));

        _shells.Acts.OfType<FakeUserShells.Scrolled>().Select(act => act.TopLine).ShouldBe([45, 0]);
        Now().Selection.ShouldBeNull();
    }

    [Fact]
    public async Task The_right_button_and_the_menu_key_ask_for_the_menu()
    {
        await ShownAsync();
        await ShowAsync(frame => frame with { Cursor = new ShellCursor(3, 1, 1, ShellCursorShape.Block, false) });
        List<Point> asked = [];
        _view.MenuAsked += asked.Add;

        Do(() => _view.PressedAt(50, 60, ShellMouseButton.Right, 1, ShellModifiers.None));
        Do(_view.MenuPressed);

        asked.Count.ShouldBe(2);
        asked[0].ShouldBe(new Point(50, 60));
        asked[1].X.ShouldBe(X(3), 0.001);
        asked[1].Y.ShouldBe(10 + 41);
    }

    // ---- AC-12 ----

    [Fact]
    public async Task What_is_spoken_is_asked_for_only_once_a_screen_reader_reads()
    {
        await ShownAsync();
        _shells.Speak(_shell, new ShellSpoken("$ ", 2));
        _surface.Spoken.ShouldBeEmpty();

        Do(_view.Read);
        Do(_view.Read);
        await _ui.Until(() => _surface.Spoken.Count > 0);
        _surface.Spoken[^1].Text.ShouldBe("$ ");

        // Another shell in the view is read too, with no asking.
        ShellId second = Open();
        _shells.Speak(second, new ShellSpoken("second", 6));
        Do(() => _view.Shell = second);
        await _ui.Until(() => _surface.Spoken[^1].Text == "second");
    }

    // ---- Letting go ----

    [Fact]
    public async Task A_view_the_platform_leaves_stops_watching_and_can_be_drawn_again()
    {
        await ShownAsync();
        ShellSession session = _view.Session!;

        Do(() => _view.Attach(null));
        await session.Watching.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _view.Session.ShouldBeNull();

        int before = _surface.Pictures.Count;
        Do(() => _view.Attach(_surface));
        await _ui.Until(() => _surface.Pictures.Count > before);
    }

    [Fact]
    public async Task A_copy_that_comes_after_the_view_was_left_writes_nowhere()
    {
        SlowSelection screens = new();
        await ShownWithAsync(screens);
        Do(_view.Copy);
        ShellSession session = _view.Session!;
        Do(() => _view.Attach(null));

        int posts = _ui.Posts;
        screens.Text.SetResult(new ShellSelectionText("late"));
        await _ui.Until(() => _ui.Posts > posts);

        session.Frame!.Selection.ShouldNotBeNull();
        _surface.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_closed_tab_ends_the_watch_and_its_last_picture_stays()
    {
        await ShownAsync();
        ShellSession session = _view.Session!;
        await _shells.CloseAsync(_shell, endPrograms: true, CancellationToken.None);

        await session.Watching.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        Do(() => _view.Pressed(ShellKey.Of("x")));
        _view.HasSelection.ShouldBeFalse();
    }

    [Fact]
    public void No_picture_or_session_says_what_is_on_the_screen()
    {
        ShellFrame frame = FakeUserShells.FrameOf(Size, "secret");
        ShellLook look = new([], [], 0, 0, 0, 0, 0, 0);

        new ShellPicture(frame, look, null, 10).ToString().ShouldNotContain("secret");
    }

    /// <summary>The platform: it keeps what it is given, and draws when a test says so.</summary>
    private sealed class Surface : IShellSurface
    {
        private TaskCompletionSource<string?>? _held;

        public ShellTerminal? View { get; set; }

        public List<ShellPicture> Pictures { get; } = [];

        public List<ShellSpoken> Spoken { get; } = [];

        public List<ShellClipboard> Read { get; } = [];

        public List<(ShellClipboard To, string Text)> Written { get; } = [];

        public Dictionary<ShellClipboard, string> Clipboards { get; } = [];

        public int FocusTaken { get; private set; }

        public bool Cancelled { get; private set; }

        public TaskCompletionSource<string?> Holds() => _held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What the view was given and what became of it, in order: "show", "clear".</summary>
        public List<string> Told { get; } = [];

        public List<string> Failures { get; } = [];

        public int LeftBehind { get; private set; }

        public void Show(ShellPicture picture)
        {
            Told.Add("show");
            Pictures.Add(picture);
        }

        public void Clear() => Told.Add("clear");

        public void WatchFailed(string type) => Failures.Add(type);

        public void NotReleased() => LeftBehind++;

        public void Speak(ShellSpoken spoken) => Spoken.Add(spoken);

        public bool TakeFocus()
        {
            FocusTaken++;
            return true;
        }

        public Task<string?> ReadAsync(ShellClipboard clipboard, CancellationToken cancellationToken)
        {
            Read.Add(clipboard);
            cancellationToken.Register(() => Cancelled = true);
            return _held?.Task ?? Task.FromResult(Clipboards.GetValueOrDefault(clipboard));
        }

        public void Write(ShellClipboard clipboard, string text) => Written.Add((clipboard, text));
    }

    /// <summary>Always has another frame, and counts how often it is asked for one.</summary>
    private sealed class CountedScreens : StubScreens
    {
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public List<int> Threads { get; } = [];

        public TaskCompletionSource FirstAsked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Threads.Add(Environment.CurrentManagedThreadId);
                Interlocked.Increment(ref _asked);
                FirstAsked.TrySetResult();
                yield return FakeUserShells.FrameOf(Size);
            }
        }
    }

    private sealed class SelectionScreens : StubScreens
    {
        public List<string> Selections { get; } = [];

        public override void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit) => Selections.Add($"begin {unit} {at.Column}");

        public override void ExtendSelection(ShellId shell, ShellPoint until) => Selections.Add($"extend {until.Column}");
    }

    /// <summary>Has a selection, whose text comes when a test says so.</summary>
    private sealed class SlowSelection : StubScreens
    {
        public TaskCompletionSource<ShellSelectionText?> Text { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return FakeUserShells.FrameOf(Size, "abc") with { Selection = new ShellSelection(1, new ShellPoint(1, 0, 0), new ShellPoint(1, 0, 3)) };
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public override Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken)
        {
            Uses.Add(use);
            return Text.Task;
        }

        public List<ShellTextFor> Uses { get; } = [];
    }

    private class StubScreens : IShellScreens
    {
        /// <summary>What reached the shell or its screen, in order.</summary>
        public List<string> Sent { get; } = [];

        public virtual async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return FakeUserShells.FrameOf(Size);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public virtual IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, CancellationToken cancellationToken) => AsyncEnumerable.Empty<ShellSpoken>();

        public void UseColours(ShellColours colours)
        {
        }

        public void Resize(ShellId shell, ShellSize size)
        {
        }

        public void SetFocus(ShellId shell, bool focused) => Sent.Add($"focus {focused}");

        public void SendKey(ShellId shell, ShellKey key) => Sent.Add("key");

        public void SendText(ShellId shell, string text) => Sent.Add("text");

        public void SendMouse(ShellId shell, ShellMouse mouse) => Sent.Add($"mouse {mouse.Action}");

        public void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers) => Sent.Add("wheel");

        public Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken)
        {
            Sent.Add("paste");
            return Task.FromResult<ShellPasteResult>(new ShellPasted());
        }

        public Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken)
        {
            Sent.Add("confirm");
            return Task.FromResult<ShellPasteResult>(new ShellPasted());
        }

        public void ScrollBy(ShellId shell, int lines) => Sent.Add("scroll");

        public void ScrollToLine(ShellId shell, long layout, long line) => Sent.Add("scroll");

        public void ScrollToEnd(ShellId shell)
        {
        }

        public virtual void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit) => Sent.Add("select");

        public virtual void ExtendSelection(ShellId shell, ShellPoint until) => Sent.Add("select");

        public void SelectAll(ShellId shell) => Sent.Add("select");

        public void ClearSelection(ShellId shell) => Sent.Add("select");

        public virtual Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken) => Task.FromResult<ShellSelectionText?>(null);
    }
}
