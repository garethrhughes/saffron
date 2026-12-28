using Saffron.Contracts.Shells;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>
/// AC-14 to AC-16 in real shells. That nothing ran is looked at once the shell has shown a mark typed after the text: it takes its input in order, so by then it has taken all of the text.
/// </summary>
public sealed class PromptTests
{
    private const string T = "touch ran";
    private const string Mark = "#mark";

    /// <summary>Spike S7's hostile texts and the four look-alikes: each as an agent would have run it, with what would run if a Return got through.</summary>
    private static readonly string[] Hostile =
    [
        T, T + "\n", "echo a\n" + T + "\n", T + "\r", "echo a\u001b[201~\n" + T + "\n", "echo a\u009b201~\n" + T + "\r", T + "\u000f", "x\u0003" + T + "\r", T + "\u0018\u0005", "\u0016\r" + T + "\r",
        T + "\u001b\r", "echo \u202egnp.exe\u202c; " + T, T + "; echo hi\b\b\b\b\b\b\b\b\b", "\u001b[200~" + T + "\n", T + "\ufe0f", T + "\u3164", T + "\u00a0x", T + "; e\u0441ho", "echo a\t" + T + "\t\t", "^echo^" + T,
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task No_hostile_text_runs_before_the_user_presses_return(string which)
    {
        foreach (string command in Hostile)
        {
            string text = ShellText.CleanCommand(command);
            await using RealShell shell = new(which);
            (await shell.Place(text, Token)).ShouldBe(ShellPlaceOutcome.Passed);
            shell.Terminal.SendText(" " + Mark);
            await shell.Until(Mark, Token);

            shell.HasRun.ShouldBeFalse(ShellText.Draw(text));
            (await shell.PlaceNow(null, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        }
    }

    /// <summary>AC-16: a text longer than this is asked about, also in a shell that has only just started, and whose prompt takes its time.</summary>
    [Theory]
    [InlineData("bash", false)]
    [InlineData("bash", true)]
    [InlineData("fish", false)]
    [InlineData("fish", true)]
    public async Task The_room_is_what_the_prompt_leaves(string which, bool waits)
    {
        await using RealShell shell = new(which, waits);
        Task<ShellPlaced> measuring = shell.Measure(Token);
        if (waits)
        {
            // Opening it for writing ends once the prompt's program has opened it to read.
            await using FileStream gate = await Task.Run(() => File.OpenWrite(shell.Gate), Token).WaitAsync(Patience.Limit, Token);
            await shell.Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, Token);
            await shell.Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, Token);
            measuring.IsCompleted.ShouldBeFalse();
        }

        (await measuring).ShouldBe(new ShellPlaced(ShellPlaceOutcome.Passed, 80 - RealShell.Prompt.Length));
    }

    /// <summary>fish clears its line at a Ctrl+C and never says that it left its prompt, so Run again doesn't take it for empty until the next Return: it opens a new shell instead.</summary>
    [Fact]
    public async Task After_an_interrupt_at_fishs_prompt_a_command_has_to_be_run_first()
    {
        await using RealShell shell = new("fish");
        await shell.Place(null, Token);
        shell.Terminal.SendText("half");
        await shell.Until("half", Token);

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        shell.Enter("true");
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>fish has the terminal itself while it waits for these, but not in its line editor's mode: the Ctrl+C is a signal, and never comes to the next prompt.</summary>
    [Theory]
    [InlineData("echo (sh -c 'echo up\"\"now >&2; exec sleep 1000')")]
    [InlineData("echo up''now; while true; true; end")]
    public async Task What_fish_waits_for_itself_can_be_stopped_and_its_prompt_is_empty(string line)
    {
        await using RealShell shell = new("fish");
        await shell.Place(null, Token);
        shell.Enter(line);
        await shell.Until("upnow", Token);

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));

        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>With a transient prompt (fish 4.1 and later) a Return first draws another prompt over the first one, with its mark, and only then runs the line. The first prompt stays the one that is known.</summary>
    [Fact]
    public async Task After_a_first_line_with_a_transient_prompt_fishs_prompt_is_known()
    {
        const string Transient = "set -g fish_transient_prompt 1\nfunction fish_prompt; contains -- --final-rendering $argv; and echo -n 'RAN> '; or echo -n 'READY> '; end\n";
        await using RealShell shell = new("fish", isUsual: true, config: Transient);
        await shell.Place(null, Token);

        for (int round = 0; round < 2; round++)
        {
            shell.Enter($"echo ro''und {round}");
            await shell.Until($"round {round}", Token);
            (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        }
    }

    /// <summary>fish 3 doesn't say that it leaves its prompt for one, as no command runs.</summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task A_return_on_an_empty_line_leaves_an_empty_prompt(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);

        shell.Enter(string.Empty);

        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// A command given while another runs: nothing says which prompt has taken it. That the shell is known again by the next line is a test with a process of its own: here nothing says when a shell rests.
    /// </summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task What_was_typed_ahead_leaves_no_known_prompt(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        shell.Enter(shell.Script("asks", "#!/bin/sh\necho it asks\nread answer\n"));
        await shell.Until("it asks", Token);

        shell.Enter("an answer");
        shell.Enter("echo typed ah''ead");
        await shell.Until("typed ahead\n" + RealShell.Prompt.TrimEnd(), Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>The user leaves less or vim, and presses Return at the empty prompt: fish 4 says of an empty line only that its prompt is back, whatever was typed into the program.</summary>
    [Theory]
    [InlineData("bash", "less", false)]
    [InlineData("bash", "vim", false)]
    [InlineData("fish", "less", false)]
    [InlineData("fish", "vim", false)]
    [InlineData("bash", "less", true)]
    [InlineData("bash", "vim", true)]
    [InlineData("fish", "less", true)]
    [InlineData("fish", "vim", true)]
    public async Task After_a_program_that_was_typed_into_an_empty_return_is_enough(string which, string program, bool isHasty)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        shell.Script("words", "it reads\n");
        shell.Enter(program == "less" ? "less words" : "vim -u NONE -i NONE -n words");
        await shell.Until(frame => frame.IsAlternate && TerminalHarness.Text(frame).Contains("it reads", StringComparison.Ordinal), Token);
        if (program == "less")
        {
            shell.Terminal.SendText("q");
        }
        else
        {
            shell.Enter(":q!");
        }

        await PromptIsDrawn(2);
        (await shell.PlaceNow(null, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        if (isHasty)
        {
            // Pressed while the shell still reads what it was sent, a Return isn't known to be alone on the line: it doesn't count, and does no harm to the next one.
            await shell.Return(rests: false, Token);
            await PromptIsDrawn(3);
            (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        }

        await shell.Return(rests: true, Token);

        (await shell.Place(T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        shell.HasRun.ShouldBeFalse();

        Task PromptIsDrawn(int count) => shell.Until(
            frame => !frame.IsAlternate && TerminalHarness.Text(frame).Split(RealShell.Prompt.TrimEnd()).Length - 1 == count && frame.Cursor?.Column == RealShell.Prompt.Length, Token);
    }

    /// <summary>In the shells themselves: a letter typed ahead in a program stands on the prompt after it. It is a line of the user's, and stays one until it has run.</summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task A_letter_typed_ahead_in_a_program_is_no_empty_line(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        NamedPipe.Make(shell.Gate);
        shell.Enter(shell.Script("waits", $"#!/bin/sh\nstty -echo\necho it waits\ncat {shell.Gate}\nstty echo\n"));
        await shell.Until("it waits", Token);
        shell.Terminal.SendText("q");
        await shell.Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, Token);
        await Task.Run(() => File.WriteAllText(shell.Gate, string.Empty), Token).WaitAsync(Patience.Limit, Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        await shell.Until(RealShell.Prompt + "q", Token);
        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);

        shell.Terminal.SendText("x");
        await shell.Until(RealShell.Prompt + "qx", Token);
        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        shell.HasRun.ShouldBeFalse();
    }

    /// <summary>Infosec, M-1: a line typed ahead without its Return stands on the prompt. With the cursor before it, the wheel must not make it forgotten.</summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task A_line_typed_ahead_is_not_forgotten_when_the_wheel_turns(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        NamedPipe.Make(shell.Gate);
        shell.Enter(shell.Script("waits", $"#!/bin/sh\nstty -echo\necho it waits\ncat {shell.Gate}\nstty echo\n"));
        await shell.Until("it waits", Token);
        shell.Terminal.SendText("touch ran");
        await shell.Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, Token);
        await Task.Run(() => File.WriteAllText(shell.Gate, string.Empty), Token).WaitAsync(Patience.Limit, Token);
        await shell.Until(RealShell.Prompt + "touch ran", Token);
        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Home));
        await shell.Until(frame => frame.Cursor is { } cursor && cursor.Column == RealShell.Prompt.Length, Token);

        shell.Terminal.SendWheel(-1, 0, 0, ShellModifiers.None);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>
    /// The review's fourth, in the shells themselves: a key's function that ends while a command and its Return wait. The function waits for a pipe, so the command is there before it ends, and the command
    /// waits for another, so it isn't over when the shell is asked.
    /// </summary>
    [Theory]
    [InlineData("bash", "a line of its own")]
    [InlineData("fish", "a line of its own")]
    [InlineData("fish", "the prompt anew")]
    public async Task A_command_typed_while_a_keys_function_runs_is_still_to_come(string which, string does)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        NamedPipe.Make(shell.Gate);
        string gate2 = shell.Gate + "2";
        NamedPipe.Make(gate2);
        string waits = shell.Script("waits", $"#!/bin/sh\nstty -echo\necho it waits\ncat {shell.Gate}\nstty echo\n");
        string last = shell.Script("last", $"#!/bin/sh\necho it has come\ncat {gate2}\n");
        shell.Enter(which == "bash" ? $"bind '\"\\C-g\":\"{waits}\\C-m\"'" : $"function f; {waits}; commandline -f {(does == "the prompt anew" ? "repaint" : "execute")}; end; bind \\cg f");
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        if (which == "fish" && does == "a line of its own")
        {
            shell.Terminal.SendText("echo o''wn");
            await shell.Until("o''wn", Token);
        }

        shell.Terminal.SendKey(ShellKey.Of("g", ShellModifiers.Control));
        await shell.Until("it waits", Token);
        shell.Enter(last);
        await shell.Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, Token);
        Task<ShellPlaceOutcome> placed = shell.Place(null, Token);
        await Task.Run(() => File.WriteAllText(shell.Gate, string.Empty), Token).WaitAsync(Patience.Limit, Token);
        await shell.Until("it has come", Token);

        (await shell.PlaceNow(null, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        placed.IsCompletedSuccessfully.ShouldBeTrue();
        (await placed).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        await Task.Run(() => File.WriteAllText(gate2, string.Empty), Token).WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A narrower window cuts off the prompt on the right until fish draws the next one, or for good when there is no room for it. A shell that nothing was given to yet is known all the same.</summary>
    [Theory]
    [InlineData(79)]
    [InlineData(70)]
    [InlineData(60)]
    [InlineData(10)]
    public async Task A_new_fish_with_a_prompt_on_the_right_is_known_after_the_window_is_made_narrower(int columns)
    {
        await using RealShell shell = new("fish", right: "main");
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        shell.Terminal.Resize(new ShellSize(columns, 24));
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);

        shell.Enter("true");
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// bash usually answers a Ctrl+C at its prompt with a new one. When it is busy it may only turn the marks on, and the old text is on its line still: the next key is put after it. Which of the two came
    /// only that key shows, so this holds for both: the line isn't taken for empty with the old text on it. Both orders, as bash prints them, are tests with a process of its own.
    /// </summary>
    [Fact]
    public async Task After_an_interrupt_bashs_line_is_not_empty_while_the_old_text_is_on_it()
    {
        await using RealShell shell = new("bash");
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        shell.Terminal.SendText("half");
        await shell.Until("half", Token);

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));
        await shell.Until(frame => frame.Cursor is { Column: 0 } or { Row: > 0 }, Token);
        ShellPlaceOutcome outcome = await shell.PlaceNow(null, Token);
        shell.Terminal.SendText(Mark);
        ShellFrame after = await shell.Until(frame => TerminalHarness.Text(frame).Contains(Mark, StringComparison.Ordinal), Token);

        if (TerminalHarness.Text(after).Contains("half" + Mark, StringComparison.Ordinal))
        {
            outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
        }

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>The same texts run once the user presses Return, so what the test above saw is a prompt that holds them.</summary>
    [Theory]
    [InlineData("bash", T)]
    [InlineData("bash", "echo a\n" + T)]
    [InlineData("fish", T)]
    [InlineData("fish", "echo a\n" + T)]
    public async Task The_users_own_return_runs_all_of_it(string which, string text)
    {
        await using RealShell shell = new(which);

        // Measured first, as Core does: that waits until the prompt is drawn, and a text alone doesn't.
        await shell.Measure(Token);
        (await shell.Place(text, Token)).ShouldBe(ShellPlaceOutcome.Passed);

        shell.Enter("; echo ra''n it");
        await shell.Until("ran it", Token);

        shell.HasRun.ShouldBeTrue();
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed, "its prompt is back");
    }

    /// <summary>With all of its own start-up, as the user has it. Older ones do there what the tests above need: fish 3 turns a paste's marks on in a script.</summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task It_works_in_a_shell_started_as_the_users_is(string which)
    {
        await using RealShell shell = new(which, isUsual: true);
        (await shell.Measure(Token)).ShouldBe(new ShellPlaced(ShellPlaceOutcome.Passed, 80 - RealShell.Prompt.Length));
        (await shell.PlaceNow("echo a\n" + T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        shell.Terminal.SendText(Mark);
        await shell.Until(Mark, Token);
        shell.HasRun.ShouldBeFalse();

        shell.Enter("; echo ra''n it");
        await shell.Until("ran it", Token);

        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed, "its prompt is back");
        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task A_paste_of_several_lines_waits_at_the_prompt(string which)
    {
        await using RealShell shell = new(which);
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);

        (await shell.Terminal.PasteAsync($"echo a\n{T}\u001b[201~\n{T}\n", Token)).ShouldBeOfType<ShellPasted>();
        shell.Terminal.SendText(Mark);
        await shell.Until(Mark, Token);

        shell.HasRun.ShouldBeFalse();
    }

    /// <summary>Infosec A-3: a program that asked for a paste's marks and was killed, and one after it that knows none.</summary>
    [Fact]
    public async Task A_program_after_one_that_was_killed_gets_no_lines_unasked()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);
        string killed = shell.Script("killed", "#!/bin/sh\nprintf '\\033[?2004hmarks'\nread x\nkill -9 $$\n");
        string next = shell.Script("next", "#!/bin/sh\necho next is up\nexec cat\n");
        shell.Enter($"{killed}; {next}");
        await shell.Until("marks", Token);
        (await shell.Terminal.PasteAsync("a\n", Token)).ShouldBeOfType<ShellPasted>();
        shell.Enter(string.Empty);
        await shell.Until("next is up", Token);

        (await shell.Terminal.PasteAsync("b\n", Token)).ShouldBeOfType<ShellPasteAsks>();
    }

    [Fact]
    public async Task Another_shell_inside_it_is_not_its_prompt()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);

        shell.Enter("PS1='NESTED> ' bash --norc --noprofile");
        await shell.Until("\nNESTED>", Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>fish in the place of bash has the terminal, a line editor and marks: only the program's file tells them apart.</summary>
    [Fact]
    public async Task A_shell_that_became_another_program_is_not_its_prompt()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);

        shell.Enter("exec fish --no-config -C \"function fish_prompt; echo -n 'OTHER> '; end\"");
        await shell.Until("\nOTHER>", Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>A stand-in for <c>ssh</c> and <c>tmux</c>: raw mode, its own prompt, and marks on.</summary>
    [Fact]
    public async Task A_program_with_a_prompt_of_its_own_is_not_the_shells()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);

        shell.Enter(shell.Script("remote", "#!/bin/sh\nstty raw -echo\nprintf '\\033[?2004hREMOTE> '\nexec cat\n"));
        await shell.Until("\nREMOTE>", Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    [Theory]
    [InlineData("read -s -p 'ASKS> ' secret")]
    [InlineData("read -p 'ASKS> ' line")]
    public async Task A_question_of_the_shells_own_is_not_its_prompt(string command)
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);

        shell.Enter(command);
        await shell.Until("\nASKS>", Token);

        (await shell.PlaceNow(T, Token)).ShouldNotBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>
    /// E-9: the shell's own line editor, in its own process and with marks, but asking for something else than a command. Only what it says there tells it from the prompt.
    /// </summary>
    [Theory]
    [InlineData("bash", "echo \\", "\n>")]
    [InlineData("bash", "echo \"open", "\n>")]
    [InlineData("bash", "cat <<EOF", "\n>")]
    [InlineData("bash", "for one in 1 2; do", "\n>")]
    [InlineData("bash", "read -e -i given line", "\ngiven")]
    [InlineData("bash", "read -e -p 'ASKS> ' line", "\nASKS>")]
    [InlineData("fish", "read", "\nread>")]
    [InlineData("fish", "read -P 'ASKS> ' line", "\nASKS>")]
    [InlineData("fish", "echo \"open", null)]
    [InlineData("fish", "echo \\", null)]
    public async Task Another_question_of_the_shells_own_line_editor_is_not_its_prompt(string which, string command, string? asks)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        shell.Enter(command);
        if (asks is not null)
        {
            await shell.Until(asks, Token);
        }
        else
        {
            // fish says nothing: it goes on with the line on the next row.
            await shell.Until(frame => frame.Cursor is { Row: 1 }, Token);
        }

        (await shell.Terminal.PlaceAsync(new ShellPlacing(T, RealShell.Id(shell.Folder), null), Token)).Outcome.ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>Its own prompt, also one of two rows, is known again after each command.</summary>
    [Theory]
    [InlineData("bash", null)]
    [InlineData("bash", "a row above\\n$ ")]
    [InlineData("fish", null)]
    [InlineData("fish", "'a row above\\n$ '")]
    public async Task Its_own_prompt_is_known_again(string which, string? prompt)
    {
        await using RealShell shell = new(which, prompt: prompt);
        await shell.Place(null, Token);

        for (int round = 0; round < 3; round++)
        {
            shell.Enter($"echo ro''und {round}");
            await shell.Until($"round {round}", Token);
            (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        }

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }

    /// <summary>A prompt that says something new, on any of its rows, is another; and one that could be bash's own question after a line that isn't whole is never known again.</summary>
    [Theory]
    [InlineData("bash", "$? $ ", "\n1 $")]
    [InlineData("bash", "$?\\n$ ", "\n1\n$")]
    [InlineData("bash", "> ", "said\n>")]
    [InlineData("fish", "$status' $ '", "\n1 $")]
    [InlineData("fish", "$status'\\n$ '", "\n1\n$")]
    [InlineData("fish", "'> '", "said\n>")]
    public async Task A_prompt_that_changed_or_could_be_another_is_not_known_again(string which, string prompt, string later)
    {
        await using RealShell shell = new(which, prompt: prompt);
        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed, "a new shell, opened for the command");

        shell.Enter("echo sa''id; false");
        await shell.Until(later, Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task Half_a_line_is_no_empty_prompt(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);

        shell.Terminal.SendText("rm -r ");

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task Another_folder_is_not_the_commands(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        Directory.CreateDirectory(Path.Combine(shell.Folder, "inside"));

        shell.Enter("cd inside; echo mo''ved");
        await shell.Until("moved", Token);
        ShellPlaced there = await shell.Terminal.PlaceAsync(new ShellPlacing(null, RealShell.Id(Path.Combine(shell.Folder, "inside")), TimeSpan.FromSeconds(60)), Token);
        there.Outcome.ShouldBe(ShellPlaceOutcome.Passed);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    [Fact]
    public async Task In_vi_mode_the_text_is_put_in_and_not_run()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);
        shell.Enter("set -o vi");

        (await shell.Place(T, Token)).ShouldBe(ShellPlaceOutcome.Passed);
        shell.Terminal.SendText(Mark);
        await shell.Until(T + Mark, Token);
        shell.HasRun.ShouldBeFalse();
    }

    [Fact]
    public async Task While_its_history_is_searched_it_is_no_empty_prompt()
    {
        await using RealShell shell = new("bash");
        await shell.Place(null, Token);

        shell.Terminal.SendKey(ShellKey.Of("r", ShellModifiers.Control));
        await shell.Until("i-search", Token);

        (await shell.PlaceNow(T, Token)).ShouldBe(ShellPlaceOutcome.NotAtPrompt);
    }

    /// <summary>The Return is still on its way: everything else says that it is at its prompt.</summary>
    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task Just_after_a_return_it_is_not_at_its_prompt(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        shell.Terminal.SendText("cat");
        await shell.Until("cat", Token);

        shell.Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));

        (await shell.PlaceNow(T, Token)).ShouldNotBe(ShellPlaceOutcome.Passed);
    }

    [Theory]
    [InlineData("bash")]
    [InlineData("fish")]
    public async Task An_interrupt_stops_a_flood(string which)
    {
        await using RealShell shell = new(which);
        await shell.Place(null, Token);
        shell.Enter("yes flood");
        await shell.Until("flood\nflood\nflood", Token);

        shell.Terminal.SendKey(ShellKey.Of("c", ShellModifiers.Control));

        (await shell.Place(null, Token)).ShouldBe(ShellPlaceOutcome.Passed);
    }
}
