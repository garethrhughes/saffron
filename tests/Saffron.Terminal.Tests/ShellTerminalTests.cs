using System.Globalization;
using Saffron.Contracts.Shells;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>AC-7, AC-7a, AC-14 and AC-15: the shell's one queue, against a process of the test's own.</summary>
public sealed class ShellTerminalTests
{
    private const string E = "\u001b";
    private static readonly FolderId Here = new(1, 2);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_is_printed_is_shown_and_what_is_typed_is_written_in_order()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);

        process.Print("$ ");
        await shell.ScreenUntil("$", Token);
        shell.Terminal.SendKey(ShellKey.Of("l"));
        shell.Terminal.SendText("s \u6f22");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));

        (await process.WrittenUntil("\r")).ShouldBe("ls \u6f22\r");
    }

    /// <summary>Ctrl+C is behind at most one piece of output, however much has been printed (AC-7).</summary>
    [Fact]
    public async Task A_key_goes_before_the_rest_of_a_flood()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        string piece = string.Concat(Enumerable.Repeat("flood\r\n", 1000));
        int left = -1;
        using ManualResetEventSlim begun = new();
        using ManualResetEventSlim typed = new();
        process.Reading = () =>
        {
            if (process.Unread == 150)
            {
                begun.Set();
                typed.Wait(Token);
            }
        };
        for (int index = 0; index < 200; index++)
        {
            process.Print(piece);
        }

        begun.Wait(Token);
        Task<string> interrupted = process.WrittenUntil("\u0003").ContinueWith(
            written =>
            {
                left = process.Unread;
                return written.Result;
            },
            Token, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        process.Reading = null;
        typed.Set();
        await interrupted;

        left.ShouldBeGreaterThan(0, "the flood was still there when the key was written");
    }

    /// <summary>AC-7a: a program that asks for answers and never reads. The answers are dropped past their cap, reading goes on, and the user's key is still there when there is room.</summary>
    [Fact]
    public async Task A_program_that_asks_and_never_reads_grows_nothing_and_holds_no_key_back()
    {
        ScriptedProcess process = new();
        process.MakeRoom(0);
        await using TerminalHarness shell = new(process);
        string questions = string.Concat(Enumerable.Repeat($"{E}[c", 4_000));
        for (int index = 0; index < 50; index++)
        {
            process.Print(questions);
        }

        process.Print("still read");
        await shell.ScreenUntil("still read", Token);
        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        await shell.Settled(Token);
        process.MakeRoom(int.MaxValue);

        string written = await process.WrittenUntil(text => text.Contains('\u0003', StringComparison.Ordinal));
        written.Length.ShouldBeLessThanOrEqualTo(OutQueue.MostAnswerBytes + 1);
        written.ShouldEndWith("\u0003");
    }

    [Fact]
    public async Task No_key_is_dropped_however_many_wait()
    {
        ScriptedProcess process = new();
        process.MakeRoom(0);
        await using TerminalHarness shell = new(process);
        for (int index = 0; index < 100_000; index++)
        {
            shell.Terminal.SendKey(ShellKey.Of(((char)('a' + (index % 26))).ToString()));
        }

        await shell.Settled(Token);
        process.MakeRoom(int.MaxValue);

        string written = await process.WrittenUntil(text => text.Length >= 100_000);
        written.Length.ShouldBe(100_000);
        written.Index().ShouldAllBe(key => key.Item == 'a' + (key.Index % 26));
    }

    /// <summary>A piece is written whole: an answer never comes inside a paste's marks.</summary>
    [Fact]
    public async Task An_answer_is_never_inside_a_paste()
    {
        ScriptedProcess process = new();
        process.MakeRoom(10);
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004hready");
        await shell.ScreenUntil("ready", Token);

        (await shell.Terminal.PasteAsync(new string('x', 100), Token)).ShouldBeOfType<ShellPasted>();
        await process.WrittenUntil(text => text.Length == 10);
        process.Print($"{E}[6nasked");
        await shell.ScreenUntil("asked", Token);
        process.MakeRoom(int.MaxValue);

        (await process.WrittenUntil("R")).ShouldBe($"{E}[200~{new string('x', 100)}{E}[201~{E}[1;6R");
    }

    [Fact]
    public async Task Sizes_and_focus_beside_each_other_are_one()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?1004hready");
        await shell.ScreenUntil("ready", Token);
        using ManualResetEventSlim held = new();
        using ManualResetEventSlim isHeld = new();
        process.Reading = () =>
        {
            isHeld.Set();
            held.Wait(Token);
        };
        process.Print("x");
        isHeld.Wait(Token);

        for (int width = 81; width <= 120; width++)
        {
            shell.Terminal.Resize(new ShellSize(width, 24));
        }

        shell.Terminal.SetFocus(true);
        shell.Terminal.SetFocus(false);
        shell.Terminal.SetFocus(true);
        process.Reading = null;
        held.Set();

        (await process.WrittenUntil("I")).ShouldBe($"{E}[I");
        process.Sizes.ShouldBe([new ShellSize(120, 24)]);
        shell.Terminal.Columns.ShouldBe(120);
    }

    [Fact]
    public async Task A_paste_goes_in_its_marks_with_nothing_that_could_end_them()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004hready");
        await shell.ScreenUntil("ready", Token);

        (await shell.Terminal.PasteAsync("ls\n\u001b[201~\rrm\u009b201~\u0003\u000f\tx\n", Token)).ShouldBeOfType<ShellPasted>();

        (await process.WrittenUntil("~")).ShouldBe($"{E}[200~ls\r[201~\rrm201~\tx\r{E}[201~");
    }

    [Theory]
    [InlineData("ls\n", "ls\n")]
    [InlineData("\u0003rm x\r\n", "rm x\n")]
    [InlineData("a\rb", "a\nb")]
    public async Task Without_marks_a_line_end_is_asked_about_first(string pasted, string shown)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);

        ShellPasteAsks asks = (await shell.Terminal.PasteAsync(pasted, Token)).ShouldBeOfType<ShellPasteAsks>();
        asks.Text.ShouldBe(shown);
        process.Written.ShouldBeEmpty();

        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBeOfType<ShellPasted>();
        (await process.WrittenUntil(text => text.Length == shown.Length)).ShouldBe(shown.Replace('\n', '\r'));
        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged), "a question is good once");
    }

    [Fact]
    public async Task Without_marks_one_line_is_not_asked_about()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);

        (await shell.Terminal.PasteAsync("ls\u000f\u0004\u001a -l", Token)).ShouldBeOfType<ShellPasted>();

        (await process.WrittenUntil("-l")).ShouldBe("ls -l");
    }

    [Fact]
    public async Task A_yes_is_for_the_program_that_was_there()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("ls\n", Token)).ShouldBeOfType<ShellPasteAsks>();

        process.ForegroundGroup = 200;

        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));
        process.Written.ShouldBeEmpty();
    }

    /// <summary>Nobody's group is no program's: two looks that found none are not the same one.</summary>
    [Fact]
    public async Task A_yes_with_no_program_there_is_for_none()
    {
        ScriptedProcess process = new() { ForegroundGroup = 0 };
        await using TerminalHarness shell = new(process);
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("a\nb", Token)).ShouldBeOfType<ShellPasteAsks>();

        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));

        process.Written.ShouldBeEmpty();
    }

    /// <summary>Infosec A-1: a question can be answered only for its own shell, whichever others have asked.</summary>
    [Fact]
    public async Task A_yes_in_another_shell_sends_nothing_in_either()
    {
        ScriptedProcess first = new();
        ScriptedProcess second = new();
        await using TerminalHarness one = new(first);
        await using TerminalHarness two = new(second);
        ShellPasteAsks shown = (await one.Terminal.PasteAsync("shown\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        ShellPasteAsks other = (await two.Terminal.PasteAsync("other\n", Token)).ShouldBeOfType<ShellPasteAsks>();

        other.Id.ShouldNotBe(shown.Id);
        (await two.Terminal.ConfirmPasteAsync(shown.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));
        (first.Written, second.Written).ShouldBe((string.Empty, string.Empty));

        (await two.Terminal.ConfirmPasteAsync(other.Id, Token)).ShouldBeOfType<ShellPasted>();
        (await second.WrittenUntil("\r")).ShouldBe("other\r");
    }

    [Fact]
    public async Task A_yes_is_for_the_newest_question_alone()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        ShellPasteAsks old = (await shell.Terminal.PasteAsync("old\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        await shell.Terminal.PasteAsync("new\n", Token);

        (await shell.Terminal.ConfirmPasteAsync(old.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));
        process.Written.ShouldBeEmpty();
    }

    /// <summary>A-1: a program that has asked for marks since the question gets them.</summary>
    [Fact]
    public async Task At_the_yes_the_marks_are_looked_at_again()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("ls\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        process.Print($"{E}[?2004hready");
        await shell.ScreenUntil("ready", Token);

        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBeOfType<ShellPasted>();

        (await process.WrittenUntil("~")).ShouldBe($"{E}[200~ls\r{E}[201~");
    }

    /// <summary>A-2: Ctrl+C takes a question back, and a paste that waits is before the Ctrl+C or nowhere.</summary>
    [Fact]
    public async Task Nothing_of_a_paste_is_written_after_an_interrupt()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("ls\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        shell.Terminal.SendKey(ShellKey.Of("C", ShellModifiers.Control));
        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));

        process.MakeRoom(3);
        (await shell.Terminal.PasteAsync("waiting", Token)).ShouldBeOfType<ShellPasted>();
        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        await shell.Settled(Token);
        process.MakeRoom(int.MaxValue);

        (await process.WrittenUntil("g\u0003")).ShouldBe("\u0003waiting\u0003");
    }

    /// <summary>A-3: marks belong to the program that asked for them. One that was killed leaves them on, and the next one would take each line end as Return.</summary>
    [Fact]
    public async Task Marks_a_program_left_on_are_not_the_next_ones()
    {
        ScriptedProcess process = new() { ForegroundGroup = 200 };
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004hready");
        await shell.ScreenUntil("ready", Token);

        process.ForegroundGroup = 300;
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("ls\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBeOfType<ShellPasted>();
        (await process.WrittenUntil("\r")).ShouldBe("ls\r");

        process.Print($"{E}[?2004h again");
        await shell.ScreenUntil("again", Token);
        (await shell.Terminal.PasteAsync("ls\n", Token)).ShouldBeOfType<ShellPasted>();
    }

    /// <summary>The rest of a paste that waited goes to no other program: the marks it began with, or the yes, were for the one that was there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_waits_of_a_paste_is_dropped_when_its_program_has_gone(bool marks)
    {
        ScriptedProcess process = new() { ForegroundGroup = 200, Prompt = new ShellPromptFacts(false, true, false, false, Here) };
        await using TerminalHarness shell = new(process);
        process.Print((marks ? $"{E}[?2004h" : string.Empty) + "ready");
        await shell.ScreenUntil("ready", Token);
        process.MakeRoom(marks ? 8 : 2);
        if (await shell.Terminal.PasteAsync("a\nrm x\n", Token) is ShellPasteAsks asks)
        {
            (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBeOfType<ShellPasted>();
        }

        await shell.Settled(Token);
        process.ForegroundGroup = 100;
        shell.Terminal.SendText("k");
        process.MakeRoom(int.MaxValue);

        (await process.WrittenUntil("k")).ShouldBe(marks ? $"{E}[200~a\rk" : "a\rk");
        (await shell.Terminal.PasteAsync(new string('x', ShellLimits.MostPasteCharacters), Token)).ShouldBeOfType<ShellPasted>();
    }

    /// <summary>Lines pasted at a shell's prompt after a yes are its to run one by one: each command they start is another program.</summary>
    [Fact]
    public async Task Lines_agreed_to_at_the_shells_own_prompt_all_go_to_it()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.MakeRoom(2);
        ShellPasteAsks asks = (await shell.Terminal.PasteAsync("a\nb\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        await shell.Terminal.ConfirmPasteAsync(asks.Id, Token);
        await shell.Settled(Token);
        process.ForegroundGroup = 200;
        process.MakeRoom(int.MaxValue);

        (await process.WrittenUntil("b\r")).ShouldBe("a\rb\r");
    }

    [Fact]
    public async Task Pastes_have_limits_and_say_which()
    {
        ScriptedProcess process = new();
        process.MakeRoom(0);
        await using TerminalHarness shell = new(process);
        string most = new('x', ShellLimits.MostPasteCharacters);

        (await shell.Terminal.PasteAsync("\u001b\u0003", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Empty));
        (await shell.Terminal.PasteAsync(most + "x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.TooLong));
        for (int index = 0; index < 4; index++)
        {
            (await shell.Terminal.PasteAsync(most, Token)).ShouldBeOfType<ShellPasted>();
        }

        (await shell.Terminal.PasteAsync("x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.TooMuchWaiting));
        shell.Terminal.SendKey(ShellKey.Of("k"));
        process.MakeRoom(int.MaxValue);
        (await process.WrittenUntil(text => text.Length == (4 * most.Length) + 1)).ShouldEndWith("xk");
        (await shell.Terminal.PasteAsync("x", Token)).ShouldBeOfType<ShellPasted>();
    }

    [Fact]
    public async Task A_shell_that_ended_says_how_and_can_still_be_read()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print("last words");
        process.Finish(new ShellExit(ShellEndKind.Exited, 3));
        await shell.Ended;

        shell.Terminal.HowEnded.ShouldBe(new ShellExit(ShellEndKind.Exited, 3));
        ShellFrame frame = await shell.ScreenUntil("last words", Token);
        shell.Terminal.BeginSelection(frame.PointAt(6, 0), ShellSelectionUnit.Word);
        ShellSelection selection = (await shell.FrameUntil(now => now.Selection is not null, Token)).Selection!;
        (await shell.Terminal.ReadSelectionAsync(selection.Id, ShellTextFor.Clipboard, Token)).ShouldBe(new ShellSelectionText("words"));
        shell.Terminal.SendKey(ShellKey.Of("x"));
        (await shell.Terminal.PasteAsync("x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        process.Written.ShouldBeEmpty();
    }

    /// <summary>AC-7a: whatever goes wrong inside ends this shell, and what was last shown stays.</summary>
    [Fact]
    public async Task An_error_inside_ends_the_shell_and_nothing_else()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print("fine");
        await shell.ScreenUntil("fine", Token);

        process.Reading = () => throw new InvalidOperationException("the engine broke");
        process.Print("x");
        await shell.Ended;

        shell.Terminal.HowEnded.ShouldBe(new ShellExit(ShellEndKind.TerminalFailed, null));
        await shell.ScreenUntil("fine", Token);
        (await shell.Terminal.PasteAsync("x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        (await shell.Terminal.PlaceAsync(new ShellPlacing("ls", Here, null), Token)).Outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>E-3: whoever asked is answered, whatever broke while the answer was made.</summary>
    [Theory]
    [InlineData("a paste")]
    [InlineData("a command")]
    [InlineData("a command as it is written")]
    public async Task What_was_asked_is_answered_when_it_breaks_meanwhile(string which)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = which == "a paste" ? new(process) : await AtPrompt(process);
        process.Asked = which == "a command as it is written" ? null : () => throw new InvalidOperationException("the engine broke");
        process.Writing = () => throw new InvalidOperationException("the engine broke");

        if (which == "a paste")
        {
            (await shell.Terminal.PasteAsync("x", Token).WaitAsync(Patience.Limit, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        }
        else
        {
            (await shell.Terminal.PlaceAsync(new ShellPlacing("ls", Here, TimeSpan.FromSeconds(10)), Token).WaitAsync(Patience.Limit, Token)).Outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        }

        await shell.Ended;
        shell.Terminal.HowEnded.ShouldBe(new ShellExit(ShellEndKind.TerminalFailed, null));
    }

    /// <summary>All that waits is read at its end, not one piece of it.</summary>
    [Fact]
    public async Task Its_last_words_are_all_shown()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        using ManualResetEventSlim held = new();
        using ManualResetEventSlim isHeld = new();
        process.Reading = () =>
        {
            isHeld.Set();
            held.Wait(Token);
        };
        process.Wake();
        isHeld.Wait(Token);
        for (int piece = 0; piece < 5; piece++)
        {
            process.Print($"piece {piece}\r\n");
        }

        process.Finish(new ShellExit(ShellEndKind.Exited, 0));
        process.Reading = null;
        held.Set();
        await shell.Ended;

        await shell.ScreenUntil("piece 4", Token);
    }

    /// <summary>E-4: a terminal whose own thread never comes back doesn't hold its tab's close, a delete or a quit. Who closes it is told that it did not end.</summary>
    [Fact]
    public async Task A_close_does_not_wait_for_ever()
    {
        ManualTimeProvider time = new();
        ScriptedProcess process = new();
        TerminalHarness shell = new(process, time);
        using ManualResetEventSlim held = new();
        using ManualResetEventSlim isHeld = new();
        process.Reading = () =>
        {
            isHeld.Set();
            held.Wait(Token);
        };
        process.Wake();
        isHeld.Wait(Token);

        Task closing = shell.DisposeAsync().AsTask();
        time.Advance(ShellTerminal.LongestClose);
        // The limit here is a hang guard only, and has an exception of the same kind: so the close itself is looked at.
        await Task.WhenAny(closing, Task.Delay(Patience.Limit, Token));
        closing.IsFaulted.ShouldBeTrue("the close gave up by itself");
        closing.Exception!.InnerException.ShouldBeOfType<TimeoutException>();

        process.Reading = null;
        held.Set();
        await shell.DisposeAsync();
        process.IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task Closing_ends_every_observer_and_lets_the_process_go()
    {
        ScriptedProcess process = new();
        TerminalHarness shell = new(process);
        List<ShellFrame> frames = [];
        TaskCompletionSource first = new();
        Task observing = Task.Run(
            async () =>
            {
                await foreach (ShellFrame frame in shell.Terminal.ObserveAsync(Token))
                {
                    frames.Add(frame);
                    first.TrySetResult();
                }
            },
            Token);
        await first.Task;

        await shell.DisposeAsync();
        await observing;

        process.IsDisposed.ShouldBeTrue();
        (await shell.Terminal.PasteAsync("x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        shell.Terminal.SendKey(ShellKey.Of("x"));
        await foreach (ShellFrame _ in shell.Terminal.ObserveAsync(Token))
        {
            Assert.Fail("a closed shell has no frames");
        }
    }

    /// <summary>A screen that a program draws in one go is shown whole, or after a moment if the program never says it is done.</summary>
    [Fact]
    public async Task A_screen_being_drawn_is_shown_when_it_is_done()
    {
        ManualTimeProvider time = new();
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process, time);
        await shell.FrameUntil(_ => true, Token);

        process.Print($"{E}[?2026hhalf");
        Task<ShellFrame> next = shell.ScreenUntil("half", Token);
        process.Print($" whole{E}[?2026l");
        TerminalHarness.Text(await next).ShouldStartWith("half whole");

        process.Print($"{E}[?2026h\r\nnever done");
        next = shell.ScreenUntil("never done", Token);
        await shell.Settled(Token);
        time.Advance(TimeSpan.FromMilliseconds(151));
        await next;
    }

    /// <summary>A program that was killed leaves its "drawing now" on. What it drew is shown, and then the terminal rests until something happens, though someone waits for the next frame.</summary>
    [Fact]
    public async Task A_drawing_that_is_never_done_takes_no_time()
    {
        ManualTimeProvider time = new();
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process, time);
        process.Print($"{E}[?2026hnever done");
        await using IAsyncEnumerator<ShellFrame> frames = shell.Terminal.ObserveAsync(Token).GetAsyncEnumerator(Token);
        Task<bool> first = frames.MoveNextAsync().AsTask();
        await shell.Settled(Token);
        time.Advance(TimeSpan.FromMilliseconds(151));
        await first;
        process.TellsOfRest = true;
        Task<bool> next = frames.MoveNextAsync().AsTask();

        await process.Rests;

        next.IsCompleted.ShouldBeFalse();
        process.Print(" more");
        (await next).ShouldBeTrue();
        TerminalHarness.Text(frames.Current).ShouldStartWith("never done more");
    }

    // ---- The keys that scroll (feature 0047, round C; DQ-399, infosec IS-1 and IS-2) ----

    /// <summary>On the ordinary screen they are Saffron's: the view moves, and the program hears nothing.</summary>
    [Fact]
    public async Task Shift_with_a_paging_key_scrolls_and_tells_the_program_nothing()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print(string.Concat(Enumerable.Range(0, 200).Select(line => $"{line}\r\n")) + "end");
        ShellFrame end = await shell.ScreenUntil("end", Token);
        List<long> tops = [];

        foreach (ShellKeyName key in (ShellKeyName[])[ShellKeyName.PageUp, ShellKeyName.PageUp, ShellKeyName.PageDown, ShellKeyName.Home, ShellKeyName.PageUp, ShellKeyName.PageDown, ShellKeyName.End, ShellKeyName.PageDown])
        {
            shell.Terminal.SendKey(ShellKey.Of(key, ShellModifiers.Shift));
            await shell.Settled(Token);
            tops.Add((await shell.FrameUntil(_ => true, Token)).TopLine - end.TopLine);
        }

        // A page leaves one line of the last in view.
        long first = end.FirstLine - end.TopLine;
        tops.ShouldBe([-23, -46, -23, first, first, first + 23, 0, 0]);
        process.Written.ShouldBeEmpty();
    }

    /// <summary>Only exactly Shift: with another key held too it is the program's, and the view goes to the end as for any key.</summary>
    [Theory]
    [InlineData(ShellKeyName.PageUp, ShellModifiers.None, "[5~")]
    [InlineData(ShellKeyName.PageUp, ShellModifiers.Shift | ShellModifiers.Control, "[5;6~")]
    [InlineData(ShellKeyName.Home, ShellModifiers.Shift | ShellModifiers.Alt, "[1;4H")]
    [InlineData(ShellKeyName.End, ShellModifiers.Control, "[1;5F")]
    [InlineData(ShellKeyName.Up, ShellModifiers.Shift, "[1;2A")]
    public async Task Any_other_key_is_still_the_programs(ShellKeyName name, ShellModifiers modifiers, string bytes)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print(string.Concat(Enumerable.Range(0, 200).Select(line => $"{line}\r\n")) + "end");
        await shell.ScreenUntil("end", Token);
        shell.Terminal.ScrollBy(-50);

        shell.Terminal.SendKey(ShellKey.Of(name, modifiers));
        await shell.Settled(Token);

        process.Written.ShouldBe(E + bytes);
        (await shell.FrameUntil(_ => true, Token)).IsAtEnd.ShouldBeTrue();
    }

    /// <summary>The screen the key finds in its turn decides, never the frame the user last saw: the program took the whole screen, or left it, meanwhile.</summary>
    [Theory]
    [InlineData(ShellKeyName.PageUp, "[5;2~")]
    [InlineData(ShellKeyName.PageDown, "[6;2~")]
    [InlineData(ShellKeyName.Home, "[1;2H")]
    [InlineData(ShellKeyName.End, "[1;2F")]
    public async Task The_screen_at_that_moment_says_whose_the_key_is(ShellKeyName name, string bytes)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print("$ ");
        ShellFrame drawn = await shell.ScreenUntil("$", Token);
        process.Print($"{E}[?1049hfull");
        await shell.ScreenUntil("full", Token);
        drawn.IsAlternate.ShouldBeFalse();

        shell.Terminal.SendKey(ShellKey.Of(name, ShellModifiers.Shift));
        await shell.Settled(Token);
        process.Written.ShouldBe(E + bytes);

        process.Print($"{E}[?1049lback");
        await shell.ScreenUntil("back", Token);
        shell.Terminal.SendKey(ShellKey.Of(name, ShellModifiers.Shift));
        await shell.Settled(Token);
        process.Written.ShouldBe(E + bytes, "the ordinary screen again: the key scrolls, though there is nothing to scroll");
    }

    /// <summary>To scroll isn't to type: the prompt is as empty as it was, so a command may still be put on it.</summary>
    [Fact]
    public async Task A_prompt_that_was_scrolled_is_still_empty()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);

        foreach (ShellKeyName key in (ShellKeyName[])[ShellKeyName.PageUp, ShellKeyName.Home, ShellKeyName.PageDown, ShellKeyName.End])
        {
            shell.Terminal.SendKey(ShellKey.Of(key, ShellModifiers.Shift));
        }

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
        process.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cut_scrollback_is_said()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print(string.Concat(Enumerable.Range(0, 200).Select(line => $"{line}\r\n")) + "end");
        await shell.ScreenUntil("end", Token);
        shell.Terminal.IsScrollbackCut.ShouldBeFalse();

        shell.Terminal.LimitScrollback(50);
        await shell.FrameUntil(frame => frame.EndLine - frame.FirstLine == 74, Token);
        await shell.Settled(Token);

        shell.Terminal.IsScrollbackCut.ShouldBeTrue();
        shell.Changes.ShouldBe(1);
    }

    [Fact]
    public async Task Lines_for_a_message_name_what_is_hidden()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print("a\ue0b0 \U0001f469\u200d\U0001f4bb");
        await shell.ScreenUntil("a", Token);
        shell.Terminal.SelectAll();
        long id = (await shell.FrameUntil(frame => frame.Selection is not null, Token)).Selection!.Id;

        (await shell.Terminal.ReadSelectionAsync(id, ShellTextFor.Message, Token))!.Text.ShouldBe("a\\u{E0B0} \U0001f469\\u{200D}\U0001f4bb");
        (await shell.Terminal.ReadSelectionAsync(id, ShellTextFor.Clipboard, Token))!.Text.ShouldBe("a\ue0b0 \U0001f469\u200d\U0001f4bb");
    }

    [Fact]
    public async Task What_is_said_aloud_is_the_screen_at_a_bounded_rate()
    {
        ManualTimeProvider time = new();
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process, time);
        process.Print("$ ");
        await shell.ScreenUntil("$", Token);
        await using IAsyncEnumerator<ShellSpoken> spoken = shell.Terminal.ObserveSpokenAsync(Token).GetAsyncEnumerator(Token);
        (await spoken.MoveNextAsync()).ShouldBeTrue();
        (spoken.Current.Text.TrimEnd('\n'), spoken.Current.Caret).ShouldBe(("$ ", 2));

        Task<bool> next = spoken.MoveNextAsync().AsTask();
        process.Print("ls\r\nfile\r\n$ ");
        await shell.ScreenUntil("file", Token);
        next.IsCompleted.ShouldBeFalse("not before its time");
        time.Advance(ShellSpoken.LeastInterval);
        (await next).ShouldBeTrue();
        (spoken.Current.Text.TrimEnd('\n'), spoken.Current.Caret).ShouldBe(("$ ls\nfile\n$ ", 12));
    }

    [Fact]
    public async Task A_command_is_put_on_an_empty_prompt_in_marks_and_never_sent()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);

        ShellPlaced placed = await shell.Terminal.PlaceAsync(new ShellPlacing("echo a\ntouch ran", Here, null), Token);

        placed.ShouldBe(new ShellPlaced(ShellPlaceOutcome.Passed, 78));
        process.Written.ShouldBe($"{E}[200~echo a\rtouch ran{E}[201~");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "the line isn't empty any more");
    }

    [Fact]
    public async Task Only_a_test_writes_nothing()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);

        process.Written.ShouldBeEmpty();
    }

    /// <summary>Each of AC-15's conditions by itself: with any one of them not so, nothing is written.</summary>
    [Theory]
    [InlineData("a", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("b", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("c, the line editor", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("c, the marks", ShellPlaceOutcome.NoBracketedPaste)]
    [InlineData("d, unread", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("d, typed", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("d, pasted", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("d, entered", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("d, interrupted", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("e", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("e, unknown", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a full screen", ShellPlaceOutcome.NotAtPrompt)]
    public async Task With_one_condition_not_so_nothing_is_written(string which, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        ShellPromptFacts all = process.Prompt;
        process.Prompt = which switch
        {
            "a" => all with { ShellHasTerminal = false },
            "b" => all with { IsStartedProgram = false },
            "c, the line editor" => all with { IsLineEditor = false },
            "d, unread" => all with { HasUnreadInput = true },
            "e" => all with { Folder = new FolderId(1, 3) },
            "e, unknown" => all with { Folder = null },
            _ => all,
        };
        switch (which)
        {
            case "c, the marks":
                process.Print($"{E}[?2004l");
                break;
            case "a full screen":
                process.Print($"{E}[?1049h");
                break;
            case "d, typed":
                shell.Terminal.SendKey(ShellKey.Of("x"));
                break;
            case "d, pasted":
                await shell.Terminal.PasteAsync("x", Token);
                break;
            case "d, entered":
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
                break;
            case "d, interrupted":
                shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
                break;
        }

        await shell.Settled(Token);
        string before = process.Written;

        (await shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, null), Token)).Outcome.ShouldBe(outcome);

        process.Written.ShouldBe(before);
    }

    /// <summary>(d): a Return is over when the shell has left its prompt and come back to it, and no sooner, though all else looks right.</summary>
    [Theory]
    [InlineData(ShellKeyName.Enter)]
    [InlineData(ShellKeyName.Character)]
    public async Task After_a_return_or_an_interrupt_the_prompt_has_to_come_back(ShellKeyName key)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "before");
        shell.Terminal.SendKey(ShellKey.Of("x"));
        shell.Terminal.SendKey(key == ShellKeyName.Enter ? ShellKey.Of(key) : ShellKey.Of("c", ShellModifiers.Control));
        await shell.Settled(Token);

        process.Print($"words\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("words\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "the prompt was never left");

        process.Print($"{E}[?2004l\r\n");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        process.Print($"back\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("back\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>What bash 5.3 prints for a Ctrl+C at its prompt: the marks twice, then a new prompt. The line after it is followed as any other.</summary>
    [Fact]
    public async Task After_an_interrupt_that_brings_bashs_prompt_the_line_is_empty()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await InterruptsHalfALine(process, shell);

        process.Print($"^C{E}[?2004l\r{E}[?2004h");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "its prompt is still to come");
        process.Print($"{E}[?2004l\r\r\n{E}[?2004h$ ");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);

        await RunsALine(process, shell, "next");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// The other thing bash 5.3 does then, when it is busy: the marks are on and no prompt comes until the next key, or a new size, draws the old line again. Nothing says that the text is still there but
    /// the screen, also with the cursor before it. The line that ends it isn't followed, the next one is.
    /// </summary>
    [Theory]
    [InlineData("a key", "$ halfx")]
    [InlineData("a key in the old text", "$ xhalf\b\b\b\b")]
    [InlineData("a new size", "$ half")]
    [InlineData("a new size, the cursor at the start", "$ half\b\b\b\b")]
    public async Task After_an_interrupt_that_brings_no_prompt_the_old_text_is_still_on_bashs_line(string next, string drawn)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await InterruptsHalfALine(process, shell);

        process.Print($"^C{E}[?2004l\r{E}[?2004h");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        if (next.StartsWith("a key", StringComparison.Ordinal))
        {
            shell.Terminal.SendText("x");
        }
        else
        {
            shell.Terminal.Resize(new ShellSize(70, 24));
        }

        await shell.Settled(Token);
        process.Print($"\r{E}[K{drawn}");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004l\r\nnot found\r\n{E}[?2004h$ ");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "nobody has said what that Return ran");

        await RunsALine(process, shell, "next");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// fish 3 turns the marks off by a function it runs before a command, and it leaves that out for an empty line, and for the next line after a Ctrl+C that came while it was busy: then only the
    /// marks of the next prompt say that the Return was taken. CI met the second one (run 52020190996), and a user has either.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fish_may_come_back_to_its_prompt_without_having_left_it(bool isInterrupted)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        if (isInterrupted)
        {
            shell.Terminal.SendText("half");
            shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
            shell.Terminal.SendText("true");
        }

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "the Return isn't taken yet");

        process.Print($"\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// Review of 5842a362: with more than one line end on its way, no mark says which of them was taken, so the prompt may still have a command to come. Each with the marks the shell gave for it.
    /// </summary>
    [Theory]
    [InlineData(ShellKind.Fish, "two returns", "on on")]
    [InlineData(ShellKind.Fish, "a paste to a program", "on on")]
    [InlineData(ShellKind.Fish, "a paste to a program", "on off on")]
    [InlineData(ShellKind.Bash, "a paste to a program", "on off on")]
    [InlineData(ShellKind.Fish, "a line feed", "on")]
    [InlineData(ShellKind.Bash, "a line feed", "off on")]
    [InlineData(ShellKind.Fish, "an interrupt between", "on")]
    [InlineData(ShellKind.Bash, "an interrupt between", "off on")]
    [InlineData(ShellKind.Bash, "an interrupt first", "off on")]
    [InlineData(ShellKind.Bash, "a key that runs the line", "off on")]
    [InlineData(ShellKind.Fish, "a return with alt", "on")]
    [InlineData(ShellKind.Fish, "a return to a program", "on off on")]
    [InlineData(ShellKind.Bash, "a return to a program", "on off on")]
    public async Task A_prompt_that_may_have_a_command_to_come_is_not_empty_until_the_next_line_is_run(ShellKind kind, string given, string marks)
    {
        ScriptedProcess process = new() { Kind = kind };
        await using TerminalHarness shell = await AtPrompt(process);
        if (given.EndsWith("to a program", StringComparison.Ordinal))
        {
            await Runs(process, shell);
        }

        switch (given)
        {
            case "two returns":
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
                break;
            case "a paste to a program":
                ShellPasteAsks asks = (await shell.Terminal.PasteAsync(marks == "on on" ? "\n\ncat" : "true\ncat", Token)).ShouldBeOfType<ShellPasteAsks>();
                (await shell.Terminal.ConfirmPasteAsync(asks.Id, Token)).ShouldBeOfType<ShellPasted>();
                break;
            case "a line feed":
                shell.Terminal.SendKey(ShellKey.Of("j", ShellModifiers.Control));
                break;
            case "an interrupt between":
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
                shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
                break;
            case "an interrupt first":
                shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
                break;
            case "a key that runs the line":
                shell.Terminal.SendText("true");
                shell.Terminal.SendKey(ShellKey.Of("o", ShellModifiers.Control));
                break;
            case "a return with alt":
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter, ShellModifiers.Alt));
                break;
        }

        shell.Terminal.SendText("cat");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.ForegroundGroup = 100;
        process.Prompt = process.Prompt with { ShellHasTerminal = true };
        process.Print("one\r\n" + string.Concat(marks.Split(' ').Select(mark => mark == "on" ? $"{E}[?2004h$ " : $"{E}[?2004l\r\n")));
        await shell.FrameUntil(frame => TerminalHarness.Text(frame).TrimEnd().EndsWith('$') && TerminalHarness.Text(frame).Contains("one", StringComparison.Ordinal), Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        process.Print($"{E}[?2004l\r\ntaken\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("taken\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt, "nobody has said that this was the last");

        await RunsALine(process, shell, "next");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>What ends not knowing is a line begun at a prompt that is seen at rest, and nothing less: with any of these not so, a command may still be to come.</summary>
    [Theory]
    [InlineData("nothing", ShellPlaceOutcome.Passed)]
    [InlineData("unread", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("busy", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a program", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a command drawn", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("an answer of ours", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("no prompt since", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("the marks are off", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("printed, not read", ShellPlaceOutcome.NotAtPrompt)]
    public async Task Only_a_line_begun_at_a_resting_prompt_is_known_again(string isNotSo, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        if (isNotSo != "no prompt since")
        {
            process.Print($"\r\none\r\n{E}[?2004h$ " + (isNotSo == "a command drawn" ? "cat" : string.Empty));
            await shell.ScreenUntil("one\n$", Token);
        }

        ShellPromptFacts all = process.Prompt;
        process.Prompt = isNotSo switch
        {
            "unread" => all with { HasUnreadInput = true },
            "busy" => all with { IsBusy = true },
            "a program" => all with { ShellHasTerminal = false },
            _ => all,
        };
        if (isNotSo == "an answer of ours")
        {
            process.MakeRoom(0);
            process.Print($"{E}[c");
            await shell.Settled(Token);
        }

        if (isNotSo == "the marks are off")
        {
            process.Print($"{E}[?2004l{E}[3G");
            await shell.Settled(Token);
        }

        if (isNotSo == "printed, not read")
        {
            // Just as the system says that the shell rests: what it drew before that is still to be read.
            process.Asked = () =>
            {
                process.Asked = null;
                process.Print("cat");
            };
        }

        shell.Terminal.SendText("l");
        await shell.Settled(Token);
        process.Asked.ShouldBeNull();
        process.MakeRoom(int.MaxValue);
        process.Prompt = all;
        process.Print($"\r{E}[K$ l");
        await shell.ScreenUntil("$ l", Token);
        shell.Terminal.SendText("s");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004l\r\ntwo\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("two\n$", Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>A command put on the prompt of a shell that is awake: it may be about something, so the line isn't followed.</summary>
    [Theory]
    [InlineData(false, ShellPlaceOutcome.Passed)]
    [InlineData(true, ShellPlaceOutcome.NotAtPrompt)]
    public async Task A_command_put_there_while_the_shell_is_awake_is_not_followed(bool isBusy, ShellPlaceOutcome after)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "one");
        process.Prompt = process.Prompt with { IsBusy = isBusy };
        (await shell.Terminal.PlaceAsync(new ShellPlacing("ls", Here, null), Token)).Outcome.ShouldBe(ShellPlaceOutcome.Passed);
        process.Prompt = process.Prompt with { IsBusy = false };
        process.Print("ls");
        await shell.ScreenUntil("$ ls", Token);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004l\r\ntwo\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("two\n$", Token);

        (await Try(shell)).ShouldBe(after);
    }

    /// <summary>A known line whose shell is just drawing: worth the wait.</summary>
    [Fact]
    public async Task A_known_line_is_waited_for()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
        process.Prompt = process.Prompt with { HasUnreadInput = true };
        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing(null, Here, TimeSpan.FromSeconds(60)), Token);
        await shell.Settled(Token);

        process.Prompt = process.Prompt with { HasUnreadInput = false };
        process.Print(" ");

        (await placed).Outcome.ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// Infosec, M-1: a line typed ahead stands on the prompt, with the cursor back at its start, where the prompt reads as an empty one up to the cursor. What gives the shell nothing to type must not
    /// make it forget that line.
    /// </summary>
    [Theory]
    [InlineData(ShellKind.Bash, "the wheel")]
    [InlineData(ShellKind.Fish, "the wheel")]
    [InlineData(ShellKind.Bash, "a key with no bytes")]
    [InlineData(ShellKind.Bash, "a text with no bytes")]
    [InlineData(ShellKind.Bash, "a mouse nobody asked for")]
    [InlineData(ShellKind.Bash, "a mouse report")]
    [InlineData(ShellKind.Bash, "a wheel report")]
    [InlineData(ShellKind.Bash, "the focus")]
    [InlineData(ShellKind.Bash, "an empty paste")]
    [InlineData(ShellKind.Bash, "a new size")]
    [InlineData(ShellKind.Bash, "an answer of ours")]
    [InlineData(ShellKind.Bash, "a key that moves")]
    public async Task What_types_nothing_leaves_a_line_typed_ahead_as_it_is(ShellKind kind, string input)
    {
        ScriptedProcess process = new() { Kind = kind };
        await using TerminalHarness shell = await AtPrompt(process);
        await TypesAheadAndGoesHome(process, shell, "rm x");

        await Give(process, shell, input);
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>What gives a new shell nothing before its first prompt doesn't use it: that prompt is still the one it is known by.</summary>
    [Theory]
    [InlineData("the wheel")]
    [InlineData("a key with no bytes")]
    [InlineData("a text with no bytes")]
    [InlineData("a mouse nobody asked for")]
    [InlineData("the focus")]
    [InlineData("an empty paste")]
    [InlineData("a new size")]
    [InlineData("an answer of ours")]
    public async Task What_types_nothing_before_the_first_prompt_leaves_the_shell_new(string input)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        await Give(process, shell, input);
        await shell.Settled(Token);
        process.Print($"{E}[?2004h$ ");
        await shell.ScreenUntil("$", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
        await RunsALine(process, shell, "one");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>The prompt is read with all that is after the cursor: a key at the start of a line typed ahead doesn't begin a new one. So the line isn't followed, and its prompt isn't known.</summary>
    [Theory]
    [InlineData("rm x")]
    [InlineData("   rm x")]
    [InlineData("\r\nrm x")]
    public async Task A_key_at_the_start_of_a_line_typed_ahead_begins_no_line(string ahead)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await TypesAheadAndGoesHome(process, shell, ahead);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Home));
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[J{E}[?2004l\r\ntwo\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("two\n$", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>A prompt on the right is a part of the prompt. Where it stands is the window's; what it says has to be the same, as for the prompt on the left.</summary>
    [Theory]
    [InlineData("main", 40, ShellPlaceOutcome.Passed)]
    [InlineData("main", 60, ShellPlaceOutcome.Passed)]
    [InlineData("12:01", 40, ShellPlaceOutcome.NotAtPrompt)]
    public async Task A_prompt_on_the_right_is_known_by_what_it_says(string right, int column, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004h$ {E}[40Gmain{E}[3G");
        await shell.ScreenUntil("main", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"\r\n{E}[?2004h$ {E}[{column}G{right}{E}[3G");
        await shell.FrameUntil(frame => frame.Cursor is { Row: 1, Column: 2 }, Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>A paste that the shell gets without marks, at its own prompt: its line ends run what is before them, and a tab may run a function.</summary>
    [Theory]
    [InlineData("true\ncat", true)]
    [InlineData("echo\tx", false)]
    public async Task A_paste_without_marks_is_not_followed(string paste, bool isAsked)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "one");
        shell.Terminal.SendText("x");
        await shell.Settled(Token);
        process.Print($"{E}[?2004l");
        await shell.Settled(Token);

        ShellPasteResult pasted = await shell.Terminal.PasteAsync(paste, Token);
        if (isAsked)
        {
            pasted = await shell.Terminal.ConfirmPasteAsync(pasted.ShouldBeOfType<ShellPasteAsks>().Id, Token);
        }

        pasted.ShouldBeOfType<ShellPasted>();
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"\r\ntwo\r\n{E}[?2004l{E}[?2004h$ ");
        await shell.ScreenUntil("two\n$", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>
    /// The review's fourth: a key can be bound to a function, which can turn the marks off and on, draw the prompt anew and run lines of its own. In bash and fish 3 nothing tells that from the answer to
    /// the Return after it. The keys that every line has are left out, or no line would be followed.
    /// </summary>
    [Theory]
    [InlineData(ShellKind.Bash, "ctrl", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Fish, "ctrl", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Fish, "alt", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Fish, "escape", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Fish, "F5", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Fish, "ctrl and an arrow", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(ShellKind.Bash, "ordinary", ShellPlaceOutcome.Passed)]
    [InlineData(ShellKind.Fish, "ordinary", ShellPlaceOutcome.Passed)]
    public async Task A_line_with_a_key_that_may_run_a_function_is_not_followed(ShellKind kind, string key, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = kind };
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "one");
        ShellKey[] keys = key switch
        {
            "ctrl" => [ShellKey.Of("g", ShellModifiers.Control)],
            "alt" => [ShellKey.Of("e", ShellModifiers.Alt)],
            "escape" => [ShellKey.Of(ShellKeyName.Escape)],
            "F5" => [ShellKey.Of(ShellKeyName.F5)],
            "ctrl and an arrow" => [ShellKey.Of(ShellKeyName.Left, ShellModifiers.Control)],
            _ => [.. new[]
            {
                ShellKeyName.Up, ShellKeyName.Down, ShellKeyName.Left, ShellKeyName.Right, ShellKeyName.Home, ShellKeyName.End, ShellKeyName.Delete, ShellKeyName.Backspace, ShellKeyName.Tab,
            }.Select(name => ShellKey.Of(name))],
        };
        foreach (ShellKey each in keys)
        {
            // Each is taken before the next: a function that only waits looks like a prompt at rest here.
            shell.Terminal.SendKey(each);
            await shell.Settled(Token);
        }

        shell.Terminal.SendText("cat");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004l\r\ntwo\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("two\n$", Token);
        (await Try(shell)).ShouldBe(outcome);

        await RunsALine(process, shell, "next");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// fish 4 marks its prompts and its commands. After a line with something on it the prompt is back only with both marks: a key's function also turns the paste's marks off and on, and draws the prompt
    /// anew with its mark.
    /// </summary>
    [Theory]
    [InlineData("cat", "off on", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("cat", "off on prompt", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("cat", "off command done on", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("cat", "off command done prompt", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("cat", "off on off command prompt", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("cat", "off command done on prompt", ShellPlaceOutcome.Passed)]
    [InlineData("", "off on", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("", "off on prompt", ShellPlaceOutcome.Passed)]
    public async Task Fish_4_is_back_with_its_own_marks(string line, string marks, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        shell.Terminal.SendText(line);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);

        process.Print(line + Fish4(marks));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>
    /// What was typed into a program (<c>q</c> in less) went to it, not to fish: at the empty prompt after it, the user's empty Return is one, and fish 4 marks no command for it. But only if the prompt is seen
    /// empty and at rest at that Return: a letter typed ahead may be on its way, or on the line.
    /// </summary>
    [Theory]
    [InlineData("nothing", ShellPlaceOutcome.Passed)]
    [InlineData("a letter, not taken by the system", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a letter, not read by fish", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a letter, not drawn yet", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a letter, drawn but not read here", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a letter, on the line", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a letter, right of the cursor", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a space, on the line", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a function that runs", ShellPlaceOutcome.NotAtPrompt)]
    public async Task After_a_program_that_was_typed_into_an_empty_return_in_fish_4_is_one(string isTypedAhead, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        ShellPromptFacts all = process.Prompt;
        await RunsAProgramInFish4(process, shell);
        if (isTypedAhead == "a letter, not taken by the system")
        {
            process.MakeRoom(0);
        }

        shell.Terminal.SendText("q");
        await shell.Settled(Token);
        process.Prompt = isTypedAhead switch
        {
            "a letter, not read by fish" => all with { HasUnreadInput = true },
            "a letter, not drawn yet" => all with { IsBusy = true },
            _ => all,
        };
        process.Print(Fish4("done on prompt") + isTypedAhead switch
        {
            "a letter, on the line" => "q",
            "a letter, right of the cursor" => "q\b",
            "a space, on the line" => " ",
            "a function that runs" => $"{E}[?2004l",
            _ => string.Empty,
        });
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        if (isTypedAhead == "a letter, drawn but not read here")
        {
            process.Asked = () =>
            {
                process.Asked = null;
                process.Print("q");
            };
        }

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.MakeRoom(int.MaxValue);
        process.Prompt = all;
        process.Print(Fish4("off on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>
    /// fish 4 asks the terminal things as its prompt comes, and reads the answers just then: at the Return it may not rest yet as the prompt is looked at, and rest a moment later. The prompt is empty at that
    /// sight too, or it isn't: then the line is waited for as the command it is.
    /// </summary>
    [Theory]
    [InlineData("", ShellPlaceOutcome.Passed)]
    [InlineData("q", ShellPlaceOutcome.NotAtPrompt)]
    public async Task An_empty_return_just_as_fish_4_comes_to_rest_is_one(string line, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        await BackFromAProgramInFish4(process, shell);
        process.Print(line);
        await shell.Settled(Token);
        ShellPromptFacts rests = process.Prompt;
        int asked = 0;
        process.Prompt = rests with { HasUnreadInput = true };
        process.Asked = () => process.Prompt = ++asked == 1 ? process.Prompt : rests;

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        asked.ShouldBeGreaterThan(1);
        process.Print(Fish4("off on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>What was typed ahead of the prompt and stands on it is a command once Return is pressed: it is waited for until fish says that it began, and the prompt after it.</summary>
    [Fact]
    public async Task A_line_typed_ahead_in_a_program_is_waited_for_as_the_command_it_is()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        await BackFromAProgramInFish4(process, shell);
        process.Print("make");
        await shell.ScreenUntil("make", Token);

        await ShouldWaitForACommand(process, shell);
    }

    /// <summary>The prompt was seen empty before it was given, but what is given there counts, also where the picture doesn't tell it: a key's function may put anything on the line.</summary>
    [Theory]
    [InlineData("a letter")]
    [InlineData("a letter, drawn")]
    [InlineData("a space, and Home")]
    [InlineData("a key of a function")]
    [InlineData("a paste")]
    public async Task What_is_given_at_the_prompt_after_a_program_is_waited_for(string given)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        await BackFromAProgramInFish4(process, shell);

        switch (given)
        {
            case "a space, and Home":
                shell.Terminal.SendText(" ");
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Home));
                break;
            case "a key of a function":
                shell.Terminal.SendKey(ShellKey.Of("g", ShellModifiers.Control));
                break;
            case "a paste":
                (await shell.Terminal.PasteAsync("x", Token)).ShouldBeOfType<ShellPasted>();
                break;
            default:
                shell.Terminal.SendText("x");
                break;
        }

        await shell.Settled(Token);
        if (given == "a letter, drawn")
        {
            process.Print("x");
            await shell.Settled(Token);
        }

        await ShouldWaitForACommand(process, shell);
    }

    /// <summary>
    /// A key's function in fish 4 can run a line of its own, with all the marks. So the Return of a line with such a key is followed only if fish rests as it is pressed: its marks are off while a function runs.
    /// </summary>
    [Theory]
    [InlineData("nothing", ShellPlaceOutcome.Passed)]
    [InlineData("the marks are off", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("unread", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("busy", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("a program", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("printed, not read", ShellPlaceOutcome.NotAtPrompt)]
    public async Task A_key_that_may_run_a_function_in_fish_4_has_to_be_done_at_the_return(string isNotSo, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of("r", ShellModifiers.Control));
        shell.Terminal.SendText("cat");
        await shell.Settled(Token);
        process.Print($"{E}[?2004l{E}[?2004hcat");
        await shell.ScreenUntil("cat", Token);
        ShellPromptFacts all = process.Prompt;
        process.Prompt = isNotSo switch
        {
            "unread" => all with { HasUnreadInput = true },
            "busy" => all with { IsBusy = true },
            "a program" => all with { ShellHasTerminal = false },
            _ => all,
        };
        if (isNotSo == "the marks are off")
        {
            process.Print($"{E}[?2004l");
            await shell.Settled(Token);
        }

        if (isNotSo == "printed, not read")
        {
            process.Asked = () =>
            {
                process.Asked = null;
                process.Print($"{E}[?2004l");
            };
        }

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = all;
        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(outcome);

        // The next line, without such a key, is as any other: its Return may be pressed before fish has taken the rest.
        shell.Terminal.SendText("true");
        await shell.Settled(Token);
        process.Prompt = all with { HasUnreadInput = true };
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = all;
        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>Ctrl+R in fish 4: one Return takes the line that was found, the next one runs it.</summary>
    [Theory]
    [InlineData("off command done on prompt", ShellPlaceOutcome.Passed)]
    [InlineData("off on prompt", ShellPlaceOutcome.NotAtPrompt)]
    public async Task A_return_that_fish_4_takes_for_something_else_does_not_lose_the_line(string marks, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of("r", ShellModifiers.Control));
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print("found");
        await shell.ScreenUntil("found", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print(Fish4(marks));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>
    /// A program can print fish 4's marks as any other: in a shell whose first prompt had none it isn't taken for a fish 4, whatever was given to it first. Nor is a bash whose settings print them: nothing
    /// says when a function of its keys runs.
    /// </summary>
    [Theory]
    [InlineData(ShellKind.Fish, "a return")]
    [InlineData(ShellKind.Fish, "a paste")]
    [InlineData(ShellKind.Bash, "nothing")]
    public async Task Only_a_fish_whose_first_prompt_had_its_mark_is_a_fish_4(ShellKind kind, string first)
    {
        ScriptedProcess process = new() { Kind = kind };
        await using TerminalHarness shell = kind == ShellKind.Bash ? await AtFish4sPrompt(process) : await AtPrompt(process);
        if (first == "a paste")
        {
            (await shell.Terminal.PasteAsync("cat", Token)).ShouldBeOfType<ShellPasted>();
        }
        else if (first == "a return")
        {
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        }

        await shell.Settled(Token);
        process.Print($"{E}]133;C\a{E}]133;A\a");
        await shell.Settled(Token);
        shell.Terminal.SendKey(ShellKey.Of("g", ShellModifiers.Control));
        await shell.Settled(Token);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>Waiting can't change these: the user's next line has to.</summary>
    [Theory]
    [InlineData("an interrupt")]
    [InlineData("a line that isn't known")]
    public async Task What_only_the_user_can_change_is_answered_at_once(string given)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        if (given == "an interrupt")
        {
            shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        }
        else
        {
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        }

        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing(null, Here, TimeSpan.FromSeconds(60)), Token);
        await shell.Settled(Token);

        placed.IsCompleted.ShouldBeTrue();
        (await placed).Outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>
    /// A new shell is made narrower before its first key, more than once, and draws its prompt again without its marks, as fish does. The next prompt may be as it was before, when the narrower one was only
    /// cut off, or as it is at the first key, when its rows are others now or its part on the right has no room.
    /// </summary>
    [Theory]
    [InlineData("$ ", "main", "$ ", "mai", "$ ")]
    [InlineData("$ ", "main", "$ ", "", "$ ")]
    [InlineData("80 $ ", "", "60 $ ", "", "60 $ ")]
    [InlineData("$ ", "a long one", "$ ", "", "$ ", "")]
    [InlineData("80 $ ", "main", "60 $ ", "main", "60 $ ")]
    public async Task A_new_shell_made_narrower_is_known_by_its_prompt_before_or_after(string left, string right, string narrowLeft, string narrowRight, string next, string? nextRight = null)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004h{left}{E}7{E}[30G{right}{E}8");
        await shell.ScreenUntil("$", Token);
        foreach (int columns in new[] { 70, 60 })
        {
            shell.Terminal.Resize(new ShellSize(columns, 24));
            await shell.Settled(Token);
            process.Print($"\r{E}[J{narrowLeft}{E}7{E}[30G{narrowRight}{E}8");
            await shell.Settled(Token);
        }

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"\r\n{E}[?2004h{next}{E}7{E}[30G{nextRight ?? right}{E}8");
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>It is awake just as the window changes, but was measured at rest before.</summary>
    [Fact]
    public async Task A_prompt_measured_before_the_window_changed_is_kept_though_the_shell_is_awake()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004h$ {E}7{E}[30Gmain{E}8");
        await shell.ScreenUntil("$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
        process.Prompt = process.Prompt with { IsBusy = true };
        shell.Terminal.Resize(new ShellSize(60, 24));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { IsBusy = false };
        process.Print($"\r{E}[J$ ");
        await shell.Settled(Token);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"\r\n{E}[?2004h$ {E}7{E}[30Gmain{E}8");
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// Nothing else is kept when the window changes, so none of it is taken for the prompt when it comes later: not what is still being drawn, and never what a shell shows that was given something, or that
    /// goes before the first key, which can be a question. The last also when the shell is awake at that key, so that only what was measured is left.
    /// </summary>
    [Theory]
    [InlineData("half drawn", "none")]
    [InlineData("used")]
    [InlineData("a question that went", "off on")]
    [InlineData("a question that went", "on")]
    [InlineData("a question that went, measured", "off on")]
    public async Task What_is_not_the_whole_first_prompt_is_not_kept_when_the_window_changes(string what, string marks = "on")
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        const string Asks = $"ask? {E}7{E}[30Gyes{E}8";
        if (what == "used")
        {
            process.Print($"{E}[?2004h$ ");
            await shell.Settled(Token);
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
            await shell.Settled(Token);
        }

        process.Print($"\r\n{E}[?2004h{Asks}");
        await shell.Settled(Token);
        bool isMeasured = what.EndsWith("measured", StringComparison.Ordinal);
        if (isMeasured)
        {
            (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed, "a new shell: nothing was given to it");
        }

        process.Prompt = process.Prompt with { IsBusy = what == "half drawn" };
        shell.Terminal.Resize(new ShellSize(60, 24));
        await shell.Settled(Token);
        process.Print(string.Concat(marks.Split(' ').Select(mark => mark switch
        {
            "on" => $"\r\n{E}[?2004h$ ",
            "off" => $"{E}[?2004l",
            _ => $"\r{E}[J$ ",
        })));
        await shell.Settled(Token);

        process.Prompt = process.Prompt with { IsBusy = isMeasured };
        shell.Terminal.SendText("say");
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { IsBusy = false };
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"say{E}[?2004l\r\n{E}[?2004h{Asks}");
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>Its number may be another process's by now.</summary>
    [Fact]
    public async Task A_shell_that_ended_is_not_asked_for_its_prompt_when_the_window_changes()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        process.Finish(new ShellExit(ShellEndKind.Exited, 0));
        await shell.Ended;
        await shell.Settled(Token);
        bool isAsked = false;
        process.Asked = () => isAsked = true;

        shell.Terminal.Resize(new ShellSize(60, 24));
        await shell.Settled(Token);

        isAsked.ShouldBeFalse();
    }

    /// <summary>
    /// A first line that was typed and taken back ends in a new prompt with no command's mark, as fish 4.9 prints it. That isn't followed, but the prompt stays known: the next line is. With a process of its own, as
    /// nothing says when a real shell rests, and the next Return has to be pressed then.
    /// </summary>
    [Fact]
    public async Task After_a_first_line_that_was_taken_back_fish_4_is_known_from_the_next_one()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        shell.Terminal.SendText("x");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Backspace));
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print(Fish4("off on prompt"));
        await shell.Settled(Token);

        shell.Terminal.SendText("next");
        await shell.Settled(Token);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>A line that isn't whole costs fish 4 a Return that nothing comes back for. The next one is followed, with no key of a function anywhere, as fish rests when it is pressed.</summary>
    [Fact]
    public async Task Fish_4_that_asks_for_the_rest_of_a_line_is_followed_from_the_return_that_ends_it()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        foreach (string part in new[] { "echo \"a", "b\"" })
        {
            shell.Terminal.SendText(part);
            await shell.Settled(Token);
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
            await shell.Settled(Token);
            (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        }

        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>That fish 4 rested at a key before the Return isn't enough: it is asked as Return is pressed.</summary>
    [Fact]
    public async Task Fish_4_has_to_rest_at_the_return_itself()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtFish4sPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of("r", ShellModifiers.Control));
        await shell.Settled(Token);
        shell.Terminal.SendText("cat");
        await shell.Settled(Token);

        process.Prompt = process.Prompt with { HasUnreadInput = true };
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { HasUnreadInput = false };
        process.Print(Fish4("off command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>A program that never let bash's marks go off prints them on, with all of fish 4's: bash hasn't come back.</summary>
    [Fact]
    public async Task The_marks_of_fish_4_bring_no_bash_back()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "one");
        shell.Terminal.SendText("cat");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);

        process.Print("\r\n" + Fish4("command done on prompt"));
        await shell.Settled(Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>One line after the other, each begun at its prompt: a command, then nothing at all, then a command.</summary>
    [Theory]
    [InlineData(ShellKind.Fish)]
    [InlineData(ShellKind.Bash)]
    public async Task Each_line_is_known_by_its_own_prompt(ShellKind kind)
    {
        ScriptedProcess process = new() { Kind = kind };
        await using TerminalHarness shell = await AtPrompt(process);
        await RunsALine(process, shell, "one");

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        process.Print((kind == ShellKind.Fish ? string.Empty : $"{E}[?2004l") + $"\r\nnone\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("none\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);

        await RunsALine(process, shell, "two");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>Marks nobody's Return is answered by are no credit for the next one.</summary>
    [Fact]
    public async Task Fish_that_turned_its_marks_on_before_a_return_has_to_do_it_after_it()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        process.Print($"\r\nstray\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("stray\n$", Token);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        process.Print($"\r\none\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("one\n$", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>Infosec: a line that isn't whole, and then marks with no "off" and something else than the prompt.</summary>
    [Fact]
    public async Task Fish_that_asks_for_the_rest_of_a_line_is_at_no_prompt()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        shell.Terminal.SendText("echo \"open");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);

        process.Print($"echo \"open\r\n{E}[?2004hmore> ");
        await shell.ScreenUntil("more>", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>What a mark again doesn't say: that a Ctrl+C was taken, or that what was typed since the Return is gone.</summary>
    [Theory]
    [InlineData("an interrupt")]
    [InlineData("a return and an interrupt")]
    [InlineData("a return and more")]
    [InlineData("nothing entered")]
    public async Task Fish_that_only_turns_its_marks_on_again_is_at_no_empty_prompt(string given)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        if (given.StartsWith("a return", StringComparison.Ordinal))
        {
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        }

        if (given.EndsWith("interrupt", StringComparison.Ordinal))
        {
            shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        }
        else
        {
            shell.Terminal.SendText("x");
        }

        await shell.Settled(Token);
        process.Print($"\r\nagain\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("again\n$", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>Ctrl+C to a program that runs: the next prompt is an empty one. But a Return given before it still has to be taken.</summary>
    [Theory]
    [InlineData(false, ShellPlaceOutcome.Passed)]
    [InlineData(true, ShellPlaceOutcome.NotAtPrompt)]
    public async Task After_a_program_is_interrupted_the_next_prompt_is_empty(bool hasReturnAhead, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004lbusy");
        await shell.ScreenUntil("busy", Token);
        if (hasReturnAhead)
        {
            shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        }

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        process.Print($"back\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("back\n$", Token);

        (await Try(shell)).ShouldBe(outcome);

        process.Print($"{E}[?2004l\r\nagain\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("again\n$", Token);
        (await Try(shell)).ShouldBe(outcome);
    }

    /// <summary>
    /// fish itself has the terminal just after a Return, in its line editor's mode still or again: a Ctrl+C then may be read only at the next prompt, and clears what is on it by then. One to a program never gets
    /// there, nor one while fish waits for something of its own (<c>echo (sleep 100)</c>), as the terminal makes a signal of it.
    /// </summary>
    [Theory]
    [InlineData(true, true, ShellPlaceOutcome.NotAtPrompt)]
    [InlineData(true, false, ShellPlaceOutcome.Passed)]
    [InlineData(false, false, ShellPlaceOutcome.Passed)]
    [InlineData(false, true, ShellPlaceOutcome.Passed)]
    public async Task An_interrupt_that_fish_may_still_read_leaves_no_empty_prompt(bool hasTerminal, bool isLineEditor, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = await AtPrompt(process);
        shell.Terminal.SendText("say");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { ShellHasTerminal = hasTerminal, IsLineEditor = isLineEditor };
        process.Print($"say{E}[?2004l\r\n");
        await shell.Settled(Token);

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { ShellHasTerminal = true, IsLineEditor = true };
        process.Print($"{E}[?2004h$ ");
        await shell.Settled(Token);
        (await Try(shell)).ShouldBe(outcome);

        await RunsALine(process, shell, "next");
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>E-9: a prompt is the shell's own only when it reads, on all its rows, as the one the shell first showed. What else the shell asks (more of a line, <c>read -e</c>) reads otherwise.</summary>
    [Theory]
    [InlineData("$ ", "> ", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("$ ", "$ x", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("$ ", " $ ", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("$ ", "", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("$ ", "$ ", ShellPlaceOutcome.Passed)]
    [InlineData("~/src\r\n$ ", "~/src\r\n$ ", ShellPlaceOutcome.Passed)]
    [InlineData("~/src\r\n$ ", "~/lib\r\n$ ", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("~/src\r\n$ ", "$ ", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("> ", "> ", ShellPlaceOutcome.NotAtPrompt)]
    [InlineData("", "", ShellPlaceOutcome.NotAtPrompt)]
    public async Task The_prompt_has_to_be_what_it_was_at_first(string first, string later, ShellPlaceOutcome outcome)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print($"welcome{E}[?2004h\r\n");
        process.Print($"{E}[?2004h{first}");
        await shell.ScreenUntil(first.Length == 0 ? "welcome" : "\n" + first.TrimEnd().Replace("\r", string.Empty, StringComparison.Ordinal), Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed, "a shell nothing was done in yet, as one opened for the command");

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"{E}[?2004l\r\nran\r\n{E}[?2004h{later}");
        await shell.ScreenUntil("ran", Token);

        (await Try(shell)).ShouldBe(outcome);
        process.Print($"{E}[?2004l\r\nagain\r\n{E}[?2004h{first}");
        await shell.ScreenUntil("again", Token);
        (await Try(shell)).ShouldBe(first.Trim() is "" or ">" ? ShellPlaceOutcome.NotAtPrompt : ShellPlaceOutcome.Passed);
    }

    /// <summary>What the user did before the prompt was there: nobody knows what the shell's own prompt is then.</summary>
    [Fact]
    public async Task A_shell_whose_first_prompt_was_not_seen_is_not_used_again()
    {
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, true, false, Here) { IsBusy = true } };
        await using TerminalHarness shell = await AtPrompt(process);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { IsBusy = false };

        process.Print($"{E}[?2004l\r\nran\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("ran", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>fish 3 says that it takes pastes, sleeps while the programs of its prompt run, and draws it then.</summary>
    [Fact]
    public async Task A_fish_that_works_out_its_prompt_is_waited_for()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        process.Print($"welcome\r\n{E}[?2004h");
        await shell.ScreenUntil("welcome", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        Task<ShellPlaced> measuring = shell.Terminal.PlaceAsync(new ShellPlacing(null, Here, TimeSpan.FromSeconds(60)), Token);
        await shell.Settled(Token);
        measuring.IsCompleted.ShouldBeFalse();
        process.Print($"{E}]0;title{E}\\\r~/src> ");

        (await measuring).ShouldBe(new ShellPlaced(ShellPlaceOutcome.Passed, 80 - "~/src> ".Length));
    }

    /// <summary>What it printed before it last said so is no prompt: a script of its start-up can have turned pastes on and off again.</summary>
    [Fact]
    public async Task A_fish_that_says_again_that_it_takes_pastes_is_waited_for_again()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Fish };
        await using TerminalHarness shell = new(process);
        process.Print($"{E}[?2004hwelcome");
        await shell.ScreenUntil("welcome", Token);
        process.Print($"{E}[?2004l\r\nto fish\r\n{E}[?2004h");
        await shell.ScreenUntil("to fish", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        process.Print("~/src> ");
        await shell.ScreenUntil("~/src>", Token);
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>bash works its prompt out before it says that, and one that is empty prints nothing after.</summary>
    [Fact]
    public async Task An_empty_prompt_of_bash_is_not_waited_for()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print($"welcome\r\n{E}[?2004h");
        await shell.ScreenUntil("welcome", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>It was measured at its prompt, and is awake again for a moment as the first of anything is given to it: fish is, as the terminal answers what it asked.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_first_prompt_that_was_measured_is_known(bool isPlaced)
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        ShellPlacing measure = new(null, Here, null);
        (await shell.Terminal.PlaceAsync(measure, Token)).Outcome.ShouldBe(ShellPlaceOutcome.Passed);
        process.Prompt = process.Prompt with { IsBusy = true };
        if (isPlaced)
        {
            (await shell.Terminal.PlaceAsync(new ShellPlacing("ls", Here, null), Token)).Outcome.ShouldBe(ShellPlaceOutcome.Passed);
        }

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { IsBusy = false };

        process.Print($"{E}[?2004l\r\nran\r\n{E}[?2004h$ ");
        await shell.ScreenUntil("ran", Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>The view gives a shell its size once it is laid out, often after the prompt is drawn.</summary>
    [Fact]
    public async Task A_new_size_leaves_the_first_prompt_what_it_was()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = new(process);
        process.Print($"welcome\r\n{E}[?2004h~/src\r\n$ ");
        await shell.ScreenUntil("\n$", Token);
        shell.Terminal.Resize(new ShellSize(100, 2));
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);

        process.Print($"{E}[?2004l\r\nran\r\n{E}[?2004h~/src\r\n$ ");
        await shell.FrameUntil(frame => TerminalHarness.Text(frame).StartsWith("~/src\n$", StringComparison.Ordinal) && frame.TopLine > 2, Token);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>All that was printed is read before the test is made: it may say that the prompt was left.</summary>
    [Fact]
    public async Task Everything_printed_so_far_is_read_first()
    {
        ScriptedProcess process = new();
        await using TerminalHarness shell = await AtPrompt(process);
        using ManualResetEventSlim held = new();
        using ManualResetEventSlim isHeld = new();
        process.Reading = () =>
        {
            isHeld.Set();
            held.Wait(Token);
        };
        process.Print("a");
        isHeld.Wait(Token);
        for (int index = 0; index < 30; index++)
        {
            process.Print("b");
        }

        process.Print($"{E}[?2004l");
        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, null), Token);
        process.Reading = null;
        held.Set();

        (await placed).Outcome.ShouldBe(ShellPlaceOutcome.NoBracketedPaste);
        process.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_shell_that_is_not_known_gets_nothing()
    {
        ScriptedProcess process = new() { Kind = ShellKind.Other };
        await using TerminalHarness shell = await AtPrompt(process);

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.ShellNotKnown);
    }

    [Fact]
    public async Task A_new_shell_is_waited_for_by_what_it_says()
    {
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, false, false, Here) };
        await using TerminalHarness shell = new(process, new ManualTimeProvider());

        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, TimeSpan.FromSeconds(10)), Token);
        process.Print("welcome\r\n");
        await shell.ScreenUntil("welcome", Token);
        placed.IsCompleted.ShouldBeFalse();
        process.Prompt = process.Prompt with { IsLineEditor = true };
        process.Print($"{E}[?2004h$ ");

        (await placed).Outcome.ShouldBe(ShellPlaceOutcome.Passed);
        process.Written.ShouldBe($"{E}[200~touch ran{E}[201~");
    }

    /// <summary>AC-16: bash says bracketed paste before it draws its prompt, and the room in the row is what the prompt leaves.</summary>
    [Fact]
    public async Task The_room_is_measured_once_the_prompt_is_drawn()
    {
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, true, false, Here) { IsBusy = true } };
        await using TerminalHarness shell = new(process, new ManualTimeProvider());
        process.Print($"welcome\r\n{E}[?2004h");
        await shell.ScreenUntil("welcome", Token);

        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing(null, Here, TimeSpan.FromSeconds(10)), Token);
        await shell.Settled(Token);
        placed.IsCompleted.ShouldBeFalse();

        // Drawn between the last read and the look at the shell, which then sleeps.
        process.Asked = () =>
        {
            process.Asked = null;
            process.Prompt = process.Prompt with { IsBusy = false };
            process.Print("$ ");
        };
        process.Wake();
        (await placed).ShouldBe(new ShellPlaced(ShellPlaceOutcome.Passed, 78));
    }

    [Theory]
    [InlineData(true, ShellPlaceOutcome.NoBracketedPaste)]
    [InlineData(false, ShellPlaceOutcome.NotAtPrompt)]
    public async Task A_new_shell_that_never_gets_there_is_given_up_and_gets_nothing_later(bool isLineEditor, ShellPlaceOutcome outcome)
    {
        ManualTimeProvider time = new();
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, isLineEditor, false, Here) };
        await using TerminalHarness shell = new(process, time);
        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, TimeSpan.FromSeconds(10)), Token);
        await shell.Settled(Token);

        time.Advance(TimeSpan.FromSeconds(10));
        (await placed).Outcome.ShouldBe(outcome);

        process.Prompt = process.Prompt with { IsLineEditor = true };
        process.Print($"{E}[?2004h$ ready");
        await shell.ScreenUntil("ready", Token);
        await shell.Settled(Token);
        process.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_the_user_types_first_ends_the_wait()
    {
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, false, false, Here) };
        await using TerminalHarness shell = new(process, new ManualTimeProvider());
        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, TimeSpan.FromSeconds(10)), Token);

        shell.Terminal.SendKey(ShellKey.Of("x"));

        (await placed).Outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    [Fact]
    public async Task Once_cancelled_nothing_is_written()
    {
        ScriptedProcess process = new() { Prompt = new ShellPromptFacts(true, true, false, false, Here) };
        await using TerminalHarness shell = new(process, new ManualTimeProvider());
        using CancellationTokenSource cancelled = new();
        Task<ShellPlaced> placed = shell.Terminal.PlaceAsync(new ShellPlacing("touch ran", Here, TimeSpan.FromSeconds(10)), cancelled.Token);
        await shell.Settled(Token);

        await cancelled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(placed);
        process.Prompt = process.Prompt with { IsLineEditor = true };
        process.Print($"{E}[?2004h$ ready");
        await shell.ScreenUntil("ready", Token);
        await shell.Settled(Token);

        process.Written.ShouldBeEmpty();
    }

    /// <summary>A-3, for Run again: brackets another program left on are not the shell's.</summary>
    [Fact]
    public async Task Marks_another_program_left_on_are_no_prompt()
    {
        ScriptedProcess process = new() { ForegroundGroup = 200 };
        await using TerminalHarness shell = await AtPrompt(process);

        process.ForegroundGroup = 100;

        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NoBracketedPaste);
    }

    private static async Task<TerminalHarness> AtPrompt(ScriptedProcess process)
    {
        TerminalHarness shell = new(process);
        process.Print($"{E}[?2004h$ ");
        await shell.ScreenUntil("$", Token);
        return shell;
    }

    private static async Task<TerminalHarness> AtFish4sPrompt(ScriptedProcess process)
    {
        TerminalHarness shell = new(process);
        process.Print(Fish4("on prompt"));
        await shell.ScreenUntil("$", Token);
        return shell;
    }

    /// <summary>From fish 4's prompt, a program that goes on and has the terminal.</summary>
    private static async Task RunsAProgramInFish4(ScriptedProcess process, TerminalHarness shell)
    {
        shell.Terminal.SendText("less");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Prompt = process.Prompt with { ShellHasTerminal = false };
        process.Print($"less{E}[?2004l\r\n{E}]133;C;cmdline_url=less{E}\\");
        await shell.Settled(Token);
    }

    /// <summary>Such a program, a key typed into it, and fish 4's prompt after it.</summary>
    private static async Task BackFromAProgramInFish4(ScriptedProcess process, TerminalHarness shell)
    {
        ShellPromptFacts all = process.Prompt;
        await RunsAProgramInFish4(process, shell);
        shell.Terminal.SendText("q");
        await shell.Settled(Token);
        process.Prompt = all;
        process.Print(Fish4("done on prompt"));
        await shell.Settled(Token);
    }

    /// <summary>Not at its prompt now, nor after a Return with no more than a prompt drawn anew; only once a command began and the prompt came after it.</summary>
    private static async Task ShouldWaitForACommand(ScriptedProcess process, TerminalHarness shell)
    {
        (await Try(shell)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        foreach ((string marks, ShellPlaceOutcome outcome) in new[] { ("off on prompt", ShellPlaceOutcome.NotAtPrompt), ("off command done on prompt", ShellPlaceOutcome.Passed) })
        {
            process.Print(Fish4(marks));
            await shell.Settled(Token);
            (await Try(shell)).ShouldBe(outcome, marks);
        }
    }

    /// <summary>What fish 4 prints, by name: the paste's marks, its command's beginning and end, and its prompt with its mark; without that, a prompt drawn anew.</summary>
    private static string Fish4(string marks) => string.Concat(marks.Split(' ').Select(mark => mark switch
    {
        "off" => $"{E}[?2004l\r\n",
        "on" => $"{E}[?2004h",
        "command" => $"{E}]133;C;cmdline_url=cat{E}\\",
        "done" => $"{E}]133;D;0{E}\\",
        _ => $"{E}]133;A;click_events=1{E}\\$ {E}]133;B{E}\\",
    })) + (marks.EndsWith("prompt", StringComparison.Ordinal) ? string.Empty : "\r$ ");

    /// <summary>A line typed while a command runs, without its Return; it stands on the prompt that comes back, and Home was pressed.</summary>
    private static async Task TypesAheadAndGoesHome(ScriptedProcess process, TerminalHarness shell, string ahead)
    {
        await Runs(process, shell);
        shell.Terminal.SendText("rm x");
        await shell.Settled(Token);
        process.ForegroundGroup = 100;
        process.Prompt = process.Prompt with { ShellHasTerminal = true };
        process.Print($"{E}[?2004h$ {E}7{ahead}");
        await shell.ScreenUntil("rm x", Token);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Home));
        await shell.Settled(Token);
        process.Print($"{E}8");
        await shell.FrameUntil(frame => frame.Cursor is { Column: 2 }, Token);
    }

    private static async Task Give(ScriptedProcess process, TerminalHarness shell, string input)
    {
        switch (input)
        {
            case "the wheel":
                shell.Terminal.SendWheel(-1, 0, 0, ShellModifiers.None);
                break;
            case "a key with no bytes":
                shell.Terminal.SendKey(ShellKey.Of("\u0001"));
                break;
            case "a text with no bytes":
                shell.Terminal.SendText("\u0001");
                break;
            case "a mouse nobody asked for":
                shell.Terminal.SendMouse(new ShellMouse(ShellMouseAction.Press, ShellMouseButton.Left, 0, 0, ShellModifiers.None));
                break;
            case "a mouse report":
                process.Print($"{E}[?1000h{E}[?1006h");
                await shell.Settled(Token);
                shell.Terminal.SendMouse(new ShellMouse(ShellMouseAction.Press, ShellMouseButton.Left, 0, 0, ShellModifiers.None));
                await process.WrittenUntil("M");
                break;
            case "a wheel report":
                process.Print($"{E}[?1000h{E}[?1006h");
                await shell.Settled(Token);
                shell.Terminal.SendWheel(-1, 0, 0, ShellModifiers.None);
                await process.WrittenUntil("M");
                break;
            case "the focus":
                process.Print($"{E}[?1004h");
                await shell.Settled(Token);
                shell.Terminal.SetFocus(true);
                await process.WrittenUntil($"{E}[I");
                break;
            case "an empty paste":
                (await shell.Terminal.PasteAsync("\u0001", Token)).ShouldBeOfType<ShellPasteRefused>().Reason.ShouldBe(ShellPasteRefusal.Empty);
                break;
            case "a new size":
                shell.Terminal.Resize(new ShellSize(70, 20));
                break;
            case "an answer of ours":
                process.Print($"{E}[c");
                await process.WrittenUntil("c");
                break;
            case "a key that moves":
                shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Home));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(input));
        }
    }

    /// <summary>From the prompt, a command that goes on and has the terminal.</summary>
    private static async Task Runs(ScriptedProcess process, TerminalHarness shell)
    {
        shell.Terminal.SendText("sleep");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.ForegroundGroup = 300;
        process.Prompt = process.Prompt with { ShellHasTerminal = false };
        process.Print($"sleep{E}[?2004l\r\nbusy\r\n");
        await shell.ScreenUntil("busy", Token);
    }

    /// <summary>At the prompt, a line that is begun and then a Ctrl+C, whose answer is still to come.</summary>
    private static async Task InterruptsHalfALine(ScriptedProcess process, TerminalHarness shell)
    {
        shell.Terminal.SendText("half");
        await shell.Settled(Token);
        process.Print("half");
        await shell.ScreenUntil("half", Token);
        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        await shell.Settled(Token);
    }

    /// <summary>From the prompt, a command that prints <paramref name="says"/>, and the prompt after it.</summary>
    private static async Task RunsALine(ScriptedProcess process, TerminalHarness shell, string says)
    {
        shell.Terminal.SendText("say");
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
        await shell.Settled(Token);
        process.Print($"say{E}[?2004l\r\n{says}\r\n{E}[?2004h$ ");
        await shell.ScreenUntil(says + "\n$", Token);
    }

    private static async Task<ShellPlaceOutcome> Try(TerminalHarness shell) => (await shell.Terminal.PlaceAsync(new ShellPlacing(null, Here, null), Token)).Outcome;
}
