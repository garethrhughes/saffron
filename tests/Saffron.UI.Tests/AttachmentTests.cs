using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0044, AC-14 to AC-17: terminal lines on the composer and in a sent message.</summary>
public sealed class AttachmentTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);

    private readonly Harness _harness = new();
    private readonly ThreadMemory _memory = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadHeader Header(ThreadState state) =>
        new(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: false);

    private static ToolCallItem Ended(string command = "npm test -- providers") => new(1, "run", ToolKind.Command, command, ToolCallStatus.Failed, null)
    {
        Run = new CommandRun(command, CommandState.Exited, 1, CommandActor.Agent, "developer"),
    };

    private async Task<ThreadViewModel> CreateAsync(FailureCard? failure = null, RoundsCard? rounds = null, GateCard? gate = null, ComposerState? composer = null, string ran = "npm test -- providers", ThreadMemory? memory = null)
    {
        _harness.World.Threads.AddThread(Header(failure is null ? ThreadState.Done : ThreadState.Failed), [Ended(ran)], composer ?? Free, failure: failure, rounds: rounds, gate: gate);
        ThreadViewModel thread = new(_harness.Services, Id, memory: memory ?? _memory);
        thread.Activate();
        await _harness.Ui.Until(() => thread.Rows.Count > 0);
        return thread;
    }

    private void Attach(ThreadViewModel thread, params string[] lines) => _harness.Ui.Run(() =>
    {
        thread.Composer.Attach(new MessageAttachment("npm test -- providers", string.Join('\n', lines))).ShouldBeTrue();
        return 0;
    });

    private Task SubmitAsync(ThreadViewModel thread) => _harness.Ui.Run(thread.Composer.SubmitAsync);

    [Fact]
    public async Task Send_selection_puts_a_chip_on_the_composer_and_sends_nothing()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["PASS", "FAIL", "  expected", "  received"], Truncated: false);
        ThreadViewModel thread = await CreateAsync();
        List<TerminalFocus> focus = [];
        thread.Terminal.FocusMoves += focus.Add;
        _harness.Ui.Run(() => { thread.Terminal.Open(); return 0; });
        await _harness.Ui.Until(() => thread.Terminal.Selected!.Output.HasLines);

        _harness.Ui.Run(() =>
        {
            thread.Terminal.Press(1, extends: false);
            thread.Terminal.DragTo(3);
            thread.Terminal.SendSelection();
            return 0;
        });

        AttachmentChip chip = thread.Composer.Attachments.ShouldHaveSingleItem();
        chip.Command.ShouldBe("npm test -- providers");
        chip.Lines.ShouldBe("3 lines from the terminal");
        _memory.Attachments.Single().Text.ShouldBe("FAIL\n  expected\n  received");
        focus.ShouldBe([TerminalFocus.Composer]);
        thread.Terminal.HasSelection.ShouldBeFalse();
        _harness.World.Threads.Sends.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_chip_alone_can_be_sent_and_goes_once_it_is_taken()
    {
        ThreadViewModel thread = await CreateAsync();
        thread.Composer.CanSubmit.ShouldBeFalse();
        Attach(thread, "FAIL");
        thread.Composer.CanSubmit.ShouldBeTrue();

        await SubmitAsync(thread);
        await _harness.Ui.Until(() => !thread.Composer.HasAttachments);

        SendCall sent = _harness.World.Threads.Sends.ShouldHaveSingleItem();
        sent.Text.ShouldBeEmpty();
        sent.Attachments.Single().Text.ShouldBe("FAIL");
        _memory.Attachments.ShouldBeEmpty();
        await _harness.Ui.Until(() => thread.Rows.Rows.OfType<UserMessageRow>().Any());
        thread.Rows.Rows.OfType<UserMessageRow>().Single().Attachments.Single().AccessibleName.ShouldBe("npm test -- providers, 1 line from the terminal");
    }

    [Fact]
    public async Task The_sixth_chip_and_too_much_text_are_refused_in_words_and_nothing_is_cut()
    {
        ThreadViewModel thread = await CreateAsync();
        List<string> said = [];
        thread.Announced += said.Add;
        _harness.Ui.Run(() =>
        {
            thread.Composer.Attach(new MessageAttachment("a", new string('x', MessageAttachments.MostCharacters))).ShouldBeFalse();
            return 0;
        });
        thread.Composer.AttachmentProblem.ShouldBe(TerminalSentences.TooLongAttachments);
        for (int index = 0; index < MessageAttachments.Most; index++)
        {
            Attach(thread, "x");
        }

        thread.Composer.HasAttachmentProblem.ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.Attach(new MessageAttachment("a", "x"))).ShouldBeFalse();

        thread.Composer.AttachmentProblem.ShouldBe(TerminalSentences.TooManyAttachments);
        thread.Composer.Attachments.Count.ShouldBe(MessageAttachments.Most);
        _harness.Ui.Run(() => { thread.Composer.Attachments[0].RemoveCommand.Execute(null); return 0; });
        thread.Composer.HasAttachmentProblem.ShouldBeFalse();
        thread.Composer.Attachments.Count.ShouldBe(MessageAttachments.Most - 1);
    }

    /// <summary>What goes is what was printed, character for character: the engine refuses anything it didn't clean itself.</summary>
    [Fact]
    public async Task The_lines_and_the_command_are_attached_unchanged()
    {
        string[] lines = ["  \\u{200B}lead", string.Empty, "tail   ", "a\tb"];
        const string command = "cat a \\\n  b ";
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(lines, Truncated: false) { Styled = [.. lines.Select(line => new StyledLine(line, []))] };
        ThreadViewModel thread = await CreateAsync(ran: command);
        _harness.Ui.Run(() => { thread.Terminal.Open(); return 0; });
        await _harness.Ui.Until(() => thread.Terminal.Selected!.Output.HasLines);

        _harness.Ui.Run(() => { thread.Terminal.SelectAll(); thread.Terminal.SendSelection(); return 0; });

        _memory.Attachments.ShouldHaveSingleItem().ShouldBe(new MessageAttachment(command, string.Join('\n', lines)));
    }

    /// <summary>A command cut at 64 Ki characters takes the whole room of a message by itself: its lines are refused in words, and stay selected.</summary>
    [Fact]
    public async Task Lines_of_a_command_that_was_cut_for_its_length_are_refused_in_words()
    {
        string command = new string('x', MessageAttachments.MostCharacters) + "…1,234 more characters";
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a"], Truncated: false) { Styled = [new StyledLine("a", [])] };
        ThreadViewModel thread = await CreateAsync(ran: command);
        _harness.Ui.Run(() => { thread.Terminal.Open(); return 0; });
        await _harness.Ui.Until(() => thread.Terminal.Selected!.Output.HasLines);

        _harness.Ui.Run(() => { thread.Terminal.SelectAll(); thread.Terminal.SendSelection(); return 0; });

        thread.Composer.AttachmentProblem.ShouldBe(TerminalSentences.TooLongAttachments);
        thread.Composer.HasAttachments.ShouldBeFalse();
        thread.Terminal.HasSelection.ShouldBeTrue();
    }

    [Fact]
    public async Task A_refused_send_keeps_the_chips()
    {
        ThreadViewModel thread = await CreateAsync();
        Attach(thread, "FAIL");
        _harness.World.Threads.NextAnswerBlock = SendBlock.NotSaved;

        await SubmitAsync(thread);
        await _harness.Ui.Until(() => thread.Composer.Block == SendBlock.NotSaved);

        thread.Composer.Attachments.Count.ShouldBe(1);
        _memory.Attachments.Count.ShouldBe(1);
    }

    /// <summary>Chips are the thread's they were made in: another thread's composer has none of them, and sends none.</summary>
    [Fact]
    public async Task A_chip_stays_in_its_own_thread()
    {
        ThreadMemories memories = new();
        ThreadId other = new("t2");
        ThreadViewModel thread = await CreateAsync(memory: memories.Of(Id));
        Attach(thread, "FAIL");
        thread.Dispose();
        _harness.World.Threads.AddThread(Header(ThreadState.Done) with { Id = other }, [Ended()], Free);

        ThreadViewModel next = new(_harness.Services, other, memory: memories.Of(other));
        next.Activate();
        await _harness.Ui.Until(() => next.Rows.Count > 0);
        next.Composer.HasAttachments.ShouldBeFalse();
        next.Composer.Text = "Hello";
        await SubmitAsync(next);
        await _harness.Ui.Until(() => _harness.World.Threads.Sends.Count == 1);

        _harness.World.Threads.Sends.Single().Attachments.ShouldBeEmpty();
        memories.Of(Id).Attachments.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Another_thread_and_back_leaves_the_chips()
    {
        ThreadViewModel thread = await CreateAsync();
        Attach(thread, "FAIL");
        thread.Dispose();

        ThreadViewModel again = new(_harness.Services, Id, memory: _memory);

        again.Composer.Attachments.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_deny_takes_the_words_alone_and_the_chips_wait()
    {
        ThreadViewModel thread = await CreateAsync(composer: new ComposerState(SendBlock.AwaitingApproval, []));
        Attach(thread, "FAIL");

        thread.Composer.CanSubmit.ShouldBeFalse();
        thread.Composer.AttachmentsToSend.ShouldBeEmpty();
        thread.Composer.Text = "Use pnpm";

        thread.Composer.CanSubmit.ShouldBeTrue();
        thread.Composer.HasAttachments.ShouldBeTrue();
    }

    [Fact]
    public async Task At_a_gate_that_takes_changes_a_chip_alone_does_not_enable_send()
    {
        ThreadViewModel thread = await CreateAsync(gate: new GateCard(5, "sign-off", [], [GateAnswers.Accept, GateAnswers.Revise]));
        Attach(thread, "FAIL");

        thread.Composer.IsGateNote.ShouldBeTrue();
        thread.Composer.CanSubmit.ShouldBeFalse();
    }

    [Fact]
    public async Task Retry_takes_the_chips_from_the_card_and_from_send()
    {
        ThreadViewModel thread = await CreateAsync(failure: new FailureCard(RunErrorKind.ProviderError, CanRetry: true, null, 0));
        Attach(thread, "FAIL");

        await _harness.Ui.Run(thread.RetryFromCardAsync);
        await _harness.Ui.Until(() => !thread.Composer.HasAttachments);

        _harness.World.Threads.RetryAttachments.ShouldHaveSingleItem().Single().Text.ShouldBe("FAIL");
    }

    /// <summary>A Retry of a workflow's own step reaches no agent: the chips wait for a message, and don't enable Send.</summary>
    [Theory]
    [InlineData(SendBlock.RetryOwnStep)]
    [InlineData(SendBlock.RunOwnStepAgain)]
    public async Task Retry_of_a_workflows_own_step_leaves_the_chips(SendBlock block)
    {
        ThreadViewModel thread = await CreateAsync(failure: new FailureCard(RunErrorKind.RunFailed, CanRetry: true, null, 0));
        _harness.Ui.Run(() => { thread.Apply(new ThreadDeltaBatch([new ComposerChanged(new ComposerState(block, []))])); return 0; });
        Attach(thread, "FAIL");

        thread.Composer.CanSubmit.ShouldBeFalse();
        await _harness.Ui.Run(thread.RetryFromCardAsync);

        _harness.World.Threads.Retries.ShouldHaveSingleItem();
        thread.Composer.HasAttachments.ShouldBeTrue();
        _harness.World.Threads.RetryAttachments.SelectMany(sent => sent).ShouldBeEmpty();
    }

    [Fact]
    public async Task One_more_round_takes_the_chips_and_stop_does_not()
    {
        ThreadViewModel thread = await CreateAsync(rounds: new RoundsCard(5, 3, "reviewer"));
        Attach(thread, "FAIL");

        await SubmitAsync(thread);
        await _harness.Ui.Until(() => _harness.World.Threads.RoundsAttachments.Count == 1);

        _harness.World.Threads.RoundsAttachments[0].Single().Text.ShouldBe("FAIL");
    }

    [Fact]
    public async Task A_sent_chip_opens_its_text_and_a_damaged_one_says_so()
    {
        ThreadViewModel thread = await CreateAsync();
        _harness.World.Threads.AttachmentTexts[(Id, 9, 0)] = "FAIL\nexpected";
        _harness.Ui.Run(() =>
        {
            thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new UserMessageItem(9, "Fix these")
            {
                Attachments = [new SentAttachment("npm test", 2), new SentAttachment(string.Empty, 0, IsReadable: false)],
            }])]));
            return 0;
        });
        IReadOnlyList<SentAttachmentChip> chips = thread.Rows.Rows.OfType<UserMessageRow>().Single().Attachments;
        chips[1].OpenCommand.CanExecute(null).ShouldBeFalse();
        chips[1].AccessibleName.ShouldBe("An attachment that can't be read");

        _harness.Ui.Run(() => { chips[0].OpenCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        _harness.Dialogs.Current!.Title.ShouldBe("npm test");
        _harness.Dialogs.Current.File!.Lines.Select(line => line.Text).ShouldBe(["FAIL", "expected"]);
    }
}
