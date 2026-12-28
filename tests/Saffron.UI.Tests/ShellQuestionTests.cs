using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0045: the questions about the user's shells beyond one thread's page (closing Saffron's window, deleting a thread), and what every such dialog holds to.</summary>
public sealed class ShellQuestionTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);

    private readonly Harness _harness = new();
    private int _closes;

    public void Dispose() => _harness.Dispose();

    private FakeUserShells Shells => _harness.World.Shells;

    private DialogPresenter Dialogs => _harness.Dialogs;

    private void Ui(Action act) => _harness.Ui.Run(() => { act(); return 0; });

    private QuitQuestion Quit(IDesktopSession? session = null)
    {
        QuitQuestion? quit = null;
        return quit = new QuitQuestion(Shells, session, Dialogs, _harness.Ui, _harness.Time, () =>
        {
            _closes++;

            // The window asks again, and goes.
            quit!.MayClose().ShouldBeTrue();
        });
    }

    private async Task<ShellId> OpenAsync(params string[] programs)
    {
        ShellId shell = ((ShellOpened)await Shells.OpenAsync(new ShellOpenRequest(Id, new ShellSize(80, 24)), CancellationToken.None)).Shell;
        Shells.SetPrograms(shell, programs);
        return shell;
    }

    private async Task<DialogRequest> QuestionAsync(string title)
    {
        await _harness.Ui.Until(() => Dialogs.Current?.Title == title);
        return Dialogs.Current!;
    }

    // ---- AC-5: closing the window ----

    [Theory]
    [InlineData("caf\u00e9 e\u0301 \u26a0\ufe0f \U0001f600", "caf\u00e9 e\u0301 \u26a0\ufe0f \U0001f600")]
    [InlineData("a\u0301\u0302\u0303\u0304\u0305\u0306b", "a\u0301\u0302\u0303\u0304\\u{0305}\\u{0306}b")]
    [InlineData("a\ufe0f\ufe0fb\ufe01\u034f", "a\ufe0f\\u{FE0F}b\\u{FE01}\\u{034F}")]
    [InlineData("\U000e0041\u3164x", "\\u{E0041}\\u{3164}x")]
    [InlineData("a\u2800b\u00a0c\u2003d\u3000e f", "a\\u{2800}b\\u{00A0}c\\u{2003}d\\u{3000}e f")]
    [InlineData("a\u0378b\ufdd0", "a\\u{0378}b\\u{FDD0}")]
    [InlineData("a\tb\nc\u200bd", "a\tb\nc\\u{200B}d")]
    public void A_text_to_be_judged_shows_all_marks_and_what_draws_as_nothing(string text, string seen) => SeenText.Of(text).ShouldBe(seen);

    [Fact]
    public async Task With_nothing_running_in_them_the_shells_are_ended_and_the_window_closes_without_a_question()
    {
        await OpenAsync();
        QuitQuestion quit = Quit();

        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        await quit.Asked;
        await _harness.Ui.Until(() => _closes == 1);

        Dialogs.Current.ShouldBeNull();
        Shells.ClosedAll.ShouldBe(1);
    }

    [Fact]
    public async Task With_a_program_running_closing_asks_once_however_often_it_is_pressed()
    {
        await OpenAsync("vim");
        await OpenAsync("top");
        QuitQuestion quit = Quit();

        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        DialogRequest question = await QuestionAsync(ShellSentences.QuitTitle);
        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();

        (question.IsAskedFor, question.FocusedButton, question.CancelButton).ShouldBe((true, 0, 0));
        question.Body.Single().Text.ShouldContain("vim");
        question.Body.Single().Text.ShouldContain("top");
        Ui(() => Dialogs.Choose(ShellDialogs.Yes));
        await quit.Asked;
        await _harness.Ui.Until(() => _closes == 1);
        Shells.ClosedAll.ShouldBe(1);
        Dialogs.Current.ShouldBeNull();
    }

    [Fact]
    public async Task Cancel_keeps_the_window_and_the_shells_and_the_next_close_asks_again()
    {
        await OpenAsync("vim");
        QuitQuestion quit = Quit();
        _harness.Ui.Run(quit.MayClose);
        await QuestionAsync(ShellSentences.QuitTitle);

        Ui(() => Dialogs.Choose(0));
        await quit.Asked;
        Ui(() => { });
        (_closes, Shells.ClosedAll).ShouldBe((0, 0));

        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        await QuestionAsync(ShellSentences.QuitTitle);
    }

    /// <summary>Infosec 7: what could not be ended is said while there is a window to say it in.</summary>
    [Fact]
    public async Task What_could_not_be_ended_is_said_before_the_window_goes()
    {
        await OpenAsync();
        ShellPrograms left = new(["sudo"], 1);
        Shells.NextStillRunning = left;
        QuitQuestion quit = Quit();

        _harness.Ui.Run(quit.MayClose);
        DialogRequest told = await QuestionAsync(ShellSentences.StillRunningTitle);
        _closes.ShouldBe(0);
        told.Body.Single().Text.ShouldBe(ShellSentences.StillRunning(left));
        Ui(() => Dialogs.Choose(0));

        await _harness.Ui.Until(() => _closes == 1);
    }

    /// <summary>The dialog that was open is answered with its Cancel: the user can always leave.</summary>
    [Fact]
    public async Task A_dialog_that_was_open_gives_way_to_the_question()
    {
        await OpenAsync("vim");
        Task<int> other = _harness.Ui.Run(() => Dialogs.ShowAsync(ShellDialogs.Close("Shell 1", new ShellPrograms(["vim"], 0))));
        QuitQuestion quit = Quit();

        _harness.Ui.Run(quit.MayClose);
        await QuestionAsync(ShellSentences.QuitTitle);

        (await other).ShouldBe(0);
    }

    /// <summary>The code review's Major 2: a logout has the window closed as the user does. It isn't held up, not even by a question that was open.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_logout_asks_nothing(bool isQuestionOpen)
    {
        await OpenAsync("vim");
        Session session = new();
        QuitQuestion quit = Quit(session);
        if (isQuestionOpen)
        {
            _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
            await QuestionAsync(ShellSentences.QuitTitle);
            _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        }

        session.IsEnding = true;
        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        await _harness.Ui.Until(() => _closes == 1);

        (Dialogs.Current is null).ShouldBe(!isQuestionOpen);
        Shells.ClosedAll.ShouldBe(0, "the engine's stop ends them");
        if (isQuestionOpen)
        {
            Ui(() => Dialogs.Choose(0));
            await quit.Asked;
            _harness.Ui.Run(quit.MayClose).ShouldBeTrue();
        }

        _closes.ShouldBe(1);
    }

    private sealed class Session : IDesktopSession
    {
        public volatile bool IsEnding;

        public Task<bool> IsEndingAsync() => Task.FromResult(IsEnding);
    }

    /// <summary>Infosec Q-1: on a busy machine the look can take longer than it may. Nobody's work is ended without a question for that.</summary>
    [Theory]
    [InlineData("fails", false)]
    [InlineData("fails", true)]
    [InlineData("hangs", false)]
    [InlineData("hangs", true)]
    public async Task A_look_that_does_not_answer_is_asked_about(string look, bool quits)
    {
        await OpenAsync("vim");
        QuitQuestion quit = Quit();
        DialogRequest question = await LookInVainAsync(quit, look);

        question.Body.Single().Text.ShouldBe(ShellSentences.QuitUnknownText);
        (question.IsAskedFor, question.FocusedButton, question.CancelButton).ShouldBe((true, 0, 0));
        question.Buttons.Select(button => button.Text).ShouldBe(["Cancel", ShellSentences.QuitAnyway]);

        // Pressed again it does nothing new.
        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        Dialogs.Current.ShouldBe(question);
        (_closes, Shells.ClosedAll).ShouldBe((0, 0));

        Ui(() => Dialogs.Choose(quits ? ShellDialogs.Yes : 0));
        await quit.Asked;
        Ui(() => { });
        (_closes, Shells.ClosedAll).ShouldBe(quits ? (1, 1) : (0, 0));
        if (!quits)
        {
            Shells.LookTakes = null;
            _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
            (await QuestionAsync(ShellSentences.QuitTitle)).Body.Single().Text.ShouldContain("vim");
        }
    }

    [Fact]
    public async Task A_logout_passes_with_that_question_open_too()
    {
        await OpenAsync("vim");
        Session session = new();
        QuitQuestion quit = Quit(session);
        await LookInVainAsync(quit, "hangs");

        session.IsEnding = true;
        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();

        await _harness.Ui.Until(() => _closes == 1);
        Shells.ClosedAll.ShouldBe(0, "the engine's stop ends them");
    }

    /// <summary>Whether the session ends isn't known: then it is the user's close.</summary>
    [Fact]
    public async Task A_session_that_can_not_be_asked_is_not_ending()
    {
        await OpenAsync("vim");
        QuitQuestion quit = Quit(new FailingSession());

        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();

        await QuestionAsync(ShellSentences.QuitTitle);
        _closes.ShouldBe(0);
    }

    private sealed class FailingSession : IDesktopSession
    {
        public Task<bool> IsEndingAsync() => Task.FromException<bool>(new IOException("planted"));
    }

    private async Task<DialogRequest> LookInVainAsync(QuitQuestion quit, string look)
    {
        Shells.LookTakes = look == "hangs" ? new TaskCompletionSource().Task : Task.FromException(new IOException("planted"));
        _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        if (look == "hangs")
        {
            await _harness.Time.ArmedAsync(QuitQuestion.LookPatience);
            _harness.Time.Advance(QuitQuestion.LookPatience);
        }

        return await QuestionAsync(ShellSentences.QuitTitle);
    }

    /// <summary>The code review's Major 3: after End and quit nothing keeps the window open, not even with a look that never came back before.</summary>
    [Theory]
    [InlineData("the look and the end hang")]
    [InlineData("the end fails")]
    [InlineData("the end hangs")]
    public async Task Whatever_does_not_answer_the_window_closes(string what)
    {
        await OpenAsync("vim");
        TaskCompletionSource never = new();
        switch (what)
        {
            case "the look and the end hang":
                Shells.CloseAllTakes = never.Task;
                break;
            case "the end fails":
                Shells.SetPrograms((await Shells.ObserveAsync(Id, TestContext.Current.CancellationToken).FirstAsync(TestContext.Current.CancellationToken)).Shells[0].Id);
                Shells.CloseAllTakes = Task.FromException(new IOException("planted"));
                break;
            default:
                Shells.SetPrograms((await Shells.ObserveAsync(Id, TestContext.Current.CancellationToken).FirstAsync(TestContext.Current.CancellationToken)).Shells[0].Id);
                Shells.CloseAllTakes = never.Task;
                break;
        }

        QuitQuestion quit = Quit();
        if (what == "the look and the end hang")
        {
            await LookInVainAsync(quit, "hangs");
            Ui(() => Dialogs.Choose(ShellDialogs.Yes));
        }
        else
        {
            _harness.Ui.Run(quit.MayClose).ShouldBeFalse();
        }

        if (what != "the end fails")
        {
            await _harness.Time.ArmedAsync(QuitQuestion.SaysAfter);
            _harness.Time.Advance(QuitQuestion.SaysAfter);
            await QuestionAsync(ShellSentences.EndingTitle);
            await _harness.Time.ArmedAsync(QuitQuestion.EndPatience);
            _harness.Time.Advance(QuitQuestion.EndPatience);
        }

        await _harness.Ui.Until(() => _closes == 1);
        await _harness.Ui.Until(() => Dialogs.Current is null);
    }

    /// <summary>The code review's 5: up to ten seconds in which nothing seemed to happen.</summary>
    [Fact]
    public async Task An_end_that_takes_a_while_is_said_until_it_is_over()
    {
        await OpenAsync("vim");
        TaskCompletionSource ends = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Shells.CloseAllTakes = ends.Task;
        QuitQuestion quit = Quit();
        _harness.Ui.Run(quit.MayClose);
        await QuestionAsync(ShellSentences.QuitTitle);
        Ui(() => Dialogs.Choose(ShellDialogs.Yes));
        await _harness.Time.ArmedAsync(QuitQuestion.SaysAfter);
        Dialogs.Current.ShouldBeNull();

        _harness.Time.Advance(QuitQuestion.SaysAfter);
        DialogRequest says = await QuestionAsync(ShellSentences.EndingTitle);
        says.Body.Single().Text.ShouldBe(ShellSentences.EndingText);
        _closes.ShouldBe(0);

        ends.SetResult();
        await quit.Asked;
        await _harness.Ui.Until(() => _closes == 1);
        Dialogs.Current.ShouldBeNull();
    }

    [Fact]
    public void Where_there_are_no_shells_the_window_just_closes()
    {
        Shells.IsSupported = false;

        Quit().MayClose().ShouldBeTrue();
    }

    // ---- AC-5: deleting a thread ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deleting_a_thread_says_what_runs_in_its_shells(bool hasWorktree)
    {
        await OpenAsync("vim");
        await Shells.OpenAsync(new ShellOpenRequest(new ThreadId("another"), new ShellSize(80, 24)), CancellationToken.None);
        AddThread(hasWorktree);

        Task deleting = ThreadDeletion.AskAndDeleteAsync(_harness.Services, Id, "Notes");
        DialogRequest question = await QuestionAsync(PlaceSentences.DeleteTitle);

        question.IsAskedFor.ShouldBeTrue();
        string.Concat(question.Warnings[0].Select(run => run.Text)).ShouldBe(ShellSentences.DeleteText(new ShellsRunning(1, new ShellPrograms(["vim"], 0))));
        Ui(() => Dialogs.Choose(0));
        await deleting;
        _harness.World.Threads.Deletes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_the_delete_what_still_runs_is_said_and_that_the_folder_was_kept_where_it_was(bool hasWorktree)
    {
        AddThread(hasWorktree);
        ShellPrograms left = new(["sudo"], 0);
        _harness.World.Threads.NextDeletion = new DeletionResult(left);

        Task deleting = ThreadDeletion.AskAndDeleteAsync(_harness.Services, Id, "Notes");
        DialogRequest question = await QuestionAsync(PlaceSentences.DeleteTitle);
        question.Warnings.ShouldAllBe(warning => !string.Concat(warning.Select(run => run.Text)).Contains("shell", StringComparison.OrdinalIgnoreCase));
        Ui(() => Dialogs.Choose(question.Buttons.Count - 1));
        await deleting;

        DialogRequest told = await QuestionAsync(ShellSentences.StillRunningTitle);
        told.IsAskedFor.ShouldBeFalse();
        told.Body.Single().Text.ShouldBe(hasWorktree ? ShellSentences.KeptFolder(left) : ShellSentences.StillRunning(left));
    }

    /// <summary>A shell that hung as it started isn't one that Saffron may not end.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_the_delete_a_shell_that_did_not_start_is_said_as_that(bool hasWorktree)
    {
        AddThread(hasWorktree);
        ShellPrograms left = ShellPrograms.None with { HasStarting = true };
        _harness.World.Threads.NextDeletion = new DeletionResult(left);

        Task deleting = ThreadDeletion.AskAndDeleteAsync(_harness.Services, Id, "Notes");
        DialogRequest question = await QuestionAsync(PlaceSentences.DeleteTitle);
        Ui(() => Dialogs.Choose(question.Buttons.Count - 1));
        await deleting;

        (await QuestionAsync(ShellSentences.NotStartedTitle)).Body.Single().Text.ShouldBe(hasWorktree ? ShellSentences.KeptFolder(left) : ShellSentences.StillRunning(left));
    }

    private void AddThread(bool hasWorktree)
    {
        _harness.World.Threads.AddThread(
            new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [], new ComposerState(SendBlock.None, []));
        if (hasWorktree)
        {
            _harness.World.Threads.SetDeletionPrompt(Id, new DeletionPrompt(HasWorktree: true, "saffron/notes", 0, 0, RepositoryReachable: true, "main"));
        }
    }

    // ---- The dialogs ----

    /// <summary>Infosec 1: the Return that asked, still held, answers nothing; a new one gives the default, which is No.</summary>
    [Fact]
    public async Task A_held_key_answers_no_question()
    {
        TestKeyboard keyboard = _harness.Keyboard;
        Task<int> answer = _harness.Ui.Run(() => Dialogs.ShowAsync(ShellDialogs.RunAgain("Shell 1", new RunAgainAsksText("t", "a\nb", RunAgainReasons.SeveralLines, default))));
        keyboard.IsRepeat = true;

        Ui(() =>
        {
            keyboard.Press(Enter).ShouldBeTrue();
            keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.Space)).ShouldBeTrue();
        });
        answer.IsCompleted.ShouldBeFalse();

        keyboard.IsRepeat = false;
        Ui(() => keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.Space)).ShouldBeFalse());
        Ui(() => keyboard.Press(Enter));
        (await answer).ShouldBe(0);
    }

    /// <summary>Infosec 6: the text is drawn as it is, with nothing in it hidden and nothing made of it.</summary>
    [Fact]
    public void A_text_to_read_hides_nothing_and_is_cut_nowhere_inside_a_character()
    {
        DialogText text = DialogText.Of("a\r\n\tb\u202e\u200b\u001b[31m\u00ad\n" + new string('x', 999) + "\U0001f600y");

        text.Rows.Select(row => row.Text).ShouldBe(["a", @"	b\u{202E}\u{200B}\u{001B}[31m\u{00AD}", new string('x', 999), "\U0001f600y"]);
    }

    // What stands in the warning's ink, row by row; and that no colour changed a character.
    private static string[][] Coded(DialogText text) => [.. text.Rows.Select(row => (string[])[.. row.Codes.Select(code => row.Text.Substring(code.Start, code.Length))])];

    /// <summary>Infosec, IS-8: a code is known by its place alone, which goes along with whatever is put in, taken out or cut before it.</summary>
    [Fact]
    public void Only_a_code_that_saffron_put_there_is_in_the_warnings_ink()
    {
        // The command wrote the first itself; the engine gave the others.
        const string drawn = "\\u{0430}\u0430\\u{0430}\r\nx\u00a0\\u{00A0}y";
        DialogText text = DialogText.Of(drawn, [new TextMark(9, 8), new TextMark(21, 8)]);

        text.Rows.Select(row => row.Text).ShouldBe(["\\u{0430}\u0430\\u{0430}", "x\\u{00A0}\\u{00A0}y"]);
        Coded(text).ShouldBe([["\\u{0430}"], ["\\u{00A0}\\u{00A0}"]]);
        text.Rows[0].Codes.ShouldBe([new TextMark(9, 8)]);
    }

    [Fact]
    public void A_code_goes_on_in_the_next_row_and_a_paste_has_those_that_were_put_in_as_it_was_drawn()
    {
        DialogText cut = DialogText.Of(new string('x', 995) + "\u200b" + "y");
        cut.Rows.Select(row => row.Text.Length).ShouldBe([1000, 4]);
        Coded(cut).ShouldBe([["\\u{20"], ["0B}"]]);

        // A paste; the fifth mark on one letter; and what looks like a code and is none.
        DialogText paste = DialogText.Of("rm \\u{200B}\u200b\na\u0301\u0302\u0303\u0304\u0305\n");
        Coded(paste).ShouldBe([["\\u{200B}"], ["\\u{0305}"], []]);
        paste.Rows[0].Codes.ShouldBe([new TextMark(11, 8)]);
    }

    /// <summary>Of the engine's question to the dialog's rows: the places go along, and a code the command wrote itself has none.</summary>
    [Fact]
    public void The_question_of_run_again_has_the_codes_the_engine_gave()
    {
        RunAgainAsksText asks = new("t", "\\u{0430}\u0430\\u{0430}", RunAgainReasons.NotAscii, default) { Codes = [new TextMark(9, 8)] };

        ShellDialogs.RunAgain("Shell 1", asks).Text!.Rows.Single().Codes.ShouldBe([new TextMark(9, 8)]);
    }

    /// <summary>Infosec L-2: a line of a command or of a file is never in a log by its name.</summary>
    [Fact]
    public void A_line_says_nothing_of_its_text() => new FileLine("s3cret", 3) { Codes = [new TextMark(1, 2)] }.ToString().ShouldBe(nameof(FileLine));

    /// <summary>A place that is wrong costs the colour, never a character.</summary>
    [Theory]
    [InlineData(-3, 8)]
    [InlineData(2, 8)]
    [InlineData(1, 80)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(1, 0)]
    [InlineData(1, -4)]
    public void A_place_that_holds_no_code_colours_nothing(int start, int length)
    {
        DialogText text = DialogText.Of("a\\u{0430}\nb", [new TextMark(start, length)]);

        text.Rows.Select(row => row.Text).ShouldBe(["a\\u{0430}", "b"]);
        Coded(text).ShouldBe([[], []]);
    }

    private static readonly RunAgainReasons[] EachReason = [.. Enum.GetValues<RunAgainReasons>().Where(reason => reason != RunAgainReasons.None)];

    /// <summary>DQ-405, IS-7: one reason is a sentence, several are points, in the build's order: what Saffron took out is first.</summary>
    [Fact]
    public void Every_reason_is_said_one_as_a_sentence_and_several_as_points()
    {
        foreach (RunAgainReasons reason in EachReason)
        {
            DialogRequest one = ShellDialogs.RunAgain("Shell 1", new RunAgainAsksText("t", "a!", reason, default));
            string.Concat(one.Body.Select(run => run.Text)).ShouldBe(ShellSentences.Reasons(reason, "a!").ShouldHaveSingleItem());
            (one.Points.Count, one.Closing).ShouldBe((0, ShellSentences.RunAgainText));
        }

        DialogRequest all = ShellDialogs.RunAgain("Shell 1", new RunAgainAsksText("t", "a!", EachReason.Aggregate((some, more) => some | more), default));
        all.Body.ShouldBeEmpty();
        all.Points.ShouldBe([.. EachReason.SelectMany(reason => ShellSentences.Reasons(reason, "a!"))]);
        all.Points[0].ShouldStartWith("Saffron took out characters");
        (all.Closing, all.FocusedButton, all.CancelButton).ShouldBe((ShellSentences.RunAgainText, 0, 0));
        all.ToString().ShouldNotContain("a!");
    }

    /// <summary>IS-7: in the smallest window, with every reason and a text without end, the reasons, the closing sentence and the buttons are in view, and only the text scrolls. They are read in that order.</summary>
    [Fact]
    public void The_reasons_and_the_closing_sentence_stay_in_view_in_the_smallest_window()
    {
        RunAgainReasons reasons = EachReason.Aggregate((some, more) => some | more);
        DialogRequest question = ShellDialogs.RunAgain("Shell 1", new RunAgainAsksText("t", string.Join('\n', Enumerable.Repeat("echo one", 400)), reasons, default));
        DialogHost host = _harness.Ui.Run(() =>
        {
            DialogHost made = new() { Presenter = Dialogs };
            _ = Dialogs.ShowAsync(question);
            LaidOut.Attach(made);
            for (int pass = 0; pass < 3; pass++)
            {
                ((IView)made).Measure(960, 640);
                ((IView)made).Arrange(new Rect(0, 0, 960, 640));
                LaidOut.Attach(made);
            }

            return made;
        });
        View box = Elements(host).OfType<View>().Single(view => DesignId.GetId(view) == DialogHost.BoxId);
        VirtualList text = Elements(box).OfType<VirtualList>().Single();
        string[] words = [.. Elements(box).Except(Elements(text)).OfType<Label>().Select(label => label.Text ?? string.Concat(label.FormattedText.Spans.Select(span => span.Text))).Where(words => words != "\u2022")];

        (box.Frame.Top, box.Frame.Bottom).ShouldSatisfyAllConditions(frame => frame.Top.ShouldBeGreaterThanOrEqualTo(0), frame => frame.Bottom.ShouldBeLessThanOrEqualTo(640));
        words.ShouldBe([question.Title, .. question.Points, ShellSentences.RunAgainText]);
        text.Height.ShouldBeGreaterThanOrEqualTo(Metrics.LinkDialog.AddressLeast);
        text.Extent.ShouldBeGreaterThan(text.Height);
        Dialogs.FocusIndex.ShouldBe(0);
    }

    /// <summary>DQ-408: a spinner turns while the shells are being ended, and before nothing else that is said.</summary>
    [Fact]
    public void A_spinner_turns_before_what_is_under_way()
    {
        SpinnersOf(ShellDialogs.Ending()).ShouldBe(1);
        SpinnersOf(ShellDialogs.Quit(ShellSentences.QuitUnknownText)).ShouldBe(0);

        int SpinnersOf(DialogRequest request) => _harness.Ui.Run(() =>
        {
            DialogPresenter presenter = new(_harness.Keyboard);
            DialogHost host = new() { Presenter = presenter };
            _ = presenter.ShowAsync(request);
            return Elements(host).Count(element => Spinning.GetIsOn(element));
        });
    }

    private static IEnumerable<Element> Elements(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    /// <summary>Each title says which shell it is about.</summary>
    [Fact]
    public void Each_question_names_its_shell()
    {
        string[] titles =
        [
            ShellDialogs.Paste("Shell 7", new ShellPasteAsks("p", "a\n"), droppedTyping: false).Title,
            ShellDialogs.RunAgain("Shell 7", new RunAgainAsksText("t", "a\nb", RunAgainReasons.SeveralLines, default)).Title,
            ShellDialogs.Close("Shell 7", new ShellPrograms(["vim"], 0)).Title,
        ];

        titles.ShouldBe([ShellSentences.PasteTitle("Shell 7"), ShellSentences.RunAgainTitle("Shell 7"), ShellSentences.CloseTitle("Shell 7")]);
        titles.ShouldAllBe(title => title.Contains("Shell 7", StringComparison.Ordinal));
    }

    /// <summary>A question that comes between the first one's going and the turn in which what is told would be shown: that waits for it too.</summary>
    [Fact]
    public async Task What_is_told_waits_for_each_question_in_its_way()
    {
        _ = _harness.Ui.Run(() => Dialogs.ShowAsync(ShellDialogs.Close("Shell 1", new ShellPrograms(["vim"], 0))));
        LaterTurns turns = new();
        Task told = _harness.Ui.Run(() =>
        {
            SynchronizationContext? before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(turns);
            try
            {
                return Dialogs.TellAsync(ShellDialogs.StillRunning("one"));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(before);
            }
        });

        Ui(() => Dialogs.Choose(0));
        DialogRequest second = ShellDialogs.Close("Shell 2", new ShellPrograms(["vim"], 0));
        _ = _harness.Ui.Run(() => Dialogs.ShowAsync(second));
        Ui(turns.Run);
        Dialogs.Current.ShouldBe(second);

        Ui(() => Dialogs.Choose(0));
        Ui(turns.Run);
        Dialogs.Current!.Title.ShouldBe(ShellSentences.StillRunningTitle);
        Ui(() => Dialogs.Choose(0));
        await told;
    }

    /// <summary>What is awaited goes on in a later turn, as on a platform's UI thread.</summary>
    private sealed class LaterTurns : SynchronizationContext
    {
        private readonly Queue<Action> _turns = new();

        public override void Post(SendOrPostCallback d, object? state) => _turns.Enqueue(() => d(state));

        public void Run()
        {
            SynchronizationContext? before = Current;
            SetSynchronizationContext(this);
            try
            {
                while (_turns.TryDequeue(out Action? turn))
                {
                    turn();
                }
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }

    [Fact]
    public async Task What_is_told_waits_for_the_question_that_shows_and_is_not_dropped()
    {
        Task<int> question = _harness.Ui.Run(() => Dialogs.ShowAsync(ShellDialogs.Close("Shell 1", new ShellPrograms(["vim"], 0))));
        Task first = _harness.Ui.Run(() => Dialogs.TellAsync(ShellDialogs.StillRunning("one")));
        Task second = _harness.Ui.Run(() => Dialogs.TellAsync(ShellDialogs.StillRunning("two")));
        Dialogs.Current!.Title.ShouldBe(ShellSentences.CloseTitle("Shell 1"));

        Ui(() => Dialogs.Choose(0));
        (await question).ShouldBe(0);
        List<string> told = [];
        for (int count = 0; count < 2; count++)
        {
            await QuestionAsync(ShellSentences.StillRunningTitle);
            told.Add(Dialogs.Current!.Body.Single().Text);
            Ui(() => Dialogs.Choose(0));
        }

        await Task.WhenAll(first, second);
        told.ShouldBe(["one", "two"], ignoreOrder: true);
    }
}
