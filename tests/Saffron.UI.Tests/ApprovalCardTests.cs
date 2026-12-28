using Saffron.Contracts.Fakes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The approval card, the composer while a request waits, and the announcement (feature 0003, sections 6.2 and
/// 6.3). AC-1's and AC-4's view-model parts.
/// </summary>
public sealed class ApprovalCardTests : IDisposable
{
    private const string Install = "npm install --save-dev msw";
    private const string Reason = "It adds a dev dependency so the contract tests can fake a provider that stalls.";
    private const string Rule = "Every command asks first in this thread.";

    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Waiting = new(SendBlock.AwaitingApproval, []);
    private static readonly ThreadHeader NeedsYou = new(Id, "Stall", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Approval, CanPause: true);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ApprovalCard Card(
        long requestSeq = 5, ApprovalOfferKind offer = ApprovalOfferKind.Exact, string? reason = Reason, int more = 0, string input = Install) =>
        new(requestSeq, CallSeq: 4, "Bash", ToolKind.Command, input, reason, Rule, offer, OfferLabel: null, more);

    [Fact]
    public void A_workflows_run_step_names_the_workflow_in_the_cards_title_and_an_agents_call_does_not()
    {
        // Feature 0016, section 6: "<workflow> wants to run a command" (PLACEHOLDER, DQ-168).
        ApprovalCardRow step = new(Card() with { Workflow = "Build with review" }, (_, _) => System.Threading.Tasks.Task.CompletedTask, new TestKeyboard());
        ApprovalCardRow agent = new(Card(), (_, _) => System.Threading.Tasks.Task.CompletedTask, new TestKeyboard());

        (step.Title, step.AccessibleName).ShouldBe(("Build with review wants to run a command", "Build with review wants to run a command"));
        agent.Title.ShouldBe(RunSentences.ApprovalTitle);
    }

    [Theory]
    [InlineData(ProjectCommandOrigin.Repository, "check · From this project's .saffron/commands.yml")]
    [InlineData(ProjectCommandOrigin.Detected, "check · Detected by Saffron")]
    [InlineData(ProjectCommandOrigin.Agent, "check · Named by an agent")]
    [InlineData(ProjectCommandOrigin.User, "check · Yours, from Settings")]
    public void A_project_commands_card_says_which_source_it_came_from(ProjectCommandOrigin origin, string sentence)
    {
        // Feature 0034, AC-9: one sentence per source (PLACEHOLDER words, DQ-238), for a run step and an agent's call alike.
        ApprovalCardRow step = new(Card() with { Source = new RunCommandSource("check", AgentOrigin.Project) { Origin = origin } }, (_, _) => System.Threading.Tasks.Task.CompletedTask, new TestKeyboard());

        (step.HasSource, step.SourceSentence).ShouldBe((true, sentence));
    }

    [Theory]
    [InlineData("check", AgentOrigin.EveryProject, "check · From this project's .saffron/commands.yml")]
    [InlineData(null, AgentOrigin.Project, "From the workflow file in this project.")]
    [InlineData(null, AgentOrigin.EveryProject, "From the workflow file in ~/" + AppIdentity.GlobalFolderName + ".")]
    [InlineData(null, AgentOrigin.Saffron, "From Saffron's own workflow file.")]
    public void A_run_steps_card_names_where_its_command_came_from(string? command, AgentOrigin from, string sentence)
    {
        // Infosec L-1 (final review): PLACEHOLDER words, DQ-187.
        ApprovalCardRow step = new(Card() with { Workflow = "Build with review", Source = new RunCommandSource(command, from) }, (_, _) => System.Threading.Tasks.Task.CompletedTask, new TestKeyboard());

        (step.HasSource, step.SourceSentence).ShouldBe((true, sentence));
    }

    [Fact]
    public void An_agents_card_names_no_source()
    {
        ApprovalCardRow agent = new(Card(), (_, _) => System.Threading.Tasks.Task.CompletedTask, new TestKeyboard());

        (agent.HasSource, agent.SourceSentence).ShouldBe((false, string.Empty));
    }

    private static ThreadItem[] Items() =>
    [
        new UserMessageItem(1, "Add a contract test."),
        new ToolCallItem(3, "Read", ToolKind.File, "package.json", ToolCallStatus.Succeeded, null),
        new ToolCallItem(4, "Bash", ToolKind.Command, Install, ToolCallStatus.WaitingForYou, null),
    ];

    /// <summary>A thread the fake service knows, waiting on <paramref name="card"/>, shown from a reset as the engine would send it.</summary>
    private ThreadViewModel Shown(ApprovalCard? card)
    {
        ThreadItem[] items = Items();
        _harness.World.Threads.AddThread(NeedsYou, items, Waiting, waiting: card is null ? null : [card]);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(NeedsYou, items, 1, HasOlder: false, Waiting, Approval: card)))));
        return thread;
    }

    private static ApprovalCardRow CardRow(ThreadViewModel thread) => thread.Rows.Rows.OfType<ApprovalCardRow>().Single();

    private IReadOnlyList<AnswerCall> Answers => _harness.World.Threads.Answers;

    [Fact]
    public void The_card_shows_tool_input_reason_and_the_rule_on_its_own_line()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        ApprovalCardRow card = _harness.Ui.Run(() => thread.Rows[^1].ShouldBeOfType<ApprovalCardRow>());
        _harness.Ui.Run(() => card.Title).ShouldBe("The agent wants to run a command");
        _harness.Ui.Run(() => card.Command).ShouldBe(Install);
        _harness.Ui.Run(() => card.Body).ShouldBe(Reason);
        _harness.Ui.Run(() => card.HasBody).ShouldBeTrue();
        _harness.Ui.Run(() => card.RuleSentence).ShouldBe(Rule);
    }

    [Fact]
    public void With_no_reason_there_is_no_body_and_the_rule_line_stays()
    {
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(reason: null))));

        _harness.Ui.Run(() => card.HasBody).ShouldBeFalse();
        _harness.Ui.Run(() => card.RuleSentence).ShouldBe(Rule);
    }

    [Fact]
    public void The_command_is_shown_exactly_as_given_never_shortened()
    {
        string longCommand = string.Concat(Enumerable.Repeat("echo part && ", 40)) + "echo \\u{202E}end";

        CardRow(Shown(Card(input: longCommand))).Command.ShouldBe(longCommand);
    }

    [Fact]
    public void The_cards_names_for_assistive_technology_are_its_title_and_the_command()
    {
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        _harness.Ui.Run(() => card.AccessibleName).ShouldBe("The agent wants to run a command");
        _harness.Ui.Run(() => card.CommandName).ShouldBe($"Command: {Install}");
    }

    [Fact]
    public void Always_allow_is_always_the_exact_command()
    {
        // DQ-37/47: the button reads "Always allow this exact command".
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        _harness.Ui.Run(() => card.OffersAlwaysAllow).ShouldBeTrue();
        _harness.Ui.Run(() => card.AlwaysAllowLabel).ShouldBe("Always allow this exact command");
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Allow once", "Always allow this exact command", "Deny"]);
    }

    [Fact]
    public void A_project_command_offers_allow_for_this_thread_beside_allow_once()
    {
        // Feature 0023, AC-11 (DQ-230).
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(offer: ApprovalOfferKind.ForThread))));

        _harness.Ui.Run(() => (card.OffersAlwaysAllow, card.OffersForThread)).ShouldBe((true, true));
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Allow once", "Allow for this thread", "Deny"]);
    }

    [Fact]
    public void With_no_offer_always_allow_is_not_drawn()
    {
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(offer: ApprovalOfferKind.None))));

        _harness.Ui.Run(() => card.OffersAlwaysAllow).ShouldBeFalse();
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Allow once", "Deny"]);
        _harness.Ui.Run(() => card.AlwaysAllowCommand.CanExecute(null)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, "The agent is paused")]
    [InlineData(1, "1 more waiting")]
    [InlineData(3, "3 more waiting")]
    public void Requests_queued_behind_this_one_take_the_paused_texts_place(int more, string text)
    {
        // DQ-38: "1 more waiting" in the place of "is paused", at the right of the buttons.
        CardRow(Shown(Card(more: more))).FillerText.ShouldBe(text);
    }

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce)]
    [InlineData(ApprovalAnswer.AlwaysAllow)]
    [InlineData(ApprovalAnswer.Deny)]
    public async Task The_pressed_button_is_remembered_for_its_spinner(ApprovalAnswer answer)
    {
        // DQ-46: the pressed button shows a spinner before its label until the card goes.
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));
        _harness.Ui.Run(() => card.Pressed).ShouldBeNull();

        await (answer switch
        {
            ApprovalAnswer.AllowOnce => card.AllowOnceCommand,
            ApprovalAnswer.AlwaysAllow => card.AlwaysAllowCommand,
            _ => card.DenyCommand,
        }).ExecuteAsync(null);

        _harness.Ui.Run(() => card.Pressed).ShouldBe(answer);
    }

    [Fact]
    public async Task Send_while_waiting_shows_the_spinner_on_deny()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        _harness.Ui.Post(() => thread.Composer.Text = "Write the fake by hand");

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        _harness.Ui.Run(() => CardRow(thread).Pressed).ShouldBe(ApprovalAnswer.Deny);
    }

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce)]
    [InlineData(ApprovalAnswer.AlwaysAllow)]
    public async Task Allow_once_and_always_allow_answer_the_shown_request_and_leave_the_composer_as_it_is(ApprovalAnswer answer)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        _harness.Ui.Post(() => thread.Composer.Text = "half a thought");
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(thread));

        await _harness.Ui.RunAsync(() => (answer == ApprovalAnswer.AllowOnce ? card.AllowOnceCommand : card.AlwaysAllowCommand).ExecuteAsync(null));

        Answers.ShouldBe([new AnswerCall(Id, 5, answer, null)]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("half a thought");
    }

    [Fact]
    public async Task Deny_with_an_empty_composer_sends_no_note()
    {
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        await _harness.Ui.RunAsync(() => card.DenyCommand.ExecuteAsync(null));

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, null)]);
    }

    [Fact]
    public async Task Deny_carries_the_composers_text_as_the_note_and_clears_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        _harness.Ui.Post(() => thread.Composer.Text = "Use a fake timer instead");

        await _harness.Ui.RunAsync(() => CardRow(thread).DenyCommand.ExecuteAsync(null));

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, "Use a fake timer instead")]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Send_while_waiting_denies_with_the_text()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        _harness.Ui.Post(() => thread.Composer.Text = "Write the fake by hand");

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeTrue();
        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, "Write the fake by hand")]);
        _harness.World.Threads.Sends.ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe(string.Empty);
    }

    [Fact]
    public void Send_with_an_empty_composer_does_nothing()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.SubmitCommand.CanExecute(null)).ShouldBeFalse();
    }

    [Fact]
    public void While_a_request_waits_the_composer_asks_for_another_way_and_says_nothing_above_itself()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Or tell the agent to do it another way");
        _harness.Ui.Run(() => thread.Composer.HasBlockSentence).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.OffersProviders).ShouldBeFalse();
    }

    [Fact]
    public async Task Every_button_is_disabled_once_one_answer_is_sent()
    {
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        await _harness.Ui.RunAsync(() => card.AllowOnceCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => card.IsPending).ShouldBeFalse();
        _harness.Ui.Run(() => card.AllowOnceCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Run(() => card.AlwaysAllowCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Run(() => card.DenyCommand.CanExecute(null)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_press_after_an_answer_sends_nothing_more()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        ApprovalCardRow card = _harness.Ui.Run(() => CardRow(thread));
        _harness.Ui.Post(() => thread.Composer.Text = "no");

        await _harness.Ui.RunAsync(() => card.AllowOnceCommand.ExecuteAsync(null));
        await _harness.Ui.RunAsync(() => card.DenyCommand.ExecuteAsync(null));
        await _harness.Ui.RunAsync(() => card.AlwaysAllowCommand.ExecuteAsync(null));
        _harness.Ui.Post(() => thread.Composer.Text = "no");
        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        Answers.Count.ShouldBe(1);
        Answers[0].Answer.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    [Fact]
    public void The_card_goes_with_approval_changed_to_nothing()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(null), new ComposerChanged(new ComposerState(SendBlock.ThreadBusy, [])))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<ApprovalCardRow>().ToList()).ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Reply to the agent");
    }

    [Fact]
    public async Task The_next_waiting_request_replaces_the_card_and_can_be_answered()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card(more: 1)));
        await _harness.Ui.RunAsync(() => CardRow(thread).AllowOnceCommand.ExecuteAsync(null));

        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 7)))));

        ApprovalCardRow next = _harness.Ui.Run(() => CardRow(thread));
        _harness.Ui.Run(() => next.Card.RequestSeq).ShouldBe(7);
        _harness.Ui.Run(() => next.IsPending).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeSameAs(next);
    }

    [Fact]
    public void Items_that_arrive_while_the_card_shows_go_above_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new ToolCallItem(6, "Bash", ToolKind.Command, "echo b", ToolCallStatus.WaitingForYou, null)]))));

        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<ApprovalCardRow>();
        _harness.Ui.Run(() => thread.Rows[^2]).ShouldBeOfType<ToolCallRow>().Seq.ShouldBe(6);
    }

    [Fact]
    public void The_screen_reader_is_told_once_when_the_card_appears()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(null));
        List<string> told = [];
        _harness.Ui.Post(() => thread.Announced += told.Add);

        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 7)))));

        told.ShouldBe(["The agent is waiting for you"]);

        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(null))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 9)))));

        told.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_waiting_approval_fixture_shows_the_card_and_allow_once_runs_the_row()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WaitingApproval));
        ThreadViewModel thread = new(harness.Services, Fixtures.ScriptedThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Any());
        ApprovalCardRow card = harness.Ui.Run(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Single());
        ToolCallRow waiting = harness.Ui.Run(() => thread.Rows.Rows.OfType<ToolCallRow>().Single(row => row.Seq == card.Card.CallSeq));
        harness.Ui.Run(() => waiting.StatusText).ShouldBe("waiting for you");

        await harness.Ui.RunAsync(() => card.AllowOnceCommand.ExecuteAsync(null));
        await harness.Ui.Until(() => !thread.Rows.Rows.OfType<ApprovalCardRow>().Any());

        harness.Ui.Run(() => waiting.Status).ShouldBe(ToolCallStatus.Running);
        harness.Ui.Run(() => thread.State).ShouldBe(ThreadState.Working);
        harness.Ui.Post(() => thread.Dispose());
    }
}
