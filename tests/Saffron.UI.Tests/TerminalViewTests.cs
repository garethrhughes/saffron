using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0044, what the drawer's and the chips' views do that their view models can't show: keys, looks and names.</summary>
public sealed class TerminalViewTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static CommandRun Run(string text = "npm test", CommandState state = CommandState.Running) => new(text, state, null, CommandActor.Agent, "developer");

    private static ToolCallItem Command(long seq, CommandState state = CommandState.Running) =>
        new(seq, "run", ToolKind.Command, "npm test", state == CommandState.NotStarted ? ToolCallStatus.WaitingForYou : ToolCallStatus.Running, null) { Run = Run(state: state) };

    private TerminalViewModel Terminal(params long[] seqs)
    {
        ThreadViewModel thread = new(_harness.Services, Id);
        ThreadItem[] items = [.. seqs.Select(seq => Command(seq))];
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
            items, items[0].Seq, HasOlder: false, new ComposerState(SendBlock.None, [])))]));
        return thread.Terminal;
    }

    private static KeyChord Key(string key, KeyModifiers modifiers = KeyModifiers.None) => new(modifiers, key);

    private static IEnumerable<T> All<T>(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<T>();

    private T Ui<T>(Func<T> make) => _harness.Ui.Run(make);

    [Fact]
    public void Left_right_home_and_end_show_another_tab()
    {
        TerminalViewModel terminal = Terminal(1, 2, 3);
        List<long> shown = [];

        foreach (string key in new[] { KeyboardStop.Left, KeyboardStop.Home, KeyboardStop.Left, KeyboardStop.Right, KeyboardStop.End, KeyboardStop.Right })
        {
            TerminalKeys.ForTabs(terminal, Key(key)).ShouldBeTrue();
            shown.Add(terminal.Selected!.Seq);
        }

        shown.ShouldBe([2, 1, 1, 2, 3, 3]);
    }

    [Fact]
    public void Delete_closes_the_shown_tab_and_shift_delete_does_nothing()
    {
        TerminalViewModel terminal = Terminal(1, 2);

        TerminalKeys.ForTabs(terminal, Key(KeyNames.Delete, KeyModifiers.Shift)).ShouldBeFalse();
        TerminalKeys.ForTabs(terminal, Key(KeyNames.Delete)).ShouldBeTrue();

        terminal.Tabs.ShouldHaveSingleItem().Seq.ShouldBe(1);
    }

    /// <summary>Every key the selection takes with Shift, and the copies, reaches a stop only when the head offers it.</summary>
    [Fact]
    public void Each_chord_of_the_text_is_offered_to_a_stop()
    {
        string[] moves = [KeyboardStop.Up, KeyboardStop.Down, KeyboardStop.Home, KeyboardStop.End, KeyboardStop.PageUp, KeyboardStop.PageDown];

        moves.Where(key => TerminalKeys.MoveOf(Key(key, KeyModifiers.Shift)) is null || !KeyboardStop.ChordsOffered.Contains(Key(key, KeyModifiers.Shift))).ShouldBeEmpty();
        KeyboardStop.ChordsOffered.ShouldContain(KeyboardStop.Copy);
        KeyboardStop.ChordsOffered.ShouldContain(KeyboardStop.CopyAsTerminal);
        KeyboardStop.ChordsOffered.ShouldContain(KeyboardStop.SelectAll);
    }

    [Theory]
    [InlineData(KeyboardStop.Up, 16.0)]
    [InlineData(KeyboardStop.Down, -16.0)]
    [InlineData(KeyboardStop.Home, null)]
    public void The_splitter_moves_a_step_for_up_and_down(string key, double? expected) => TerminalKeys.StepOf(Key(key)).ShouldBe(expected);

    private static FormattedString? Words(View row) => All<Label>(row).First().FormattedText;

    [Fact]
    public void A_line_is_drawn_whole_with_its_colours_and_weights()
    {
        FormattedString words = Ui(() =>
        {
            TerminalRowTemplate rows = new(() => null);
            View view = rows.Create(rows.KeyOf(new object()));
            view.BindingContext = new OutputRow(0, new StyledLine("a FAIL b", [new StyledRun(2, 4, OutputColor.Red, Bold: true)]));
            return Words(view)!;
        });

        words.Spans.Select(span => span.Text).ShouldBe(["a ", "FAIL", " b"]);
        words.Spans[1].FontFamily.ShouldBe(Fonts.GeistMono600);
        words.Spans[0].FontFamily.ShouldNotBe(Fonts.GeistMono600);
    }

    [Fact]
    public void A_selected_line_changes_its_look_and_changes_back()
    {
        LineSelection? selection = null;
        (Label label, TerminalRowTemplate rows) = Ui(() =>
        {
            ResourceDictionary roles = new() { ["Color.SelectionBg"] = Colors.Navy, ["Color.TermBgClear"] = Colors.Transparent };
            TerminalRowTemplate made = new(() => selection);
            View view = made.Create(made.KeyOf(new object()));
            view.BindingContext = new OutputRow(4, new StyledLine("text", []));
            view.Resources.MergedDictionaries.Add(roles);
            return (All<Label>(view).First(), made);
        });
        List<object?> fills = [label.BackgroundColor];

        selection = new LineSelection(3, 5);
        Ui(() => { rows.ShowSelection(); return 0; });
        fills.Add(label.BackgroundColor);
        selection = new LineSelection(0, 3);
        Ui(() => { rows.ShowSelection(); return 0; });
        fills.Add(label.BackgroundColor);

        fills.ShouldBe([Colors.Transparent, Colors.Navy, Colors.Transparent]);
    }

    private static (View View, TerminalRowTemplate Rows) RowOf(TerminalRow row)
    {
        TerminalRowTemplate rows = new(() => null);
        View view = rows.Create(rows.KeyOf(row));
        view.BindingContext = row;
        return (view, rows);
    }

    [Fact]
    public void Printed_lines_are_in_the_code_font_and_saffrons_words_are_not()
    {
        string?[] fonts = Ui(() => new TerminalRow[] { new OutputRow(0, new StyledLine("a", [])), new CommandTextRow("$ a"), new TerminalNoteRow("a") }.Select(row =>
        {
            View view = RowOf(row).View;
            view.Resources[TextStyles.DiffLine] = new Style(typeof(Label)) { Setters = { new Setter { Property = Label.FontFamilyProperty, Value = "code" } } };
            view.Resources[TextStyles.Caption] = new Style(typeof(Label)) { Setters = { new Setter { Property = Label.FontFamilyProperty, Value = "text" } } };
            return All<Label>(view).First().FontFamily;
        }).ToArray());

        fonts.ShouldBe(["code", "code", "text"]);
    }

    private static readonly double[] Edges = [400, 3000, 400];

    private static bool ShowsMore(View row) => All<View>(row).Any(part => DesignId.GetId(part) == TerminalRowTemplate.MoreId && part.Opacity == 1);

    /// <summary>A line can hide its end behind blanks past the view: what is attached is the whole line, so it says that there is more.</summary>
    [Fact]
    public void A_line_that_goes_on_past_the_view_says_so_until_its_end_is_in_view()
    {
        List<bool> shown = Ui(() =>
        {
            (View view, TerminalRowTemplate rows) = RowOf(new OutputRow(0, new StyledLine("ok" + new string(' ', 200) + "curl", [])));
            List<bool> seen = [];
            foreach (double right in Edges)
            {
                rows.ShowEdge(right);
                seen.Add(ShowsMore(view));
            }

            view.BindingContext = new OutputRow(1, new StyledLine("ok", []));
            seen.Add(ShowsMore(view));
            return seen;
        });

        shown.ShouldBe([true, false, true, false]);
    }

    /// <summary>A program can print "exited with code 0". It can't print Saffron's font, the rule over its words, or its name to a screen reader.</summary>
    [Fact]
    public void Saffrons_own_words_are_drawn_as_no_output_can_be()
    {
        string words = TerminalSentences.End(new CommandRun("a", CommandState.Exited, 0, CommandActor.Agent, null))!;
        (View note, View printed) = Ui(() => (RowOf(new TerminalNoteRow(words)).View, RowOf(new OutputRow(0, new StyledLine(words, []))).View));

        (Rules(note), Rules(printed)).ShouldBe((1, 0));
        SemanticProperties.GetDescription(note).ShouldBe("Saffron: exited with code 0");
        SemanticProperties.GetDescription(printed).ShouldBeNull();

        static int Rules(View view) => All<BoxView>(view).Count(box => box.Opacity == 1);
    }

    private static ContentButton Named(View view, string id) => All<ContentButton>(view).Single(button => DesignId.GetId(button) == id);

    [Fact]
    public void A_tab_says_its_command_and_state_and_its_cross_says_what_it_closes()
    {
        View view = Ui(() => new TerminalTabView(() => true) { BindingContext = new TerminalTab(1, Run(), _ => { }, _ => { }) });

        SemanticProperties.GetDescription(Named(view, "button:npm test")).ShouldBe(TerminalSentences.TabName(Run()));
        SemanticProperties.GetDescription(Named(view, "button:Close npm test")).ShouldBe(TerminalSentences.CloseTab(Run()));
    }

    /// <summary>AC-19: the × that isn't drawn takes no press, nor one that is while the tabs have just moved.</summary>
    [Fact]
    public void A_tabs_cross_takes_a_press_only_while_it_is_drawn_and_the_tabs_are_at_rest()
    {
        bool rests = false;
        ContentButton close = Ui(() => Named(new TerminalTabView(() => rests) { BindingContext = new TerminalTab(1, Run(), _ => { }, _ => { }) }, "button:Close npm test"));
        List<bool> takes = [];

        rests = true;
        takes.Add(close.AcceptsPointerPress!());
        close.Opacity = 1;
        takes.Add(close.AcceptsPointerPress!());
        rests = false;
        takes.Add(close.AcceptsPointerPress!());

        takes.ShouldBe([false, true, false]);
    }

    [Fact]
    public void A_tab_that_is_no_longer_shown_loses_its_fill()
    {
        TerminalTab tab = new(1, Run(), _ => { }, _ => { });
        Border face = Ui(() =>
        {
            TerminalTabView view = new(() => true) { BindingContext = tab };
            view.Resources["Color.SurfaceRaised"] = Colors.Navy;
            view.Resources["Color.TermBgClear"] = Colors.Transparent;
            return All<Border>(view).First();
        });
        List<object?> fills = [];

        foreach (bool shown in new[] { true, false })
        {
            Ui(() => tab.IsSelected = shown);
            fills.Add(face.BackgroundColor);
        }

        fills.ShouldBe([Colors.Navy, Colors.Transparent]);
    }

    private static View Row(CommandState state)
    {
        ToolCallRow row = new(Command(1, state), GroupPosition.Only, openInTerminal: (_, _) => { });
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    [Fact]
    public void A_command_that_ran_offers_its_terminal_on_its_row() =>
        SemanticProperties.GetDescription(Named(Row(CommandState.Running), TranscriptRowTemplate.OpenInTerminalId)).ShouldBe("npm test, open in terminal");

    [Fact]
    public void A_command_that_waits_offers_none() =>
        All<ContentButton>(Row(CommandState.NotStarted)).Where(button => DesignId.GetId(button) == TranscriptRowTemplate.OpenInTerminalId && button.IsVisible).ShouldBeEmpty();

    [Fact]
    public void A_chip_that_cannot_be_read_says_so_and_does_not_open()
    {
        int opened = 0;
        ContentButton chip = Ui(() => Named(new AttachmentChipView { BindingContext = new SentAttachmentChip(new SentAttachment(string.Empty, 0, IsReadable: false), 0, (_, _) => opened++) }, "button:attachment"));

        chip.IsEnabled.ShouldBeFalse();
        SemanticProperties.GetDescription(chip).ShouldBe(TerminalSentences.UnreadableAttachment);
        opened.ShouldBe(0);
    }

    [Fact]
    public void A_chip_of_the_composer_is_taken_away_by_its_cross_which_hands_the_keyboard_on()
    {
        List<string> done = [];
        ContentButton cross = Ui(() => Named(
            new AttachmentChipView(() => true, () => done.Add("moved")) { BindingContext = new AttachmentChip(new MessageAttachment("npm test", "a\nb\nc"), new RelayCommand(() => done.Add("removed"))) },
            "button:Remove attachment"));

        SemanticProperties.GetDescription(cross).ShouldBe(TerminalSentences.RemoveAttachment("npm test", 3));
        Ui(() => { cross.ActivateFromKeyboard(); return 0; });

        done.OrderBy(what => what).ShouldBe(["moved", "removed"]);
    }

    [Fact]
    public void The_drawer_shows_who_ran_the_command_in_capitals_and_says_it_in_words()
    {
        TerminalViewModel terminal = Terminal(1);
        TerminalDrawer drawer = Ui(() => new TerminalDrawer { BindingContext = terminal });

        // The end of what is printed is followed, so a scroll that GTK cut short has to be finished.
        VirtualList.FinishesShortScrolls(All<VirtualList>(drawer).Single()).ShouldBeTrue();

        Label heading = All<Label>(drawer).Single(label => label.Text == "RUN BY DEVELOPER");
        SemanticProperties.GetDescription(heading).ShouldBe("Run by developer");
    }
}
