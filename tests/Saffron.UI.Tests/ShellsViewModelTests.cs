using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0045, stream C, without a view: the tabs of the user's shells, Split, the questions, Run again, Take over and the lines for the thread.</summary>
public sealed class ShellsViewModelTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private readonly Harness _harness = new();
    private readonly ThreadMemory _memory = new();
    private readonly List<ThreadViewModel> _threads = [];
    private readonly List<TerminalFocus> _moves = [];

    public void Dispose()
    {
        foreach (ThreadViewModel thread in _threads)
        {
            Ui(thread.Dispose);
        }

        _harness.Dispose();
    }

    private FakeUserShells Shells => _harness.World.Shells;

    private DialogPresenter Dialogs => _harness.Dialogs;

    private void Ui(Action act) => _harness.Ui.Run(() => { act(); return 0; });

    private T Ui<T>(Func<T> read) => _harness.Ui.Run(read);

    private static ToolCallItem Command(long seq, bool canRunAgain = true, CommandState state = CommandState.Exited) =>
        new(seq, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null)
        {
            Run = new CommandRun("npm test", state, state == CommandState.Exited ? 0 : null, CommandActor.Agent, "developer"),
            CanRunAgain = canRunAgain,
        };

    /// <summary>The thread as the window shows it, with these commands, the drawer open and its shells' tabs come.</summary>
    private async Task<ThreadViewModel> ShownAsync(ToolCallItem[]? commands = null, RoundsCard? rounds = null, bool open = true)
    {
        _harness.World.Threads.AddThread(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            commands ?? [], Free, rounds: rounds);
        ThreadViewModel thread = new(_harness.Services, Id, memory: _memory);
        _threads.Add(thread);
        thread.Terminal.FocusMoves += _moves.Add;
        Ui(thread.Activate);
        await _harness.Ui.Until(() => thread.Title.Length > 0 && thread.Terminal.Shells.HasArrived && thread.Terminal.Tabs.Count == Math.Min(1, commands?.Length ?? 0));
        await _harness.Ui.Until(() => rounds is null || thread.Rows.Rows.OfType<RoundsCardRow>().Any());
        if (open)
        {
            Ui(thread.Terminal.Open);
        }

        return thread;
    }

    /// <summary>What was asked of the engine is done, and what it says of the tabs has come.</summary>
    private Task DoneAsync(ShellsViewModel shells) => Ui(() => shells.Asked);

    private async Task<ShellTabItem> OpenAsync(ThreadViewModel thread)
    {
        ShellsViewModel shells = thread.Terminal.Shells;
        int before = Ui(() => shells.Tabs.Count);
        Ui(shells.Open);
        await DoneAsync(shells);
        await _harness.Ui.Until(() => shells.Tabs.Count > before && _moves.LastOrDefault() == TerminalFocus.Shell);
        return Ui(() => shells.Tabs[^1]);
    }

    private async Task<DialogRequest> QuestionAsync()
    {
        await _harness.Ui.Until(() => Dialogs.Current is not null);
        return Dialogs.Current!;
    }

    private void Answer(string button) => Ui(() => Dialogs.Choose(Dialogs.Current!.Buttons.ToList().FindIndex(one => one.Text == button)));

    // ---- AC-1: only the user's press starts a shell ----

    [Fact]
    public async Task An_open_drawer_with_no_tab_offers_a_shell_and_starts_none()
    {
        ThreadViewModel thread = await ShownAsync();

        (thread.Terminal.IsEmpty, thread.Terminal.HasAnyTab, thread.Terminal.EmptyText).ShouldBe((true, false, ShellSentences.Empty));
        thread.Terminal.Shells.ShowsCommands.ShouldBeTrue();
        Shells.Opens.ShouldBeEmpty();
        _moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task Plus_opens_a_shell_at_the_drawers_size_shows_it_and_gives_it_the_keys()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        shells.Room = new ShellSize(120, 9);

        ShellTabItem tab = await OpenAsync(thread);

        Shells.Opens.ShouldBe([new ShellOpenRequest(Id, new ShellSize(120, 9))]);
        (tab.Label, tab.IsSelected, tab.State).ShouldBe(("Shell 1", true, ShellSentences.TypeHere));
        (shells.Left, shells.ShowsCommands, shells.EverOpened).ShouldBe((tab, false, true));
        thread.Terminal.Tabs[0].IsSelected.ShouldBeFalse();
        _moves.ShouldBe([TerminalFocus.Shell]);
    }

    [Fact]
    public async Task Where_shells_are_not_supported_nothing_offers_one()
    {
        Shells.IsSupported = false;
        ThreadViewModel thread = new(_harness.Services, Id, memory: _memory);
        _threads.Add(thread);
        thread.Terminal.FocusMoves += _moves.Add;
        Ui(thread.Activate);
        Ui(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.None, CanPause: true),
            [Command(1)], 1, HasOlder: false, Free) { Rounds = new RoundsCard(2, 3, "reviewer") })])));

        thread.Terminal.Shells.IsSupported.ShouldBeFalse();
        thread.Terminal.Shells.Screens.ShouldBeNull();
        thread.Terminal.OffersRunAgain.ShouldBeFalse();
        thread.Terminal.EmptyText.ShouldBe(TerminalSentences.Empty);
        thread.Rows.Rows.OfType<RoundsCardRow>().Single().Buttons.Select(button => button.Label).ShouldNotContain(ShellSentences.TakeOver);
        _harness.Keyboard.Press(ThreadViewModel.ShellChord).ShouldBeFalse();
        Ui(thread.Terminal.Shells.Open);
        Shells.Opens.ShouldBeEmpty();
        _moves.ShouldBeEmpty();
    }

    /// <summary>A second press while the first is on its way, or while its question is open, is no second shell.</summary>
    [Fact]
    public async Task A_second_press_while_the_first_is_on_its_way_starts_nothing()
    {
        ThreadViewModel thread = await ShownAsync();
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: true));
        Ui(thread.Terminal.Shells.Open);
        await QuestionAsync();

        Ui(thread.Terminal.Shells.Open);
        Answer("Cancel");
        await DoneAsync(thread.Terminal.Shells);

        Shells.Opens.Count.ShouldBe(1);
        await OpenAsync(thread);
        Shells.Opens.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(ShellRefusal.TooManyInThread)]
    [InlineData(ShellRefusal.FolderChanged)]
    public async Task A_refusal_is_said_in_the_drawer_and_moves_no_keys(ShellRefusal reason)
    {
        ThreadViewModel thread = await ShownAsync();
        Shells.NextOpen = new ShellRefused(reason);

        Ui(thread.Terminal.Shells.Open);
        await _harness.Ui.Until(() => thread.Terminal.Shells.HasNotice);

        thread.Terminal.Shells.Notice.ShouldBe(ShellSentences.Refused(reason));
        thread.Terminal.Shells.OffersCopy.ShouldBeFalse();
        _moves.ShouldBeEmpty();
        Ui(thread.Terminal.Shells.DismissNotice);
        thread.Terminal.Shells.HasNotice.ShouldBeFalse();
    }

    // ---- AC-2a: the folder ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_folders_question_shows_the_folder_and_its_default_is_cancel(bool offersHome)
    {
        ThreadViewModel thread = await ShownAsync();
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", offersHome));

        Ui(thread.Terminal.Shells.Open);
        DialogRequest question = await QuestionAsync();

        (question.Title, question.IsAskedFor, question.Text!.Rows.Single().Text).ShouldBe((ShellSentences.FolderTitle, true, "~/project"));
        question.Buttons[question.FocusedButton].Text.ShouldBe("Cancel");
        question.CancelButton.ShouldBe(question.FocusedButton);
        question.Buttons.Select(button => button.Text).ShouldBe(offersHome ? ["Cancel", ShellSentences.OpenHere, ShellSentences.OpenHome] : ["Cancel", ShellSentences.OpenHere]);
        _harness.Keyboard.Press(Escape);
        await DoneAsync(thread.Terminal.Shells);
        Shells.Opens.Count.ShouldBe(1);
        thread.Terminal.Shells.Tabs.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ShellSentences.OpenHere, ShellFolderChoice.Here)]
    [InlineData(ShellSentences.OpenHome, ShellFolderChoice.Home)]
    public async Task The_answer_is_given_by_the_questions_id_once_and_is_not_remembered(string button, ShellFolderChoice choice)
    {
        ThreadViewModel thread = await ShownAsync();
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.CouldNotTell, "~/project", OffersHome: true));
        Ui(thread.Terminal.Shells.Open);
        await QuestionAsync();
        Answer(button);
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 1);

        await OpenAsync(thread);

        Shells.Opens.Select(open => open.Folder).ShouldBe([null, new ShellFolderAnswer("q1", choice), null]);
    }

    /// <summary>The folder changed while the user read: the engine asks anew, and the first answer isn't given again.</summary>
    [Fact]
    public async Task Asked_again_it_is_asked_again()
    {
        ThreadViewModel thread = await ShownAsync();
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: true));
        Ui(thread.Terminal.Shells.Open);
        await QuestionAsync();
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q2", ShellFolderFinding.CouldNotTell, "~/project", OffersHome: true));
        Answer(ShellSentences.OpenHere);
        await _harness.Ui.Until(() => Dialogs.Current is { } again && ReferenceEquals(again.Body[0].Text, ShellSentences.FolderText(ShellFolderFinding.CouldNotTell)));

        Answer("Cancel");
        await DoneAsync(thread.Terminal.Shells);

        Shells.Opens.Select(open => open.Folder?.Question).ShouldBe([null, "q1"]);
        thread.Terminal.Shells.Tabs.ShouldBeEmpty();
    }

    // ---- AC-4: the tabs ----

    [Fact]
    public async Task A_shell_that_ends_says_how_keeps_its_tab_and_stays_in_view()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        _moves.Clear();

        Shells.End(tab.Id, ShellEndKind.Exited, 3);
        await _harness.Ui.Until(() => !tab.Tab.IsRunning);

        tab.State.ShouldStartWith("Ended with code 3 at ");
        tab.AccessibleName.ShouldContain("Ended with code 3");
        thread.Terminal.Shells.Left.ShouldBe(tab);
        _moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_bar_says_that_an_agent_works_in_the_folder_and_nothing_of_lines_that_were_let_go()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);

        Shells.Change(tab.Id, now => now with { ScrollbackCut = true });
        await _harness.Ui.Until(() => tab.SaysCut);
        (tab.State, tab.AccessibleName.Contains(ShellSentences.ScrollbackCut)).ShouldBe((ShellSentences.TypeHere, false));
        Shells.Change(tab.Id, now => now with { AgentWorking = true });
        await _harness.Ui.Until(() => tab.State == ShellSentences.AgentWorking);
        Shells.Change(tab.Id, now => now with { AgentWorking = false, ScrollbackCut = false });
        await _harness.Ui.Until(() => tab.State == ShellSentences.TypeHere);
    }

    /// <summary>Another thread and back, and the drawer closed and opened: the shell is there, in view as it was, and gets no keys.</summary>
    [Fact]
    public async Task Coming_back_to_the_thread_shows_the_shell_that_was_in_view_and_gives_it_nothing()
    {
        ThreadViewModel first = await ShownAsync([Command(1)]);
        await OpenAsync(first);
        ShellTabItem second = await OpenAsync(first);
        Ui(() => first.Terminal.Shells.Look(first.Terminal.Shells.Tabs[0]));
        Ui(first.Dispose);
        _threads.Clear();
        _moves.Clear();

        ThreadViewModel back = new(_harness.Services, Id, memory: _memory);
        _threads.Add(back);
        back.Terminal.FocusMoves += _moves.Add;
        Ui(back.Activate);
        await _harness.Ui.Until(() => back.Terminal.Shells.Tabs.Count == 2 && back.Terminal.HasTabs);

        back.Terminal.Shells.Left!.Label.ShouldBe("Shell 1");
        back.Terminal.Shells.ShowsCommands.ShouldBeFalse();
        second.Label.ShouldBe("Shell 2");
        _moves.ShouldBeEmpty();
        Shells.Opens.Count.ShouldBe(2);
    }

    // ---- AC-5, AC-5b: closing ----

    [Fact]
    public async Task A_tab_with_nothing_in_it_closes_without_a_question_and_the_one_beside_it_is_shown_without_the_keys()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        _moves.Clear();

        Ui(() => thread.Terminal.Shells.Close(second));
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 1);

        thread.Terminal.Shells.Left.ShouldBe(first);
        first.IsSelected.ShouldBeTrue();
        Dialogs.Current.ShouldBeNull();
        _moves.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Cancel", 1)]
    [InlineData(ShellSentences.CloseAnyway, 0)]
    public async Task With_a_program_in_it_the_question_names_the_shell_and_the_program(string answer, int left)
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        Shells.SetPrograms(tab.Id, "vim");

        Ui(() => thread.Terminal.Shells.Close(tab));
        DialogRequest question = await QuestionAsync();
        (question.Title, question.Body.Single().Text).ShouldBe((ShellSentences.CloseTitle("Shell 1"), "vim is running in it, and will be ended."));
        (question.Buttons[question.FocusedButton].Text, question.IsAskedFor).ShouldBe(("Cancel", true));
        Answer(answer);
        await DoneAsync(thread.Terminal.Shells);

        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == left);
    }

    /// <summary>The × works again after a Cancel, names the shell whose tab it is, and pressed twice asks once.</summary>
    [Fact]
    public async Task After_cancel_the_tab_can_be_closed_as_before()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        ShellTabItem tab = await OpenAsync(thread);
        Shells.SetPrograms(tab.Id, "vim");
        for (int time = 0; time < 2; time++)
        {
            Ui(() => thread.Terminal.Shells.Close(tab));
            Ui(() => thread.Terminal.Shells.Close(tab));
            (await QuestionAsync()).Title.ShouldBe(ShellSentences.CloseTitle("Shell 2"));
            Answer("Cancel");
            await DoneAsync(thread.Terminal.Shells);
            await _harness.Ui.Until(() => !tab.IsClosing);
        }

        Shells.Closes.ShouldBe([tab.Id, tab.Id]);
        thread.Terminal.Shells.HasNotice.ShouldBeFalse();
    }

    /// <summary>The code review's 6: what the user pressed for is not dropped without a word because another dialog is open.</summary>
    [Theory]
    [InlineData("close")]
    [InlineData("text")]
    [InlineData("folder")]
    public async Task A_question_that_meets_another_says_so(string question)
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem tab = await OpenAsync(thread);
        Shells.SetPrograms(tab.Id, "vim");
        DialogRequest open = ShellDialogs.StillRunning("sudo");
        _ = Ui(() => Dialogs.ShowAsync(open));
        switch (question)
        {
            case "close":
                Ui(() => shells.Close(tab));
                break;
            case "text":
                Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);
                Ui(() => shells.RunAgain(1));
                break;
            default:
                Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: true));
                Ui(shells.Open);
                break;
        }

        await DoneAsync(shells);

        shells.Notice.ShouldBe(ShellSentences.OverQuestion);
        Dialogs.Current.ShouldBe(open);
        (shells.Tabs.Count, Shells.RunAgains.Count(run => run.Text is not null), Shells.Opens.Count(shell => shell.Folder is not null)).ShouldBe((1, 0, 0));
    }

    /// <summary>A shell's end can take ten seconds: the rest of the page goes on meanwhile, and the × asks for no second one.</summary>
    [Fact]
    public async Task A_close_that_takes_long_holds_nothing_else_up()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem slow = await OpenAsync(thread);
        TaskCompletionSource ends = new();
        Shells.CloseTakes = ends.Task;
        Ui(() => thread.Terminal.Shells.Close(slow));
        slow.IsClosing.ShouldBeTrue();

        ShellTabItem other = await OpenAsync(thread);
        thread.Terminal.Shells.Left.ShouldBe(other);
        thread.Terminal.Shells.Tabs.Count.ShouldBe(2);

        ends.SetResult();
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 1);
        thread.Terminal.Shells.Tabs.Single().ShouldBe(other);
    }

    [Fact]
    public async Task What_could_not_be_ended_is_said_after_the_close()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        Shells.NextStillRunning = new ShellPrograms(["sudo"], 0);

        Ui(() => thread.Terminal.Shells.Close(tab));
        await _harness.Ui.Until(() => thread.Terminal.Shells.HasNotice);

        thread.Terminal.Shells.Notice.ShouldBe(ShellSentences.StillRunning(new ShellPrograms(["sudo"], 0)));
    }

    /// <summary>The user went to another thread while the programs were ended: there is no drawer to say it in, so a dialog does, and it takes no shell's keys.</summary>
    [Fact]
    public async Task It_is_said_too_when_the_user_is_somewhere_else_by_then()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        Shells.SetPrograms(tab.Id, "sudo");
        Shells.NextStillRunning = new ShellPrograms(["sudo"], 0);
        Ui(() => thread.Terminal.Shells.Close(tab));
        await QuestionAsync();
        Ui(thread.Dispose);
        _threads.Clear();

        Answer(ShellSentences.CloseAnyway);
        await _harness.Ui.Until(() => Dialogs.Current?.Title == ShellSentences.StillRunningTitle);

        Dialogs.Current!.IsAskedFor.ShouldBeFalse();
        Dialogs.Current.Body.Single().Text.ShouldBe(ShellSentences.StillRunning(new ShellPrograms(["sudo"], 0)));
    }

    /// <summary>The page is gone: nothing that comes yet is shown on it, said on it, or gets keys through it.</summary>
    [Fact]
    public async Task Nothing_reaches_a_page_that_has_gone()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem tab = await OpenAsync(thread);
        int pasted = 0;
        Ui(() => shells.AskPaste(tab.Id, new ShellPasteAsks("p1", "ls\n"), droppedTyping: false, _ => pasted++));
        _moves.Clear();
        Ui(thread.Dispose);
        _threads.Clear();

        Answer(ShellSentences.Paste);
        await DoneAsync(shells);
        Ui(shells.Open);
        await DoneAsync(shells);
        Ui(() => shells.Select(tab));

        (pasted, shells.HasNotice).ShouldBe((0, false));
        _moves.ShouldBeEmpty();

        // Its tabs are no longer followed, nor is Escape its menu's.
        await Shells.OpenAsync(new ShellOpenRequest(Id, new ShellSize(80, 24)), CancellationToken.None);
        Ui(() => shells.Tabs.Count).ShouldBe(1);
    }

    [Fact]
    public async Task A_menu_goes_with_its_page()
    {
        ThreadViewModel thread = await ShownAsync();
        Ui(() => thread.Terminal.Shells.OpenMenu(null, null, () => { }, null));

        Ui(thread.Dispose);
        _threads.Clear();

        thread.Terminal.Shells.IsMenuOpen.ShouldBeFalse();
        _harness.Keyboard.Press(Escape).ShouldBeFalse();
    }

    /// <summary>A tab that moved under the pointer as another went: its × takes no press at once.</summary>
    [Fact]
    public async Task A_close_that_came_under_the_pointer_takes_no_press_at_once()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        _harness.Time.Advance(TimeSpan.FromSeconds(1));
        shells.CloseGuard.AcceptsPointerPress().ShouldBeTrue();

        Ui(() => shells.Close(second));
        await _harness.Ui.Until(() => shells.Tabs.Count == 1);

        shells.CloseGuard.AcceptsPointerPress().ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length);
        shells.CloseGuard.AcceptsPointerPress().ShouldBeTrue();
    }

    /// <summary>Delete held on the strip closes one shell, not each that comes into its place.</summary>
    [Fact]
    public async Task A_held_delete_closes_one_shell()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        await OpenAsync(thread);
        KeyChord delete = new(KeyModifiers.None, KeyNames.Delete);

        Ui(() => TerminalKeys.ForTabs(thread.Terminal, delete)).ShouldBeTrue();
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 1);
        _harness.Keyboard.IsRepeat = true;
        Ui(() => TerminalKeys.ForTabs(thread.Terminal, delete)).ShouldBeTrue();

        await DoneAsync(thread.Terminal.Shells);
        Shells.Closes.Count.ShouldBe(1);
        thread.Terminal.Shells.Tabs.ShouldHaveSingleItem().IsClosing.ShouldBeFalse();
    }

    // ---- AC-10, AC-10a: the keys ----

    [Fact]
    public async Task Pressing_a_tab_gives_its_shell_the_keys_and_going_there_with_the_strips_keys_does_not()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem first = await OpenAsync(thread);
        await OpenAsync(thread);
        _moves.Clear();

        Ui(() => thread.Terminal.SelectTab(ListKey.LineUp)).ShouldBeTrue();
        thread.Terminal.Shells.Left.ShouldBe(first);
        Ui(() => thread.Terminal.SelectTab(ListKey.LineUp)).ShouldBeFalse();
        Ui(() => thread.Terminal.SelectTab(ListKey.End)).ShouldBeTrue();
        thread.Terminal.Shells.ShowsCommands.ShouldBeTrue();
        thread.Terminal.Tabs[0].IsSelected.ShouldBeTrue();
        _moves.ShouldBeEmpty();

        first.SelectCommand.Execute(null);
        _moves.ShouldBe([TerminalFocus.Shell]);
        thread.Terminal.Shells.Left.ShouldBe(first);
    }

    [Fact]
    public async Task The_key_opens_the_drawer_and_goes_into_the_shell_seen_last()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem first = await OpenAsync(thread);
        await OpenAsync(thread);
        Ui(() => first.SelectCommand.Execute(null));
        Ui(() => thread.Terminal.Select(thread.Terminal.Tabs[0]));
        Ui(thread.Terminal.Close);
        _moves.Clear();

        Ui(() => _harness.Keyboard.Press(ThreadViewModel.ShellChord)).ShouldBeTrue();

        thread.Terminal.IsOpen.ShouldBeTrue();
        thread.Terminal.Shells.Left.ShouldBe(first);
        _moves.ShouldBe([TerminalFocus.Shell]);
        Shells.Opens.Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_no_shell_the_key_starts_none_and_goes_to_the_button_that_does()
    {
        ThreadViewModel thread = await ShownAsync(open: false);

        Ui(() => _harness.Keyboard.Press(ThreadViewModel.ShellChord)).ShouldBeTrue();

        _moves.ShouldBe([TerminalFocus.OpenShell]);
        thread.Terminal.IsOpen.ShouldBeTrue();
        Shells.Opens.ShouldBeEmpty();
    }

    /// <summary>Ctrl+` held in the shell brought the user to the message; it doesn't take them back in.</summary>
    [Fact]
    public async Task The_key_held_does_nothing()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        _moves.Clear();
        _harness.Keyboard.IsRepeat = true;

        Ui(() => _harness.Keyboard.Press(ThreadViewModel.ShellChord)).ShouldBeTrue();

        _moves.ShouldBeEmpty();
    }

    [Fact]
    public async Task Leaving_the_shell_goes_to_the_message_which_a_maximised_drawer_gives_way_to()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        Ui(thread.Terminal.ToggleMaximise);
        _moves.Clear();

        Ui(thread.Terminal.LeaveShell);

        thread.Terminal.IsMaximised.ShouldBeFalse();
        _moves.ShouldBe([TerminalFocus.Composer]);
    }

    /// <summary>A shell the user waited for is shown, but doesn't take the keys from the message they went on to.</summary>
    [Fact]
    public async Task A_shell_that_comes_late_takes_no_keys_from_where_the_user_types_now()
    {
        ThreadViewModel thread = await ShownAsync();
        object? typesIn = null;
        Ui(() => thread.Terminal.Shells.KeysAreIn = () => typesIn);
        Shells.NextOpen = new ShellFolderAsks(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: true));
        Ui(thread.Terminal.Shells.Open);
        await QuestionAsync();

        TaskCompletionSource comes = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Shells.StartTakes = comes.Task;
        Answer(ShellSentences.OpenHere);
        typesIn = "the message";
        comes.SetResult();
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Left is not null);

        _moves.ShouldBeEmpty();
    }

    /// <summary>It may have been lost while the user read: nobody would see what is put there.</summary>
    [Fact]
    public async Task A_yes_puts_nothing_in_a_shell_that_was_lost_meanwhile()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem tab = await OpenAsync(thread);
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);
        Ui(() => thread.Terminal.Shells.RunAgain(1));
        await QuestionAsync();
        Ui(() => tab.IsLost = true);

        Answer(ShellSentences.RunAgainPut);
        await DoneAsync(thread.Terminal.Shells);

        Shells.RunAgains.Count.ShouldBe(1);
        thread.Terminal.Shells.Notice.ShouldBe(ShellSentences.Lost);
    }

    [Fact]
    public async Task Take_over_goes_to_no_shell_that_has_ended()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        Shells.End(second.Id);
        await _harness.Ui.Until(() => !second.Tab.IsRunning);

        Ui(thread.Terminal.TakeOver);
        thread.Terminal.Shells.Left.ShouldBe(first);

        Shells.End(first.Id);
        await _harness.Ui.Until(() => !first.Tab.IsRunning);
        Ui(thread.Terminal.TakeOver);
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 3);
    }

    /// <summary>The shell seen last has closed: the commands' neighbour in Split, and the key from the message, is one there is.</summary>
    [Fact]
    public async Task The_shell_seen_last_is_forgotten_with_its_tab()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        Ui(() => thread.Terminal.Select(thread.Terminal.Tabs[0]));
        _memory.Shells.LastSeen.ShouldBe(second.Id);

        Ui(() => thread.Terminal.Shells.Close(second));
        await _harness.Ui.Until(() => thread.Terminal.Shells.Tabs.Count == 1);

        _memory.Shells.LastSeen.ShouldBeNull();
        Ui(thread.Terminal.EnterShell);
        thread.Terminal.Shells.Left.ShouldBe(first);
    }

    [Fact]
    public async Task Take_over_goes_to_no_shell_that_is_lost()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        Ui(() => second.IsLost = true);

        Ui(thread.Terminal.TakeOver);

        thread.Terminal.Shells.Left.ShouldBe(first);
        Shells.Opens.Count.ShouldBe(2);
    }

    // ---- AC-20: Split ----

    [Fact]
    public async Task Split_can_be_pressed_only_with_a_shell_and_says_so()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        List<(bool, bool, string)> offered = [Offer()];
        await OpenAsync(thread);
        offered.Add(Offer());
        Ui(() => shells.SetFitsSplit(false));

        offered.ShouldBe([(true, false, "Open a shell to split"), (true, true, string.Empty)]);
        shells.ShowsSplit.ShouldBeFalse();

        (bool, bool, string) Offer() => (shells.ShowsSplit, shells.OffersSplit, shells.SplitTooltip);
    }

    /// <summary>One shell and no command: the other place offers to open another, which comes there.</summary>
    [Fact]
    public async Task A_shell_alone_is_split_beside_the_place_for_another()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem first = await OpenAsync(thread);

        Ui(shells.Split);
        (shells.IsSplitShown, shells.Left, shells.Right, shells.ShowsCommands, thread.Terminal.IsEmpty).ShouldBe((true, first, null, true, true));

        ShellTabItem second = await OpenAsync(thread);
        (shells.IsSplitShown, shells.Left, shells.Right, shells.Active).ShouldBe((true, first, second, DrawerPane.Right));
    }

    /// <summary>Closing the last command's tab leaves no empty place where it was.</summary>
    [Fact]
    public async Task The_last_command_closed_undoes_split()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem shell = await OpenAsync(thread);
        Ui(shells.Split);

        Ui(() => thread.Terminal.Tabs[0].CloseCommand.Execute(null));

        (shells.IsSplitShown, shells.Left, shells.Active).ShouldBe((false, shell, DrawerPane.Left));
    }

    [Fact]
    public async Task Split_puts_the_shell_beside_the_commands_and_a_tab_goes_to_the_active_place()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        _moves.Clear();

        Ui(shells.Split);
        (shells.IsSplitShown, shells.Left, shells.Right, shells.ShowsCommands, shells.Active).ShouldBe((true, second, null, true, DrawerPane.Left));
        (second.IsSelected, thread.Terminal.Tabs[0].IsSelected, shells.SplitName).ShouldBe((true, true, ShellSentences.SplitOn));
        _moves.ShouldBeEmpty();

        // The left is active, so the other shell goes there; the commands stay.
        Ui(() => first.SelectCommand.Execute(null));
        (shells.Left, shells.ShowsCommands).ShouldBe((first, true));

        // The commands are active: the shell already in view is gone to, not shown twice.
        Ui(() => thread.Terminal.Select(thread.Terminal.Tabs[0]));
        shells.Active.ShouldBe(DrawerPane.Right);
        Ui(() => first.SelectCommand.Execute(null));
        (shells.Left, shells.Right, shells.Active).ShouldBe((first, null, DrawerPane.Left));

        Ui(shells.Split);
        (shells.IsSplitShown, shells.Left, shells.ShowsCommands).ShouldBe((false, first, false));
    }

    [Fact]
    public async Task Two_shells_stand_side_by_side_and_closing_one_leaves_the_other_alone()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        Ui(shells.Split);
        (shells.Left, shells.Right).ShouldBe((second, first));
        _moves.Clear();

        Ui(() => shells.Close(second));
        await _harness.Ui.Until(() => shells.Tabs.Count == 1);

        (shells.IsSplitShown, shells.Left, shells.Right, shells.OffersSplit).ShouldBe((false, first, null, true));
        _moves.ShouldBeEmpty();
    }

    /// <summary>The right panel over the thread leaves no room for two: the active place alone is shown, and Split is back as it was when there is.</summary>
    [Fact]
    public async Task Without_room_only_the_active_place_is_shown_and_split_comes_back()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        ShellTabItem shell = await OpenAsync(thread);
        Ui(shells.Split);

        Ui(() => shells.SetFitsSplit(false));
        (shells.IsSplitShown, shells.Left, shells.ShowsCommands).ShouldBe((false, shell, false));
        Ui(() => shells.SetFitsSplit(true));
        (shells.IsSplitShown, shells.Left, shells.ShowsCommands).ShouldBe((true, shell, true));
    }

    // ---- AC-15 to AC-16: Run again ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_again_is_offered_only_for_a_command_that_ran(bool ran)
    {
        ThreadViewModel thread = await ShownAsync([Command(1, canRunAgain: ran)]);

        thread.Terminal.OffersRunAgain.ShouldBe(ran);
        Ui(thread.Terminal.RunAgain);
        await DoneAsync(thread.Terminal.Shells);
        Shells.RunAgains.Count.ShouldBe(ran ? 1 : 0);
    }

    /// <summary>A row above what is loaded says it by itself.</summary>
    [Fact]
    public async Task Run_again_is_offered_for_an_older_command_opened_from_its_row()
    {
        ThreadViewModel thread = await ShownAsync([Command(5)]);
        Ui(() => thread.Terminal.Open(2, Command(2).Run!, canRunAgain: true));

        thread.Terminal.OffersRunAgain.ShouldBeTrue();
        Ui(() => thread.Terminal.Open(1, Command(1).Run!, canRunAgain: false));
        thread.Terminal.OffersRunAgain.ShouldBeFalse();
    }

    [Fact]
    public async Task Run_again_names_the_shell_in_view_or_the_one_seen_last_of_this_thread()
    {
        await Shells.OpenAsync(new ShellOpenRequest(new ThreadId("another"), new ShellSize(80, 24)), CancellationToken.None);
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellsViewModel shells = thread.Terminal.Shells;
        Ui(thread.Terminal.RunAgain);
        await DoneAsync(shells);
        await _harness.Ui.Until(() => shells.Tabs.Count == 1);
        ShellTabItem second = await OpenAsync(thread);
        Ui(() => shells.Look(shells.Tabs[0]));
        Ui(() => thread.Terminal.Select(thread.Terminal.Tabs[0]));
        Ui(thread.Terminal.RunAgain);
        await DoneAsync(shells);

        // Two shells side by side: the one with the keys.
        Ui(shells.Split);
        Ui(() => shells.Select(shells.Tabs[0]));
        Ui(() => shells.Activate(DrawerPane.Left));
        Ui(() => shells.RunAgain(1));
        await DoneAsync(shells);

        Shells.RunAgains.Select(run => run.Shown).ShouldBe([null, shells.Tabs[0].Id, shells.Tabs[0].Id]);
        Shells.RunAgains.ShouldAllBe(run => run.Thread == Id && run.CallSeq == 1);
        second.IsSelected.ShouldBeFalse();
    }

    [Fact]
    public async Task With_two_shells_side_by_side_run_again_names_the_one_with_the_keys()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        await OpenAsync(thread);
        await OpenAsync(thread);
        Ui(shells.Split);

        foreach (DrawerPane pane in (DrawerPane[])[DrawerPane.Right, DrawerPane.Left])
        {
            Ui(() => shells.Activate(pane));
            Ui(() => shells.RunAgain(1));
            await DoneAsync(shells);
        }

        shells.Right.ShouldNotBeNull();
        Shells.RunAgains.Select(run => run.Shown).ShouldBe([shells.Right.Id, shells.Left!.Id]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_text_question_names_its_shell_shows_the_exact_text_and_goes_to_that_shell(bool yes)
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem first = await OpenAsync(thread);
        ShellTabItem second = await OpenAsync(thread);
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "echo 1\n**not bold** [x](http://y)", RunAgainReasons.SeveralLines, second.Id);
        Ui(() => thread.Terminal.Shells.Look(first));
        _moves.Clear();

        Ui(() => thread.Terminal.Shells.RunAgain(1));
        DialogRequest question = await QuestionAsync();
        question.Title.ShouldBe(ShellSentences.RunAgainTitle("Shell 2"));
        question.Body.Single().Text.ShouldStartWith("It has several lines.");
        question.Text!.Rows.Select(row => row.Text).ShouldBe(["echo 1", "**not bold** [x](http://y)"]);
        (question.Buttons[question.FocusedButton].Text, question.IsAskedFor).ShouldBe(("Cancel", true));
        Answer(yes ? ShellSentences.RunAgainPut : "Cancel");
        await DoneAsync(thread.Terminal.Shells);

        if (!yes)
        {
            (Shells.RunAgains.Count, thread.Terminal.Shells.Left).ShouldBe((1, first));
            _moves.ShouldBeEmpty();
            return;
        }

        (Shells.RunAgains[1].Text, Shells.RunAgains[1].Shown).ShouldBe(("text-1", second.Id));
        await _harness.Ui.Until(() => thread.Terminal.Shells.Left == second);
        _moves.ShouldBe([TerminalFocus.Shell]);
    }

    [Fact]
    public async Task The_folder_question_of_run_again_never_offers_the_home_folder()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        Shells.NextRunAgain = new RunAgainAsksFolder(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: true));

        Ui(thread.Terminal.RunAgain);
        DialogRequest question = await QuestionAsync();
        question.Buttons.Select(button => button.Text).ShouldBe(["Cancel", ShellSentences.OpenHere]);
        question.FocusedButton.ShouldBe(0);
        Answer(ShellSentences.OpenHere);
        await DoneAsync(thread.Terminal.Shells);

        Shells.RunAgains.Select(run => run.Folder).ShouldBe([null, new ShellFolderAnswer("q1", ShellFolderChoice.Here)]);
    }

    [Fact]
    public async Task What_is_not_on_the_prompt_is_said_with_copy_and_the_shell_that_was_opened_is_shown()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem opened = await OpenAsync(thread);
        Ui(() => thread.Terminal.Select(thread.Terminal.Tabs[0]));
        _moves.Clear();
        RunAgainRefused refused = new(RunAgainRefusal.NotAtPrompt, Copy: "npm test", Opened: opened.Id);
        Shells.NextRunAgain = refused;

        Ui(thread.Terminal.RunAgain);
        await _harness.Ui.Until(() => thread.Terminal.Shells.HasNotice);

        (thread.Terminal.Shells.Notice, thread.Terminal.Shells.OffersCopy).ShouldBe((ShellSentences.Refused(refused), true));
        thread.Terminal.Shells.Left.ShouldBe(opened);
        _moves.ShouldBeEmpty();
        Ui(thread.Terminal.Shells.CopyRefused);
        _harness.Copied.ShouldBe(["npm test"]);
        thread.Terminal.Shells.HasNotice.ShouldBeFalse();
    }

    /// <summary>Return held on "Run again in my shell" asks once.</summary>
    [Fact]
    public async Task A_held_return_on_run_again_asks_nothing_more()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        _harness.Keyboard.IsRepeat = true;

        Ui(thread.Terminal.RunAgain);

        await DoneAsync(thread.Terminal.Shells);
        Shells.RunAgains.ShouldBeEmpty();
    }

    /// <summary>The folder's answer is for the folder's question: it isn't sent again with the text's.</summary>
    [Fact]
    public async Task Asked_about_the_folder_and_then_the_text_each_answer_is_sent_once()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem tab = await OpenAsync(thread);
        Shells.NextRunAgain = new RunAgainAsksFolder(new ShellFolderQuestion("q1", ShellFolderFinding.Repository, "~/project", OffersHome: false));
        Ui(() => thread.Terminal.Shells.RunAgain(1));
        await QuestionAsync();
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);

        Answer(ShellSentences.OpenHere);
        await _harness.Ui.Until(() => Dialogs.Current?.Title == ShellSentences.RunAgainTitle("Shell 1"));
        Answer(ShellSentences.RunAgainPut);
        await DoneAsync(thread.Terminal.Shells);

        Shells.RunAgains.Select(run => (run.Folder?.Question, run.Text)).ShouldBe([(null, null), ("q1", null), (null, "text-1")]);
    }

    /// <summary>The page went while a question was open: it can still be closed, and nothing comes of a yes.</summary>
    [Fact]
    public async Task A_question_outlives_the_page_only_to_be_closed()
    {
        ThreadViewModel thread = await ShownAsync([Command(1)]);
        ShellTabItem tab = await OpenAsync(thread);
        Shells.NextRunAgain = new RunAgainAsksText("text-1", "a\nb", RunAgainReasons.SeveralLines, tab.Id);
        Ui(() => thread.Terminal.Shells.RunAgain(1));
        await QuestionAsync();
        _moves.Clear();
        Shells.Tokens.Count.ShouldBe(2);
        Shells.Tokens.ShouldAllBe(token => token.CanBeCanceled && !token.IsCancellationRequested);
        ShellsViewModel shells = thread.Terminal.Shells;
        Ui(thread.Dispose);
        _threads.Clear();

        // Whatever still waits in the engine for this page ends with it.
        Shells.Tokens.ShouldAllBe(token => token.IsCancellationRequested);

        Answer("Cancel");
        await shells.Asked;

        Dialogs.Current.ShouldBeNull();
        _moves.ShouldBeEmpty();
        Shells.RunAgains.Count.ShouldBe(1);
    }

    // ---- AC-17: Take over ----

    [Fact]
    public async Task Take_over_opens_the_drawer_at_a_shell_and_the_card_waits_on()
    {
        ThreadViewModel thread = await ShownAsync(rounds: new RoundsCard(40, 3, "reviewer"), open: false);
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        QuestionButton takeOver = card.Buttons.Single(button => button.Label == ShellSentences.TakeOver);

        Ui(() => takeOver.Command.Execute(null));
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Left is not null);

        (thread.Terminal.IsOpen, card.IsPending, card.Pressed).ShouldBe((true, true, null));
        thread.Rows.Rows.ShouldContain(card);
        Ui(() => takeOver.Command.Execute(null));
        await DoneAsync(thread.Terminal.Shells);
        Shells.Opens.Count.ShouldBe(1);
        _moves.ShouldBe([TerminalFocus.Shell, TerminalFocus.Shell]);
    }

    private async Task<(ThreadViewModel Thread, RoundsCardRow Card)> TakenOverAsync()
    {
        ThreadViewModel thread = await ShownAsync(rounds: new RoundsCard(40, 3, "reviewer"), open: false);
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        Ui(() => TakeOver(card).Command.Execute(null));
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.Left is not null);
        return (thread, card);
    }

    private static QuestionButton TakeOver(RoundsCardRow card) => card.Buttons.Single(button => button.Label == ShellSentences.TakeOver);

    /// <summary>DQ-411, IS-11: one quiet line, true while it stands there.</summary>
    [Fact]
    public async Task After_take_over_the_card_says_where_the_shell_is_until_the_last_one_ends()
    {
        (ThreadViewModel thread, RoundsCardRow card) = await TakenOverAsync();
        card.TakenOver.ShouldBe(ShellSentences.TakenOver);

        Ui(thread.Terminal.Close);
        card.TakenOver.ShouldBe(ShellSentences.TakenOverClosed);
        Ui(thread.Terminal.Open);
        card.TakenOver.ShouldBe(ShellSentences.TakenOver);

        ShellTabItem second = await OpenAsync(thread);
        Shells.End(thread.Terminal.Shells.Tabs[0].Id);
        await _harness.Ui.Until(() => !thread.Terminal.Shells.Tabs[0].Tab.IsRunning);
        card.TakenOver.ShouldBe(ShellSentences.TakenOver);
        Shells.End(second.Id);
        await _harness.Ui.Until(() => !second.Tab.IsRunning);
        card.TakenOver.ShouldBeNull();

        // One opened by hand after that wasn't opened by the card.
        await OpenAsync(thread);
        card.TakenOver.ShouldBeNull();
        card.IsPending.ShouldBeTrue();
    }

    /// <summary>IS-11: it comes under the buttons, which stay where they are in the card; and as the card is another height, a press on its way is let go of.</summary>
    [Fact]
    public async Task The_line_stands_under_the_buttons_and_moves_none_in_the_card()
    {
        (ThreadViewModel thread, RoundsCardRow card) = await TakenOverAsync();
        View view = Ui(() =>
        {
            View made = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(card));
            made.BindingContext = card;
            return made;
        });
        Label line = Ui(() => LaidDown(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.TakenOverId));
        View[] buttons = Ui(() => LaidDown(view).OfType<ContentButton>().ToArray<View>());
        (line.Text, ((View)line.Parent).IsVisible).ShouldBe((ShellSentences.TakenOver, true));
        double[] tops = [.. buttons.Select(button => Top(button, view))];
        Top(line, view).ShouldBeGreaterThan(tops.Max());
        int measured = 0;
        card.HeightChanged = () => measured++;
        _harness.Time.Advance(CardPointerGuard.Length);
        card.AcceptsPointerPress().ShouldBeTrue();

        Ui(() => thread.Terminal.Shells.Tabs.ToList()).ForEach(tab => Shells.End(tab.Id));
        await _harness.Ui.Until(() => card.TakenOver is null);

        Ui(() => LaidDown(view).Count()).ShouldBeGreaterThan(0);
        ((View)line.Parent).IsVisible.ShouldBeFalse();
        buttons.Select(button => Top(button, view)).ShouldBe(tops);
        card.AcceptsPointerPress().ShouldBeFalse();
        measured.ShouldBe(1);
        _harness.Time.Advance(CardPointerGuard.Length);
        card.AcceptsPointerPress().ShouldBeTrue();

        // And as it comes again.
        Ui(() => TakeOver(card).Command.Execute(null));
        await _harness.Ui.Until(() => card.TakenOver is not null);
        card.AcceptsPointerPress().ShouldBeFalse();
        measured.ShouldBe(2);
    }

    private static IEnumerable<Element> LaidDown(View view)
    {
        LaidOut.Attach(view);
        ((IView)view).Measure(700, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, 700, view.DesiredSize.Height));
        return ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();
    }

    private static double Top(View view, View within) => view == within ? 0 : view.Frame.Top + Top((View)view.Parent, within);

    [Fact]
    public async Task A_shell_that_the_card_did_not_open_is_not_said_there_and_one_it_showed_is()
    {
        ThreadViewModel thread = await ShownAsync(rounds: new RoundsCard(40, 3, "reviewer"));
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        await OpenAsync(thread);
        card.TakenOver.ShouldBeNull();

        Ui(() => TakeOver(card).Command.Execute(null));

        card.TakenOver.ShouldBe(ShellSentences.TakenOver);
    }

    [Fact]
    public async Task A_take_over_that_opened_no_shell_says_nothing_then_or_later()
    {
        ThreadViewModel thread = await ShownAsync(rounds: new RoundsCard(40, 3, "reviewer"));
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        Shells.NextOpen = new ShellRefused(ShellRefusal.StartFailed);
        Ui(() => TakeOver(card).Command.Execute(null));
        await DoneAsync(thread.Terminal.Shells);
        await _harness.Ui.Until(() => thread.Terminal.Shells.HasNotice);
        card.TakenOver.ShouldBeNull();

        await OpenAsync(thread);

        card.TakenOver.ShouldBeNull();
    }

    [Fact]
    public async Task The_line_is_there_again_when_the_user_comes_back_to_the_thread_and_not_on_the_next_card()
    {
        (ThreadViewModel thread, _) = await TakenOverAsync();
        _threads.Remove(thread);
        Ui(thread.Dispose);

        ThreadViewModel back = new(_harness.Services, Id, memory: _memory);
        _threads.Add(back);
        Ui(back.Activate);
        await _harness.Ui.Until(() => back.Terminal.Shells.Tabs.Count == 1 && back.Rows.Rows.OfType<RoundsCardRow>().Any());
        back.Rows.Rows.OfType<RoundsCardRow>().Single().TakenOver.ShouldBe(ShellSentences.TakenOver);

        Ui(() => back.Apply(new ThreadDeltaBatch([new RoundsCardChanged(new RoundsCard(60, 4, "reviewer"))])));
        back.Rows.Rows.OfType<RoundsCardRow>().Single().TakenOver.ShouldBeNull();
    }

    // ---- AC-18, AC-18a: lines for the thread ----

    [Fact]
    public async Task Lines_of_a_shell_become_a_chip_that_says_so_and_opens_their_exact_text()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        _moves.Clear();

        Ui(() => thread.Terminal.SendShellSelection(() => Task.FromResult<ShellSelectionText?>(new ShellSelectionText("$ make\n**ok**")), tab.Id));
        await _harness.Ui.Until(() => thread.Composer.HasAttachments);

        thread.Composer.AttachmentsToSend.Single().ShouldBe(new MessageAttachment(string.Empty, "$ make\n**ok**") { Source = AttachmentSource.Shell, ShownAs = "Selected in Shell 1" });
        AttachmentChip chip = thread.Composer.Attachments.Single();
        (chip.Command, chip.Lines, chip.AccessibleName).ShouldBe(("Selected in Shell 1", "2 lines from your shell", "Selected in Shell 1, 2 lines from your shell"));
        chip.RemoveName.ShouldBe("Remove Selected in Shell 1, 2 lines from your shell");
        thread.Composer.ShellNote.ShouldBe($"This goes to {_harness.Providers.Words.Provider} when you send. Check it for passwords and keys.");
        _moves.ShouldBe([TerminalFocus.Composer]);
        Ui(() => chip.OpenCommand!.Execute(null));
        DialogRequest text = await QuestionAsync();
        (text.Title, text.Caption, string.Join('\n', text.Text!.Rows.Select(row => row.Text))).ShouldBe((ShellSentences.AttachmentTitle, "Selected in Shell 1 \u00b7 2 lines", "$ make\n**ok**"));

        // DQ-407: the reminder stands here again.
        text.Reminder.ShouldBe(thread.Composer.ShellNote);
    }

    [Fact]
    public async Task The_text_before_send_shows_every_mark_and_what_is_sent_is_as_it_was()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        const string text = "a\u0301\u0302\u0303\u0304\u0305 \u200bb";
        Ui(() => thread.Terminal.SendShellSelection(() => Task.FromResult<ShellSelectionText?>(new ShellSelectionText(text))));
        await _harness.Ui.Until(() => thread.Composer.HasAttachments);

        Ui(() => thread.Composer.Attachments.Single().OpenCommand!.Execute(null));

        (await QuestionAsync()).Text!.Rows.Single().Text.ShouldBe("a\u0301\u0302\u0303\u0304\\u{0305} \\u{200B}b");
        thread.Composer.AttachmentsToSend.Single().Text.ShouldBe(text);
    }

    [Fact]
    public async Task A_sent_message_shows_a_shells_lines_with_all_that_is_in_them()
    {
        ThreadViewModel thread = await ShownAsync();
        _harness.World.Threads.AttachmentTexts[(Id, 9, 0)] = "ok\u200b";
        Ui(() => thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new UserMessageItem(9, "Look") { Attachments = [new SentAttachment(string.Empty, 1) { Source = AttachmentSource.Shell }] }])])));

        Ui(() => thread.Rows.Rows.OfType<UserMessageRow>().Single().Attachments.Single().OpenCommand.Execute(null));

        DialogRequest text = await QuestionAsync();
        (text.Title, text.Caption, text.Text!.Rows.Single().Text, text.Reminder).ShouldBe((ShellSentences.AttachmentTitle, "1 line", "ok\\u{200B}", null));
    }

    [Fact]
    public async Task A_commands_lines_carry_no_such_line()
    {
        ThreadViewModel thread = await ShownAsync();
        Ui(() => thread.Composer.Attach(new MessageAttachment("npm test", "ok")));

        (thread.Composer.HasShellNote, thread.Composer.ShellNote, thread.Composer.Attachments.Single().OpenCommand).ShouldBe((false, string.Empty, null));
    }

    [Fact]
    public async Task A_selection_that_is_gone_attaches_nothing_and_says_so()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        _moves.Clear();

        Ui(() => thread.Terminal.SendShellSelection(() => Task.FromResult<ShellSelectionText?>(null)));
        await _harness.Ui.Until(() => thread.Terminal.Shells.HasNotice);

        thread.Terminal.Shells.Notice.ShouldBe(ShellSentences.SelectionGone);
        thread.Composer.HasAttachments.ShouldBeFalse();
        _moves.ShouldBeEmpty();
    }

    // ---- AC-14: the paste question ----

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_paste_question_shows_at_once_names_the_shell_and_only_yes_pastes(bool yes, bool dropped)
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        int pasted = 0;

        Ui(() =>
        {
            thread.Terminal.Shells.AskPaste(tab.Id, new ShellPasteAsks("p1", "ls\n"), dropped, _ => pasted++);
            Dialogs.Current.ShouldNotBeNull();
        });
        DialogRequest question = Dialogs.Current!;
        (question.Title, question.IsAskedFor, question.FocusedButton, question.CancelButton).ShouldBe((ShellSentences.PasteTitle("Shell 1"), true, 0, 0));
        question.Text!.Rows.Select(row => row.Text).ShouldBe(["ls", ""]);
        question.Body.Single().Text.Contains(ShellSentences.TypingDropped, StringComparison.Ordinal).ShouldBe(dropped);
        if (yes)
        {
            Answer(ShellSentences.Paste);
        }
        else
        {
            _harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Enter));
        }

        await DoneAsync(thread.Terminal.Shells);
        pasted.ShouldBe(yes ? 1 : 0);
    }

    [Fact]
    public async Task A_paste_under_another_question_is_refused_and_said()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellTabItem tab = await OpenAsync(thread);
        _ = Ui(() => Dialogs.ShowAsync(ShellDialogs.StillRunning("sudo")));

        Ui(() => thread.Terminal.Shells.AskPaste(tab.Id, new ShellPasteAsks("p1", "ls\n"), droppedTyping: false, _ => throw new InvalidOperationException("Pasted.")));

        thread.Terminal.Shells.Notice.ShouldBe(ShellSentences.PasteOverQuestion);
    }

    [Fact]
    public async Task A_refused_paste_says_why_and_that_typing_was_dropped()
    {
        ThreadViewModel thread = await ShownAsync();
        List<string> said = [];
        foreach ((ShellPasteRefusal? reason, bool dropped) in new (ShellPasteRefusal?, bool)[] { (null, false), (null, true), (ShellPasteRefusal.Empty, false), (ShellPasteRefusal.Empty, true), (ShellPasteRefusal.TooMuchWaiting, true) })
        {
            Ui(() => thread.Terminal.Shells.PasteRefused(default, reason, dropped));
            said.Add(thread.Terminal.Shells.Notice);
        }

        said.ShouldBe(
        [
            ShellSentences.ClipboardSilent, $"{ShellSentences.ClipboardSilent} {ShellSentences.TypingDropped}", string.Empty, ShellSentences.TypingDropped,
            $"{ShellSentences.Refused(ShellPasteRefusal.TooMuchWaiting)} {ShellSentences.TypingDropped}",
        ]);
    }

    // ---- AC-21 ----

    [Fact]
    public async Task The_changes_panel_says_once_that_the_users_changes_show_there_too()
    {
        ThreadViewModel thread = await ShownAsync();
        await OpenAsync(thread);
        await _harness.Ui.Until(() => thread.Terminal.Shells.EverOpened);
        List<bool> says = [];

        for (int time = 0; time < 2; time++)
        {
            Ui(() => _harness.Keyboard.Press(ThreadViewModel.ChangesChord));
            says.Add(Ui(() => thread.Changes.SaysShellChanges));
            Ui(() => _harness.Keyboard.Press(ThreadViewModel.ChangesChord));
            says.Add(Ui(() => thread.Changes.SaysShellChanges));
        }

        says.ShouldBe([true, false, false, false]);
    }

    // ---- The menu ----

    [Fact]
    public async Task The_menu_has_the_same_items_always_and_dims_what_has_nothing_to_act_on()
    {
        ThreadViewModel thread = await ShownAsync();
        ShellsViewModel shells = thread.Terminal.Shells;
        List<string> done = [];
        shells.MenuCloses += byEscape => done.Add(byEscape ? "closed by Escape" : "closed");

        Ui(() => shells.OpenMenu(null, () => done.Add("paste"), () => done.Add("all"), null));
        Offered().ShouldBe([("Copy", false, "Primary, Shift C"), ("Paste", true, "Primary, Shift V"), ("Select all", true, null), ("Send selection to thread", false, null)]);
        shells.Menu.Select(item => item.StartsGroup).ShouldBe([false, false, false, true]);
        _harness.Keyboard.Press(Escape).ShouldBeTrue();
        shells.IsMenuOpen.ShouldBeFalse();
        Ui(() => shells.OpenMenu(() => done.Add("copy"), null, null, () => done.Add("send")));
        Offered().Select(item => item.IsEnabled).ShouldBe([true, false, false, true]);
        Ui(() => shells.Menu[0].Command.Execute(null));

        shells.IsMenuOpen.ShouldBeFalse();
        done.ShouldBe(["closed by Escape", "copy"]);
        _harness.Keyboard.Press(Escape).ShouldBeFalse();

        IEnumerable<(string Text, bool IsEnabled, string? Keys)> Offered() => shells.Menu.Select(item => (item.Text, item.IsEnabled, item.Keys));
    }

    /// <summary>No name, folder or text of a shell is in what a log would write.</summary>
    [Fact]
    public void Nothing_of_a_shell_is_in_what_a_log_would_write()
    {
        DialogText.Of("s3cret").ToString().ShouldBe(nameof(DialogText));
        ShellDialogs.Paste("Shell 1", new ShellPasteAsks("p1", "s3cret\n"), droppedTyping: false).ToString().ShouldNotContain("s3cret");
        new ShellTabItem(new ShellTab(default, 1, "~/s3cret"), TimeZoneInfo.Utc, _ => { }, _ => { }, new PlacedReturn(_harness.Time, _harness.Keyboard)).ToString()!.ShouldNotContain("s3cret");
    }
}
