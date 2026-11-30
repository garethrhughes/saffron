using Saffron.Contracts.Fakes;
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
        long requestSeq = 5, ApprovalOfferKind offer = ApprovalOfferKind.Prefix, string? label = "npm install", string? reason = Reason, int more = 0, string input = Install) =>
        new(requestSeq, CallSeq: 4, "Bash", ToolKind.Command, input, reason, Rule, offer, label, more);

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
        thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(NeedsYou, items, 1, HasOlder: false, Waiting, Approval: card))));
        return thread;
    }

    private static ApprovalCardRow CardRow(ThreadViewModel thread) => thread.Rows.Rows.OfType<ApprovalCardRow>().Single();

    private IReadOnlyList<AnswerCall> Answers => _harness.World.Threads.Answers;

    [Fact]
    public void The_card_shows_tool_input_reason_and_rule()
    {
        ThreadViewModel thread = Shown(Card());

        ApprovalCardRow card = thread.Rows[^1].ShouldBeOfType<ApprovalCardRow>();
        card.Title.ShouldBe("The agent wants to run a command");
        card.Command.ShouldBe(Install);
        card.Body.ShouldBe($"{Reason} {Rule}");
    }

    [Fact]
    public void With_no_reason_the_body_is_the_rules_sentence_alone()
    {
        CardRow(Shown(Card(reason: null))).Body.ShouldBe(Rule);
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
        ApprovalCardRow card = CardRow(Shown(Card()));

        card.AccessibleName.ShouldBe("The agent wants to run a command");
        card.CommandName.ShouldBe($"Command: {Install}");
    }

    [Fact]
    public void A_prefix_offer_draws_always_allow_with_its_words_in_mono()
    {
        ApprovalCardRow card = CardRow(Shown(Card()));

        card.OffersAlwaysAllow.ShouldBeTrue();
        card.AlwaysAllowLead.ShouldBe("Always allow ");
        card.AlwaysAllowWords.ShouldBe("npm install");
        card.AlwaysAllowTrail.ShouldBe(" in this thread");
        card.AlwaysAllowLabel.ShouldBe("Always allow npm install in this thread");
        card.ButtonLabels.ShouldBe(["Allow once", "Always allow npm install in this thread", "Deny"]);
    }

    [Fact]
    public void An_exact_offer_says_this_exact_command_with_no_mono_words()
    {
        ApprovalCardRow card = CardRow(Shown(Card(offer: ApprovalOfferKind.Exact, label: null)));

        card.OffersAlwaysAllow.ShouldBeTrue();
        card.AlwaysAllowWords.ShouldBeNull();
        card.AlwaysAllowLabel.ShouldBe("Always allow this exact command in this thread");
    }

    [Fact]
    public void With_no_offer_always_allow_is_not_drawn()
    {
        ApprovalCardRow card = CardRow(Shown(Card(offer: ApprovalOfferKind.None, label: null)));

        card.OffersAlwaysAllow.ShouldBeFalse();
        card.ButtonLabels.ShouldBe(["Allow once", "Deny"]);
        card.AlwaysAllowCommand.CanExecute(null).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "1 more waiting")]
    [InlineData(3, "3 more waiting")]
    public void Requests_queued_behind_this_one_are_counted_under_the_buttons(int more, string text)
    {
        ApprovalCardRow card = CardRow(Shown(Card(more: more)));

        card.MoreWaitingText.ShouldBe(text);
        card.HasMoreWaiting.ShouldBe(more > 0);
    }

    [Fact]
    public void The_card_says_the_agent_is_paused()
    {
        CardRow(Shown(Card())).PausedText.ShouldBe("The agent is paused");
    }

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce)]
    [InlineData(ApprovalAnswer.AlwaysAllow)]
    public async Task Allow_once_and_always_allow_answer_the_shown_request_and_leave_the_composer_as_it_is(ApprovalAnswer answer)
    {
        ThreadViewModel thread = Shown(Card());
        thread.Composer.Text = "half a thought";
        ApprovalCardRow card = CardRow(thread);

        await (answer == ApprovalAnswer.AllowOnce ? card.AllowOnceCommand : card.AlwaysAllowCommand).ExecuteAsync(null);

        Answers.ShouldBe([new AnswerCall(Id, 5, answer, null)]);
        thread.Composer.Text.ShouldBe("half a thought");
    }

    [Fact]
    public async Task Deny_with_an_empty_composer_sends_no_note()
    {
        ApprovalCardRow card = CardRow(Shown(Card()));

        await card.DenyCommand.ExecuteAsync(null);

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, null)]);
    }

    [Fact]
    public async Task Deny_carries_the_composers_text_as_the_note_and_clears_it()
    {
        ThreadViewModel thread = Shown(Card());
        thread.Composer.Text = "Use a fake timer instead";

        await CardRow(thread).DenyCommand.ExecuteAsync(null);

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, "Use a fake timer instead")]);
        thread.Composer.Text.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Send_while_waiting_denies_with_the_text()
    {
        ThreadViewModel thread = Shown(Card());
        thread.Composer.Text = "Write the fake by hand";

        thread.Composer.CanSubmit.ShouldBeTrue();
        await thread.Composer.SubmitAsync();

        Answers.ShouldBe([new AnswerCall(Id, 5, ApprovalAnswer.Deny, "Write the fake by hand")]);
        _harness.World.Threads.Sends.ShouldBeEmpty();
        thread.Composer.Text.ShouldBe(string.Empty);
    }

    [Fact]
    public void Send_with_an_empty_composer_does_nothing()
    {
        ThreadViewModel thread = Shown(Card());

        thread.Composer.CanSubmit.ShouldBeFalse();
        thread.Composer.SubmitCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void While_a_request_waits_the_composer_asks_for_another_way_and_says_nothing_above_itself()
    {
        ThreadViewModel thread = Shown(Card());

        thread.Composer.Placeholder.ShouldBe("Or tell the agent to do it another way");
        thread.Composer.HasBlockSentence.ShouldBeFalse();
        thread.Composer.OffersProviders.ShouldBeFalse();
    }

    [Fact]
    public async Task Every_button_is_disabled_once_one_answer_is_sent()
    {
        ApprovalCardRow card = CardRow(Shown(Card()));

        await card.AllowOnceCommand.ExecuteAsync(null);

        card.IsPending.ShouldBeFalse();
        card.AllowOnceCommand.CanExecute(null).ShouldBeFalse();
        card.AlwaysAllowCommand.CanExecute(null).ShouldBeFalse();
        card.DenyCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_press_after_an_answer_sends_nothing_more()
    {
        ThreadViewModel thread = Shown(Card());
        ApprovalCardRow card = CardRow(thread);
        thread.Composer.Text = "no";

        await card.AllowOnceCommand.ExecuteAsync(null);
        await card.DenyCommand.ExecuteAsync(null);
        await card.AlwaysAllowCommand.ExecuteAsync(null);
        thread.Composer.Text = "no";
        await thread.Composer.SubmitAsync();

        Answers.Count.ShouldBe(1);
        Answers[0].Answer.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    [Fact]
    public void The_card_goes_with_approval_changed_to_nothing()
    {
        ThreadViewModel thread = Shown(Card());

        thread.Apply(Batch(new ApprovalChanged(null), new ComposerChanged(new ComposerState(SendBlock.ThreadBusy, []))));

        thread.Rows.Rows.OfType<ApprovalCardRow>().ShouldBeEmpty();
        thread.Composer.Placeholder.ShouldBe("Message this thread");
    }

    [Fact]
    public async Task The_next_waiting_request_replaces_the_card_and_can_be_answered()
    {
        ThreadViewModel thread = Shown(Card(more: 1));
        await CardRow(thread).AllowOnceCommand.ExecuteAsync(null);

        thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 7))));

        ApprovalCardRow next = CardRow(thread);
        next.Card.RequestSeq.ShouldBe(7);
        next.IsPending.ShouldBeTrue();
        thread.Rows[^1].ShouldBeSameAs(next);
    }

    [Fact]
    public void Items_that_arrive_while_the_card_shows_go_above_it()
    {
        ThreadViewModel thread = Shown(Card());

        thread.Apply(Batch(new ItemsAppended([new ToolCallItem(6, "Bash", ToolKind.Command, "echo b", ToolCallStatus.WaitingForYou, null)])));

        thread.Rows[^1].ShouldBeOfType<ApprovalCardRow>();
        thread.Rows[^2].ShouldBeOfType<ToolCallRow>().Seq.ShouldBe(6);
    }

    [Fact]
    public void The_screen_reader_is_told_once_when_the_card_appears()
    {
        ThreadViewModel thread = Shown(null);
        List<string> told = [];
        thread.Announced += told.Add;

        thread.Apply(Batch(new ApprovalChanged(Card())));
        thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 7))));

        told.ShouldBe(["The agent is waiting for you"]);

        thread.Apply(Batch(new ApprovalChanged(null)));
        thread.Apply(Batch(new ApprovalChanged(Card(requestSeq: 9))));

        told.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_waiting_approval_fixture_shows_the_card_and_allow_once_runs_the_row()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WaitingApproval));
        ThreadViewModel thread = new(harness.Services, Fixtures.ScriptedThread);
        thread.Activate();
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Any());
        ApprovalCardRow card = thread.Rows.Rows.OfType<ApprovalCardRow>().Single();
        ToolCallRow waiting = thread.Rows.Rows.OfType<ToolCallRow>().Single(row => row.Seq == card.Card.CallSeq);
        waiting.StatusText.ShouldBe("waiting for you");

        await card.AllowOnceCommand.ExecuteAsync(null);
        await harness.Ui.Until(() => !thread.Rows.Rows.OfType<ApprovalCardRow>().Any());

        waiting.Status.ShouldBe(ToolCallStatus.Running);
        thread.State.ShouldBe(ThreadState.Working);
        thread.Dispose();
    }
}
