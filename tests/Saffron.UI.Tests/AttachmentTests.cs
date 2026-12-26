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
    public async Task One_more_round_sends_the_chips_and_takes_them_off()
    {
        ThreadViewModel thread = await CreateAsync(rounds: new RoundsCard(5, 3, "reviewer"));
        Attach(thread, "FAIL");

        await SubmitAsync(thread);
        await _harness.Ui.Until(() => !thread.Composer.HasAttachments);

        _harness.World.Threads.RoundsAttachments.ShouldHaveSingleItem().Single().Text.ShouldBe("FAIL");
        _memory.Attachments.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(RoundsAnswer.Stop)]
    [InlineData(RoundsAnswer.Accept)]
    public async Task Another_answer_at_the_rounds_card_leaves_the_chips(RoundsAnswer answer)
    {
        ThreadViewModel thread = await CreateAsync(rounds: new RoundsCard(5, 3, "reviewer"));
        Attach(thread, "FAIL");
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();

        await _harness.Ui.Run(() => card.Buttons.Single(button => button.Word == answer.ToString()).Command.ExecuteAsync(null));

        _harness.World.Threads.RoundsAnswers.ShouldHaveSingleItem().Answer.ShouldBe(answer);
        _harness.World.Threads.RoundsAttachments.SelectMany(sent => sent).ShouldBeEmpty();
        thread.Composer.HasAttachments.ShouldBeTrue();
    }

    [Fact]
    public async Task A_refused_retry_keeps_the_chips()
    {
        ThreadViewModel thread = await CreateAsync(failure: new FailureCard(RunErrorKind.ProviderError, CanRetry: true, null, 0));
        Attach(thread, "FAIL");
        _harness.World.Threads.RetryResult = SendBlock.NotSaved;

        await _harness.Ui.Run(thread.RetryFromCardAsync);
        await _harness.Ui.Until(() => thread.Composer.Block == SendBlock.NotSaved);

        thread.Composer.HasAttachments.ShouldBeTrue();
        _memory.Attachments.Count.ShouldBe(1);
    }

    private static readonly ArgumentException Refused = new("A step Saffron runs itself takes no attachments.");

    /// <summary>The engine can still find that it can't take what is sent: then nothing went, everything stays, and the user is told.</summary>
    [Fact]
    public async Task What_the_engine_cannot_take_stays_and_the_user_is_told()
    {
        ThreadViewModel thread = await CreateAsync();
        List<string> said = [];
        thread.Announced += said.Add;
        Attach(thread, "FAIL");
        thread.Composer.Text = "Fix it";
        _harness.World.Threads.Thrown = Refused;

        await SubmitAsync(thread);
        await _harness.Ui.Until(() => thread.Composer.HasAttachmentProblem);

        thread.Composer.AttachmentProblem.ShouldBe(TerminalSentences.NotSent);
        said.ShouldBe([TerminalSentences.NotSent]);
        (thread.Composer.Text, thread.Composer.Attachments.Count, thread.Composer.CanSubmit).ShouldBe(("Fix it", 1, true));
    }

    [Fact]
    public async Task A_retry_the_engine_cannot_take_keeps_its_words_and_chips_and_says_so()
    {
        ThreadViewModel thread = await CreateAsync(failure: new FailureCard(RunErrorKind.ProviderError, CanRetry: true, null, 0));
        Attach(thread, "FAIL");
        _harness.World.Threads.Thrown = Refused;

        await _harness.Ui.Run(thread.RetryFromCardAsync);
        await _harness.Ui.Until(() => thread.Composer.HasAttachmentProblem);

        thread.Composer.AttachmentProblem.ShouldBe(TerminalSentences.NotSent);
        thread.Composer.HasAttachments.ShouldBeTrue();
    }

    [Fact]
    public async Task One_more_round_the_engine_cannot_take_gives_the_card_back_and_says_so()
    {
        ThreadViewModel thread = await CreateAsync(rounds: new RoundsCard(5, 3, "reviewer"));
        Attach(thread, "FAIL");
        _harness.World.Threads.Thrown = Refused;

        await SubmitAsync(thread);
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        await _harness.Ui.Until(() => card.HasProblem);

        (card.Problem, card.IsPending, thread.Composer.HasAttachments).ShouldBe((TerminalSentences.NotSent, true, true));
    }

    /// <summary>
    /// A step Saffron runs itself takes no lines, whatever stands in the way of it: its folder is gone, so the thread is blocked for that, and the card's
    /// Retry must still not hand the engine a chip.
    /// </summary>
    [Theory]
    [InlineData(true, SendBlock.ProjectMissing)]
    [InlineData(true, SendBlock.NotSaved)]
    [InlineData(true, SendBlock.None)]
    [InlineData(false, SendBlock.None)]
    public async Task Retry_at_a_step_saffron_runs_itself_sends_no_chip_whatever_blocks_it(bool own, SendBlock block)
    {
        ThreadViewModel thread = await CreateAsync(failure: new FailureCard(RunErrorKind.StorageFailed, CanRetry: true, null, 0));
        _harness.Ui.Run(() => { thread.Apply(new ThreadDeltaBatch([new ComposerChanged(new ComposerState(block, []) { RetriesOwnStep = own })])); return 0; });
        Attach(thread, "FAIL");

        await _harness.Ui.Run(thread.RetryFromCardAsync);

        _harness.World.Threads.RetryAttachments.ShouldHaveSingleItem().Count.ShouldBe(own ? 0 : 1);
    }

    /// <summary>The step a workflow is at is the last one that ran, a failing check where the rounds ran out: One more round begins with an agent, which gets the lines.</summary>
    [Fact]
    public async Task One_more_round_sends_a_chip_alone_also_when_the_last_step_was_a_check()
    {
        StageRow step = new("s1", StageKind.Run, "check", "check", 1, Round: null, StageMark.Failed, RightLabel: null);
        _harness.World.Stages.Publish(Id, new StagesView(IsWorkflow: true, [], Loop: null, [new StageSection(StageSectionKind.Steps, null, [], null, [step])], step.Key, Finished: false, ReportPath: null));
        ThreadViewModel thread = await CreateAsync(rounds: new RoundsCard(5, 3, "reviewer"));
        await _harness.Ui.Until(() => thread.Strip.IsShown);
        Attach(thread, "FAIL");

        thread.Composer.CanSubmit.ShouldBeTrue();
        await SubmitAsync(thread);

        _harness.World.Threads.RoundsAttachments.ShouldHaveSingleItem().Single().Text.ShouldBe("FAIL");
    }

    /// <summary>The message was taken while the user was in another thread: the composer they came back to doesn't show, or send again, what went.</summary>
    [Fact]
    public async Task What_was_sent_leaves_the_composer_the_user_came_back_to()
    {
        ThreadViewModel thread = await CreateAsync();
        Attach(thread, "FAIL");
        IReadOnlyList<MessageAttachment> sent = thread.Composer.AttachmentsToSend;
        thread.Dispose();
        ThreadViewModel again = new(_harness.Services, Id, memory: _memory);
        again.Composer.HasAttachments.ShouldBeTrue();

        thread.Composer.RemoveAttachments(sent);

        again.Composer.HasAttachments.ShouldBeFalse();
        again.Composer.CanSubmit.ShouldBeFalse();
    }

    /// <summary>A thread left behind follows its attachments no longer: they are kept with the draft and live on, and would keep it alive and drawing.</summary>
    [Fact]
    public async Task A_thread_that_was_left_follows_its_attachments_no_longer()
    {
        ThreadViewModel thread = await CreateAsync();
        Attach(thread, "FAIL");
        thread.Dispose();

        _harness.Ui.Run(() => { _memory.Attachments.Clear(); return 0; });

        thread.Composer.Attachments.Count.ShouldBe(1);
    }

    /// <summary>Enter held on "Send selection to thread" puts the keyboard on the message, where the key goes on repeating: only a press of its own sends (infosec M-2).</summary>
    [Fact]
    public async Task A_held_enter_sends_nothing_and_a_new_press_does()
    {
        ThreadViewModel thread = await CreateAsync();
        Attach(thread, "FAIL");

        _harness.Keyboard.IsRepeat = true;
        _harness.Ui.Run(() => thread.Composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Composer.HandleKey(ComposerViewModel.PrimaryEnter)).ShouldBeTrue();
        thread.Composer.IsSubmitting.ShouldBeFalse();
        _harness.World.Threads.Sends.ShouldBeEmpty();

        _harness.Keyboard.IsRepeat = false;
        _harness.Ui.Run(() => thread.Composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();
        await _harness.Ui.Until(() => !thread.Composer.HasAttachments);
        _harness.World.Threads.Sends.Count.ShouldBe(1);
    }

    [Fact]
    public void A_long_command_on_a_tooltip_is_cut_to_a_few_lines_and_says_how_much_is_left_out()
    {
        string many = string.Join('\n', Enumerable.Range(1, 100).Select(line => $"line {line}"));
        foreach (string command in new[] { many, new string('x', 65536) })
        {
            foreach (string tooltip in new[]
            {
                new AttachmentChip(new MessageAttachment(command, "a"), new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })).Tooltip,
                new SentAttachmentChip(new SentAttachment(command, 1), 0, (_, _) => { }).Tooltip,
            })
            {
                tooltip.Split('\n').Length.ShouldBeLessThanOrEqualTo(TerminalSentences.TooltipLines);
                tooltip.Length.ShouldBeLessThan(TerminalSentences.TooltipCharacters + 40);
                tooltip.ShouldEndWith("more characters");
            }
        }

        TerminalSentences.Tooltip("npm test \\\n  --watch").ShouldBe("npm test \\\n  --watch");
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
