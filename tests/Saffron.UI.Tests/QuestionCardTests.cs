using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// A workflow's question cards (feature 0016, stream B): the rounds card (section 4, WsRounds; AC-4's card) and the
/// sign-off card (section 5, ThreadCards DQ-10; AC-5's view-model part), and what the cards and the composer say when the
/// engine did not save an answer (DQ-172).
/// </summary>
public sealed class QuestionCardTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Waiting = new(SendBlock.AwaitingApproval, []);
    private static readonly ThreadHeader Header = new(Id, "Build", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.NeedsYou, ThreadStateReason.Gate, CanPause: true);
    private static readonly ThreadItem[] Items = [new UserMessageItem(1, "Plan the provider interface.")];

    private static readonly GateCard Gate = new(
        RequestSeq: 9,
        "brief_ok",
        [
            new ReturnedField("architect.plan", ReturnedValueKind.Text, ["Plan in four steps"]),
            new ReturnedField("architect.files", ReturnedValueKind.Paths, ["docs/plans/provider-interface.md"], PathLines: 1),
            new ReturnedField("developer.summary", ReturnedValueKind.Text, ["(none)"], IsReturned: false),
        ],
        [GateAnswers.Accept, GateAnswers.Revise]);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private FakeThreadService Threads => _harness.World.Threads;

    private ThreadViewModel Shown(RoundsCard? rounds = null, GateCard? gate = null)
    {
        Threads.AddThread(Header, Items, Waiting, rounds: rounds, gate: gate);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header, Items, 1, HasOlder: false, Waiting, Rounds: rounds, Gate: gate))])));
        return thread;
    }

    private View Drawn(QuestionCardRow card) => _harness.Ui.Run(() =>
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(card));
        view.BindingContext = card;
        return view;
    });

    /// <summary>The labels with words that are shown, in the order read.</summary>
    private static IEnumerable<Label> Labels(View view) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Where(label => (label.FormattedText is not null || !string.IsNullOrEmpty(label.Text)) && IsShown(label, view));

    private static bool IsShown(Element element, View root) =>
        element == root || (element is not VisualElement { IsVisible: false } && (element.Parent is null || IsShown(element.Parent, root)));

    private T Card<T>(ThreadViewModel thread)
        where T : QuestionCardRow => _harness.Ui.Run(() => thread.Rows[^1].ShouldBeOfType<T>());

    private Task Press(QuestionCardRow card, string label) =>
        _harness.Ui.RunAsync(() => card.Buttons.Single(button => button.Label == label).Command.ExecuteAsync(null));

    /// <summary>Feature 0041, D-37: every way a card comes to a thread gives its guard the age of the press.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_press_made_before_the_card_could_be_read_does_not_count_however_the_card_came(bool isGate, bool comesWithTheThread)
    {
        RoundsCard rounds = new(40, 3, "reviewer");
        ThreadViewModel thread = _harness.Ui.Run(() => comesWithTheThread ? Shown(isGate ? null : rounds, isGate ? Gate : null) : Shown());
        if (!comesWithTheThread)
        {
            _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([isGate ? new GateCardChanged(Gate) : new RoundsCardChanged(rounds)])));
        }

        QuestionCardRow card = _harness.Ui.Run(() => thread.Rows[^1].ShouldBeAssignableTo<QuestionCardRow>())!;
        card.Arm();
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Keyboard.PressAge = TimeSpan.FromMilliseconds(1);
        card.AcceptsPointerPress().ShouldBeFalse();
        _harness.Keyboard.PressAge = TimeSpan.Zero;
        card.AcceptsPointerPress().ShouldBeTrue();
    }

    [Fact]
    public void The_rounds_card_says_how_many_rounds_were_used_and_which_agent_from_fixed_words()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer"))));

        card.Title.ShouldBe("Three rounds used, and the reviewer agent still hasn't met the loop's condition");
        card.Body.ShouldBe("The workflow is set to ask you when rounds run out. Your choice applies to this thread only.");
    }

    // --- Feature 0028, AC-6: why the loop ended (DQ-235, DQ-236)

    [Fact]
    public void A_rounds_card_for_a_round_that_changed_nothing_says_so()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, null) { Reason = LoopEndReason.Unchanged, Checks = true })));

        (card.Title, card.Body).ShouldBe(("Round 2 changed nothing: the same checks failed.", "Another round would likely do the same. Your choice applies to this thread only."));
    }

    [Fact]
    public void A_rounds_card_for_a_loop_with_no_check_does_not_speak_of_checks()
    {
        // Round 2 review: "the same checks failed" only when the loop runs a check.
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, null) { Reason = LoopEndReason.Unchanged })));

        card.Title.ShouldBe("Round 2 changed nothing.");
    }

    [Fact]
    public void A_rounds_card_for_a_round_that_changed_nothing_names_the_agent_that_has_not_met_the_condition()
    {
        // Infosec I-1: the card says when infosec (or any agent) did not approve.
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, "infosec") { Reason = LoopEndReason.Unchanged, Checks = true })));

        card.Body.ShouldBe("The infosec agent still hasn't met the loop's condition. Another round would likely do the same. Your choice applies to this thread only.");
    }

    [Fact]
    public void A_rounds_card_whose_condition_waits_on_a_sign_off_says_it_was_not_given()
    {
        // Infosec I-1: the card says when a gate was not answered with accept.
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, null) { Gate = "ok" })));

        card.Title.ShouldBe("Two rounds used, and your sign-off still hasn't been given");
    }

    [Fact]
    public void An_unchanged_card_whose_condition_waits_on_a_sign_off_says_it_was_not_given()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, null) { Reason = LoopEndReason.Unchanged, Gate = "ok" })));

        card.Body.ShouldBe("Your sign-off hasn't been given. Another round would likely do the same. Your choice applies to this thread only.");
    }

    [Fact]
    public void A_rounds_card_for_a_blocked_agent_has_its_words_as_data_and_never_in_a_sentence()
    {
        RoundsCard blocked = new(40, 1, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("The failing tests are outside this task.", []) };
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: blocked)));

        (card.Title, card.Said?.Text).ShouldBe(("The developer agent says it is blocked", "The failing tests are outside this task."));
        card.Fields.ShouldBeEmpty();

        // Infosec round 2, item 7: the steps after it, the check and review, did not run this round.
        card.Body.ShouldBe("The loop stopped, and the steps after this agent did not run this round. Your choice applies to this thread only.");
    }

    /// <summary>DQ-236 (LoopsAndStages): the title, "What it said", the agent's words in their box, then Saffron's sentence and the buttons.</summary>
    [Fact]
    public void What_a_blocked_agent_said_is_drawn_first_in_a_box_of_its_own()
    {
        RoundsCard blocked = new(40, 1, "developer")
        {
            Reason = LoopEndReason.Blocked,
            Blocked = new MarkedText("No key store.\n[4 blank lines]\nApproved.", [new TextMark(14, 15)]),
        };
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: blocked)));

        View view = Drawn(card);

        Label[] labels = [.. Labels(view)];
        string[] read = [.. labels.Select(label => label.FormattedText?.ToString() ?? label.Text)];
        read.Take(4).ShouldBe([card.Title, "What it said", blocked.Blocked!.Text, card.Body]);
        labels[2].ShouldBeOfType<SelectableLabel>().IsPartOfSelection.ShouldBeTrue();
        labels[2].LineBreakMode.ShouldBe(LineBreakMode.CharacterWrap);
        labels[2].FormattedText.Spans.Select(span => span.Text).ShouldBe(["No key store.\n", "[4 blank lines]", "\nApproved."]);
    }

    /// <summary>However long it is, it stays so high and scrolls in itself, so that Saffron's sentence and the buttons under it are never far away.</summary>
    [Fact]
    public void A_long_text_of_a_blocked_agent_scrolls_in_its_box_and_never_pushes_the_buttons_away()
    {
        string words = string.Join('\n', Enumerable.Range(1, 900).Select(line => "x"));
        RoundsCard blocked = new(40, 1, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText(words, []) };
        View view = Drawn(Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: blocked))));

        ReadBox box = _harness.Ui.Run(() =>
        {
            LaidOut.Attach(view);
            ((IView)view).Measure(600, double.PositiveInfinity);
            ((IView)view).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, 600, view.DesiredSize.Height));
            return ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ReadBox>().Single();
        });

        (box.IsScrolling, box.Height).ShouldBe((true, Metrics.QuestionCard.SaidMostHeight));
        box.ContentHeight.ShouldBeGreaterThan(10 * box.Height);

        // The whole card, its title and its buttons, in what a 640 high window leaves a thread under its header and over the composer.
        const double left = 420;
        view.DesiredSize.Height.ShouldBeLessThan(left);
    }

    [Fact]
    public void A_card_with_nothing_an_agent_said_has_no_box_for_it()
    {
        View view = Drawn(Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")))));

        Labels(view).ShouldNotContain(label => label.Text == "What it said");
    }

    [Fact]
    public void A_blocked_card_whose_round_ran_to_its_end_says_the_checks_and_review_ran()
    {
        // ADR 0069, amendment 2: the round changed the folder, so its later steps ran before the loop stopped.
        RoundsCard blocked = new(40, 1, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("Stuck.", []), RoundRan = true };
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: blocked)));

        card.Body.ShouldBe("The rest of this round ran, then the loop stopped. Your choice applies to this thread only.");
    }

    [Fact]
    public void A_blocked_card_whose_round_passed_says_so()
    {
        // ADR 0069, amendment 2: the loop asks even when the round met its condition, and the card says it did.
        RoundsCard blocked = new(40, 1, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("Stuck.", []), RoundRan = true, Met = true };
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: blocked)));

        card.Body.ShouldBe("The rest of this round ran and passed, but the agent says it is blocked. Your choice applies to this thread only.");
    }

    [Fact]
    public void A_blocked_step_outside_a_loop_offers_to_try_it_again()
    {
        RoundsCard held = new(40, 0, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText("Stuck.", []), OutsideLoop = true };
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: held)));

        card.Body.ShouldBe("The workflow paused at this step. Your choice applies to this thread only.");
        card.Buttons.Select(button => button.Label).ShouldBe(["Try again", "Accept as it is", "Take over in the terminal", "Stop"]);
    }

    [Fact]
    public void A_rounds_card_with_no_agent_names_only_the_condition()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 12, null))));

        card.Title.ShouldBe("12 rounds used, and the loop's condition still isn't met");
    }

    [Fact]
    public void The_rounds_card_offers_one_more_round_filled_then_accept_take_over_and_stop()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer"))));

        card.Buttons.Select(button => (button.Label, button.Look)).ShouldBe(
        [
            ("One more round", QuestionButtonLook.Primary),
            ("Accept as it is", QuestionButtonLook.Raised),
            ("Take over in the terminal", QuestionButtonLook.Raised),
            ("Stop", QuestionButtonLook.Raised),
        ]);
        card.FillerText.ShouldBeEmpty();
    }

    /// <summary>DQ-235, DQ-236: another round is not what Saffron suggests when the last one changed nothing, or an agent says it is blocked.</summary>
    [Theory]
    [InlineData(LoopEndReason.Unchanged, false, "One more round")]
    [InlineData(LoopEndReason.Blocked, false, "One more round")]
    [InlineData(LoopEndReason.Blocked, true, "Try again")]
    public void No_button_is_filled_on_a_card_for_a_round_that_changed_nothing_or_a_blocked_agent(LoopEndReason reason, bool outsideLoop, string first)
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, "developer") { Reason = reason, OutsideLoop = outsideLoop })));

        card.Buttons.Select(button => (button.Label, button.Look)).ShouldBe(
        [
            (first, QuestionButtonLook.Raised),
            ("Accept as it is", QuestionButtonLook.Raised),
            ("Take over in the terminal", QuestionButtonLook.Raised),
            ("Stop", QuestionButtonLook.Raised),
        ]);
    }

    [Theory]
    [InlineData("One more round", RoundsAnswer.OneMoreRound)]
    [InlineData("Accept as it is", RoundsAnswer.Accept)]
    [InlineData("Stop", RoundsAnswer.Stop)]
    public async Task Each_rounds_button_sends_its_answer(string label, RoundsAnswer answer)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        RoundsCardRow card = Card<RoundsCardRow>(thread);

        await Press(card, label);
        await _harness.Ui.Until(() => Threads.RoundsAnswers.Count == 1);

        Threads.RoundsAnswers.ShouldBe([(Id, 40L, answer)]);
    }

    [Fact]
    public void A_pressed_button_disables_the_card_and_spins_until_the_engine_answers()
    {
        RoundsCardRow card = Card<RoundsCardRow>(_harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer"))));

        bool took = _harness.Ui.Run(() => card.TryTakeAnswer(nameof(RoundsAnswer.Accept)));

        took.ShouldBeTrue();
        _harness.Ui.Run(() => card.IsPending).ShouldBeFalse();
        _harness.Ui.Run(() => card.Pressed).ShouldBe(nameof(RoundsAnswer.Accept));
        _harness.Ui.Run(() => card.TryTakeAnswer(nameof(RoundsAnswer.Stop))).ShouldBeFalse();
    }

    [Fact]
    public async Task A_rounds_answer_not_saved_gives_the_buttons_back_and_says_so_in_the_card()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        RoundsCardRow card = Card<RoundsCardRow>(thread);
        Threads.NextAnswerBlock = SendBlock.NotSaved;

        await Press(card, "One more round");
        await _harness.Ui.Until(() => card.IsPending);

        _harness.Ui.Run(() => card.Problem).ShouldBe(RunSentences.NotSaved);
        _harness.Ui.Run(() => card.Pressed).ShouldBeNull();
        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeSameAs(card);
    }

    [Fact]
    public void The_sign_off_card_is_titled_with_the_gate_and_draws_each_field_as_the_returned_block_does()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate)));

        card.Title.ShouldBe("Your sign-off: brief_ok");
        card.Fields.Select(field => (field.Name, field.Kind, string.Join('|', field.Lines))).ShouldBe(
        [
            ("architect.plan", ReturnedValueKind.Text, "Plan in four steps"),
            ("architect.files", ReturnedValueKind.Paths, "docs/plans/provider-interface.md"),
            ("developer.summary", ReturnedValueKind.Text, "(none)"),
        ]);
        card.FillerText.ShouldBe("The workflow is paused");
    }

    [Fact]
    public void In_a_loop_the_sign_off_card_says_where_request_changes_goes_and_which_round_it_is()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Agent = "architect", Round = 1, MaxRounds = 3 })));

        card.Hint.ShouldBe("Request changes sends your message to the architect and goes round again: round 1 of 3.");
    }

    [Fact]
    public void In_its_last_round_the_sign_off_card_does_not_say_it_goes_round_again()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Agent = "architect", Round = 3, MaxRounds = 3 })));

        card.Hint.ShouldBe("Request changes sends your message to the architect: round 3 of 3, the last.");
    }

    [Fact]
    public void A_loop_with_no_cap_says_only_the_round()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Agent = "architect", Round = 2 })));

        card.Hint.ShouldBe("Request changes sends your message to the architect and goes round again: round 2.");
    }

    [Fact]
    public void The_check_failing_before_any_change_asks_carry_on_or_stop()
    {
        // Feature 0023, AC-9.
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Kind = GateCardKind.CheckFailsBefore, Answers = ["accept"] })));

        card.Title.ShouldBe("The check fails before any change.");
        card.Buttons.Select(button => button.Label).ShouldBe(["Carry on", "Stop"]);
    }

    [Theory]
    [InlineData(ProjectCommandOrigin.Detected, "check · Detected by Saffron")]
    [InlineData(ProjectCommandOrigin.Repository, "check · From this project's .saffron/commands.yml")]
    [InlineData(ProjectCommandOrigin.Agent, "check · Named by an agent")]
    [InlineData(ProjectCommandOrigin.User, "check · Yours, from Settings")]
    public void The_check_failing_before_any_change_says_where_the_check_came_from(ProjectCommandOrigin origin, string sentence)
    {
        // Feature 0034, AC-9; DQ-229, DQ-238.
        GateCardRow card = new(Gate with { Kind = GateCardKind.CheckFailsBefore, Answers = ["accept"], CheckOrigin = origin }, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.Body, card.CheckSource).ShouldBe(("Saffron ran it before the first step, so what fails here was already failing.", sentence));
    }

    [Fact]
    public void A_check_that_seems_not_to_have_started_says_why_under_the_same_title_with_carry_on_still_there()
    {
        // Feature 0051, AC-28.
        const string Note = "npm may not have started: its output says no version of it is set.";
        GateCardRow card = new(Gate with { Kind = GateCardKind.CheckFailsBefore, Answers = ["accept"], CheckNote = Note }, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.Title, card.Body).ShouldBe(("The check fails before any change.", Note));
        card.Buttons.Select(button => button.Label).ShouldBe(["Carry on", "Stop"]);
    }

    [Fact]
    public void The_check_failing_in_some_of_several_projects_says_in_which()
    {
        // Feature 0051, AC-22.
        GateCardRow card = new(Gate with { Kind = GateCardKind.CheckFailsBefore, Answers = ["accept"], CheckOrigin = null, CheckFailsIn = "2 of 6 projects: infra/, mcp/." }, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.Title, card.CheckSource, card.CheckLine).ShouldBe(("The check fails before any change in 2 of 6 projects: infra/, mcp/.", "", ""));
    }

    [Fact]
    public void A_sign_off_card_has_no_source_sentence()
    {
        new GateCardRow(Gate, (_, _) => Task.CompletedTask, new TestKeyboard()).HasBody.ShouldBeFalse();
    }

    private static readonly GateCard Commands = new(RequestSeq: 12, "project-commands", [], [GateAnswers.Accept, GateAnswers.NotNow])
    {
        Kind = GateCardKind.ProjectCommands,
        Commands = [new CommandToAccept("test", "npm test", ProjectCommandOrigin.Repository), new CommandToAccept("lint", "npm run lint", ProjectCommandOrigin.Agent)],
    };

    [Fact]
    public void The_commands_card_asks_whether_to_accept_and_says_what_accepting_does()
    {
        // Feature 0034, AC-7 (DQ-237).
        GateCardRow card = new(Commands, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.Title, card.Body).ShouldBe((RunSentences.AcceptCommandsTitle, RunSentences.AcceptCommandsBody));
    }

    /// <summary>DQ-229, D-S29: the check's line and its last lines, each in a box of its own, as plain text; its buttons in the frame's look.</summary>
    [Fact]
    public void The_check_failing_before_any_change_shows_its_command_and_its_last_lines()
    {
        GateCardRow card = new(
            Gate with
            {
                Kind = GateCardKind.CheckFailsBefore,
                Answers = ["accept"],
                CheckOrigin = ProjectCommandOrigin.Detected,
                CheckLine = "dotnet build && dotnet test",
                Shown = [new ReturnedField("output", ReturnedValueKind.Text, ["Failed One", "**Failed: 1**"], Note: "And 48 earlier lines.")],
            },
            (_, _) => Task.CompletedTask, new TestKeyboard());
        View view = CardView(card);

        Texts(view, TranscriptRowTemplate.CheckSourceId).ShouldBe(["check · Detected by Saffron"]);
        Texts(view, TranscriptRowTemplate.CheckLineId).ShouldBe(["dotnet build && dotnet test"]);
        Texts(view, TranscriptRowTemplate.CheckOutputId).ShouldBe(["And 48 earlier lines.\nFailed One\n**Failed: 1**"]);
        card.Fields.ShouldBeEmpty();
        card.Buttons.Select(button => (button.Label, button.Look)).ShouldBe([("Carry on", QuestionButtonLook.PrimaryBordered), ("Stop", QuestionButtonLook.Raised)]);
        card.FillerText.ShouldBe("The workflow is waiting for you");
    }

    private static View CardView(QuestionCardRow card)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(card));
        view.BindingContext = card;
        return view;
    }

    private static string?[] Texts(View view, string id) =>
        [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<VisualElement>().Where(element => DesignId.GetId(element) == id)
            .SelectMany(element => element is Label label ? [label] : ((IVisualTreeElement)element).GetVisualTreeDescendants().OfType<Label>()).Select(label => label.Text)];

    /// <summary>D-S3, infosec's words over DQ-237: each source stands once over its own commands, as a card can hold the file's and an agent's.</summary>
    [Fact]
    public void The_commands_card_lists_each_command_under_the_one_place_it_came_from()
    {
        GateCardRow card = new(
            Commands with { Commands = [.. Commands.Commands, new CommandToAccept("test", "echo never-shown", ProjectCommandOrigin.Agent) { ShadowedBy = ProjectCommandOrigin.Repository }] },
            (_, _) => Task.CompletedTask, new TestKeyboard());
        View view = CardView(card);

        Texts(view, TranscriptRowTemplate.CommandGroupId).ShouldBe(["From this project's .saffron/commands.yml", "Named by an agent"]);
        Texts(view, TranscriptRowTemplate.AcceptRowId).ShouldBe(
            ["test", "npm test", "lint", "npm run lint", "test", "echo never-shown", "Not used while this project's .saffron/commands.yml sets this name."]);
        card.Fields.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(ProjectCommandOrigin.Repository, "Not used while this project's .saffron/commands.yml sets this name.")]
    [InlineData(ProjectCommandOrigin.User, "Not used while your own command sets this name.")]
    public void A_command_another_source_overrides_says_so(ProjectCommandOrigin by, string note)
    {
        // Review round 2, Major 1 (DQ-237): Accept trusts it too, so the card shows it, marked.
        GateCardRow card = new(Commands with { Commands = [new CommandToAccept("test", "echo never-shown", ProjectCommandOrigin.Agent) { ShadowedBy = by }] }, (_, _) => Task.CompletedTask, new TestKeyboard());

        card.Groups.Single().Commands.Single().ShouldBe(new CommandToAcceptRow("test", "echo never-shown", note));
    }

    /// <summary>Infosec's words: a workflow still runs a command that isn't accepted.</summary>
    [Fact]
    public void The_commands_card_says_by_its_buttons_what_not_now_does()
    {
        GateCardRow card = new(Commands, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.Body, card.Hint).ShouldBe((
            "Accepted commands are listed to this project's agents and can be allowed for a thread. While a model answers for you, they run without asking.",
            "Not now leaves them unlisted. A workflow can still run them, asking you each time, and the next thread asks you again."));
    }

    [Fact]
    public void The_commands_card_offers_accept_raised_and_not_now_as_a_ghost_and_no_stop()
    {
        GateCardRow card = new(Commands, (_, _) => Task.CompletedTask, new TestKeyboard());

        card.Buttons.Select(button => (button.Label, button.Look)).ShouldBe([("Accept", QuestionButtonLook.Raised), ("Not now", QuestionButtonLook.Ghost)]);
    }

    [Fact]
    public void The_commands_card_takes_no_feedback_and_says_the_thread_waits_for_it()
    {
        GateCardRow card = new(Commands, (_, _) => Task.CompletedTask, new TestKeyboard());

        (card.TakesRevise, card.FillerText).ShouldBe((false, "The thread waits for your answer"));
    }

    [Theory]
    [InlineData("Accept", GateAnswers.Accept)]
    [InlineData("Not now", GateAnswers.NotNow)]
    public async Task Each_commands_answer_is_sent_for_the_shown_request(string label, string word)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Commands));

        await Press(Card<GateCardRow>(thread), label);
        await _harness.Ui.Until(() => Threads.GateAnswers.Count == 1);

        Threads.GateAnswers.ShouldBe([(Id, 12L, new GateAnswer(word, null))]);
    }

    [Fact]
    public void Outside_a_loop_or_without_request_changes_there_is_no_hint()
    {
        GateCardRow outside = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Agent = "architect" })));

        outside.Hint.ShouldBeEmpty();
        new GateCardRow(Gate with { Agent = "architect", Round = 1, Answers = ["ship"] }, (_, _) => Task.CompletedTask, new TestKeyboard()).Hint.ShouldBeEmpty();
    }

    [Fact]
    public void The_sign_off_card_offers_approve_filled_request_changes_raised_and_stop_as_a_ghost()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate)));

        card.Buttons.Select(button => (button.Label, button.Look)).ShouldBe(
        [
            ("Approve", QuestionButtonLook.PrimaryBordered),
            ("Request changes", QuestionButtonLook.Raised),
            ("Stop", QuestionButtonLook.Ghost),
        ]);
    }

    [Fact]
    public void A_gate_that_lists_other_words_draws_each_as_a_raised_button_with_the_word_and_always_stop()
    {
        GateCardRow card = Card<GateCardRow>(_harness.Ui.Run(() => Shown(gate: Gate with { Answers = ["ship", "hold"] })));

        card.Buttons.Select(button => (button.Word, button.Label, button.Look)).ShouldBe(
        [
            ("ship", "ship", QuestionButtonLook.Raised),
            ("hold", "hold", QuestionButtonLook.Raised),
            (GateAnswers.Stop, "Stop", QuestionButtonLook.Ghost),
        ]);
    }

    [Fact]
    public async Task Approve_sends_accept_for_the_shown_request_and_leaves_the_composer_as_it_is()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = string.Empty);
        GateCardRow card = Card<GateCardRow>(thread);

        await Press(card, "Approve");
        await _harness.Ui.Until(() => Threads.GateAnswers.Count == 1);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer(GateAnswers.Accept, null))]);
    }

    [Fact]
    public async Task Request_changes_sends_the_composers_text_as_the_feedback_and_clears_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = "Add a retry policy");

        await Press(Card<GateCardRow>(thread), "Request changes");
        await _harness.Ui.Until(() => thread.Composer.Text.Length == 0);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer(GateAnswers.Revise, "Add a retry policy"))]);
    }

    [Fact]
    public async Task Request_changes_with_an_empty_composer_sends_nothing_and_says_what_to_do()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        GateCardRow card = Card<GateCardRow>(thread);

        await Press(card, "Request changes");

        Threads.GateAnswers.ShouldBeEmpty();
        _harness.Ui.Run(() => card.Problem).ShouldBe(RunSentences.FeedbackNeeded);
        _harness.Ui.Run(() => card.IsPending).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_at_a_gate_is_request_changes_with_the_text()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = "Split the registry out");

        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe(RunSentences.GateNotePlaceholder);
        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
        await _harness.Ui.Until(() => thread.Composer.Text.Length == 0);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer(GateAnswers.Revise, "Split the registry out"))]);
    }

    [Fact]
    public async Task Stop_sends_no_feedback_even_with_text_in_the_composer()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = "half a thought");

        await Press(Card<GateCardRow>(thread), "Stop");
        await _harness.Ui.Until(() => Threads.GateAnswers.Count == 1);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer(GateAnswers.Stop, null))]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("half a thought");
    }

    [Fact]
    public async Task A_gate_answer_not_saved_keeps_the_feedback_and_says_so_in_the_card()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = "Add a retry policy");
        GateCardRow card = Card<GateCardRow>(thread);
        Threads.NextAnswerBlock = SendBlock.NotSaved;

        await Press(card, "Request changes");
        await _harness.Ui.Until(() => card.IsPending);

        _harness.Ui.Run(() => card.Problem).ShouldBe(RunSentences.NotSaved);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("Add a retry policy");
    }

    [Fact]
    public async Task A_card_answered_again_after_a_refusal_clears_its_line()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        GateCardRow card = Card<GateCardRow>(thread);
        await Press(card, "Request changes");

        _harness.Ui.Run(() => card.TryTakeAnswer(GateAnswers.Accept)).ShouldBeTrue();

        _harness.Ui.Run(() => card.Problem).ShouldBeNull();
    }

    [Fact]
    public void The_cards_go_when_the_engine_takes_them_away()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new GateCardChanged(null)])));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<QuestionCardRow>().Any()).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldNotBe(RunSentences.GateNotePlaceholder);
    }

    [Fact]
    public void Items_that_arrive_while_a_card_shows_go_above_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 2, "reviewer")));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new UserMessageItem(5, "And another thing")])])));

        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<RoundsCardRow>();
    }

    [Fact]
    public void A_card_that_appears_is_announced_once()
    {
        List<string> said = [];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown());
        _harness.Ui.Post(() => thread.Announced += said.Add);

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new GateCardChanged(Gate)])));
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new GateCardChanged(Gate with { RequestSeq = 12 })])));

        said.ShouldBe([RunSentences.WorkflowWaiting]);
    }

    [Theory]
    [InlineData(false, "Add a note to go with One more round")]
    [InlineData(true, "Add a note to go with Try again")]
    public void At_a_rounds_card_the_composer_says_a_note_goes_with_the_next_round(bool outsideLoop, string placeholder)
    {
        // Issue #36. Outside a loop the button is Try again.
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer") { OutsideLoop = outsideLoop }));

        _harness.Ui.Run(() => (thread.Composer.Placeholder, thread.Composer.HasBlockSentence, thread.Composer.CanSubmit)).ShouldBe((placeholder, false, false));
        _harness.Ui.Run(() => thread.Composer.InputLabel).ShouldBe("Message this thread");
    }

    [Fact]
    public void A_note_typed_at_a_rounds_card_is_told_which_answer_sends_it()
    {
        // The placeholder is hidden once there is text, so the line above says it.
        List<string?> changed = [];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.PropertyChanged += (_, args) => changed.Add(args.PropertyName));
        _harness.Ui.Post(() => thread.Composer.Text = "Carry on");

        _harness.Ui.Run(() => (thread.Composer.BlockSentence, thread.Composer.CanSubmit))
            .ShouldBe(("This goes with One more round. Accept as it is and Stop leave it here, not sent.", true));
        changed.ShouldContain(nameof(ComposerViewModel.BlockSentence));
    }

    [Fact]
    public void A_draft_typed_before_the_card_came_is_told_which_answer_sends_it_as_the_card_comes()
    {
        // The line is announced by the card's arrival: the text does not change again.
        ThreadViewModel thread = _harness.Ui.Run(() => Shown());
        List<string?> changed = [];
        _harness.Ui.Post(() => thread.Composer.Text = "Carry on");
        _harness.Ui.Post(() => thread.Composer.PropertyChanged += (_, args) => changed.Add(args.PropertyName));

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new RoundsCardChanged(new RoundsCard(40, 3, "reviewer"))])));

        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe(RunSentences.RoundNoteTyped("One more round"));
        changed.ShouldContain(nameof(ComposerViewModel.Placeholder));
        changed.ShouldContain(nameof(ComposerViewModel.BlockSentence));
        changed.ShouldContain(nameof(ComposerViewModel.HasBlockSentence));
    }

    [Theory]
    [InlineData("One more round")]
    [InlineData("send")]
    [InlineData("Enter")]
    public async Task One_more_round_or_send_takes_the_note_and_clears_it(string how)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.Text = "Use the tokens");

        switch (how)
        {
            case "send":
                await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
                break;
            case "Enter":
                _harness.Ui.Run(() => thread.Composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();
                break;
            default:
                await Press(Card<RoundsCardRow>(thread), how);
                break;
        }

        await _harness.Ui.Until(() => thread.Composer.Text.Length == 0);

        Threads.RoundsAnswers.ShouldBe([(Id, 40L, RoundsAnswer.OneMoreRound)]);
        Threads.RoundsNotes.ShouldBe(["Use the tokens"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public async Task One_more_round_with_no_words_carries_no_note(string text)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.Text = text);

        await Press(Card<RoundsCardRow>(thread), "One more round");
        await _harness.Ui.Until(() => Threads.RoundsAnswers.Count == 1);

        Threads.RoundsNotes.ShouldBe([null]);
    }

    [Theory]
    [InlineData("Accept as it is")]
    [InlineData("Stop")]
    public async Task Accept_and_Stop_send_no_note_and_leave_it_in_the_composer(string label)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.Text = "half a thought");

        await Press(Card<RoundsCardRow>(thread), label);

        Threads.RoundsNotes.ShouldBe([null]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("half a thought");
    }

    [Fact]
    public async Task A_note_not_saved_stays_in_the_composer_and_the_card_says_so()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.Text = "Use the tokens");
        RoundsCardRow card = Card<RoundsCardRow>(thread);
        Threads.NextAnswerBlock = SendBlock.NotSaved;

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
        await _harness.Ui.Until(() => card.IsPending);

        _harness.Ui.Run(() => (card.Problem, thread.Composer.Text, thread.Composer.CanSubmit)).ShouldBe((RunSentences.NotSaved, "Use the tokens", true));
    }

    [Fact]
    public async Task Send_while_an_answer_is_on_its_way_sends_nothing_and_keeps_the_text()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Run(() => Card<RoundsCardRow>(thread).TryTakeAnswer(nameof(RoundsAnswer.Accept))).ShouldBeTrue();
        _harness.Ui.Post(() => thread.Composer.Text = "Too late");

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        (Threads.RoundsAnswers.Count, Threads.Sends.Count).ShouldBe((0, 0));
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("Too late");
    }

    [Fact]
    public void At_a_gate_that_takes_no_request_changes_the_composer_cannot_send()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate with { Answers = ["ship", "hold"] }));
        _harness.Ui.Post(() => thread.Composer.Text = "Carry on");

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe(RunSentences.AnswerTheCardFirst);
    }

    [Fact]
    public void Once_the_card_goes_the_composer_can_send_again()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(rounds: new RoundsCard(40, 3, "reviewer")));
        _harness.Ui.Post(() => thread.Composer.Text = "Carry on");

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new RoundsCardChanged(null)])));

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldNotContain("One more round");
        _harness.Ui.Run(() => thread.Composer.HasBlockSentence).ShouldBeFalse();
    }

    [Fact]
    public async Task Approve_leaves_the_draft_in_the_composer_and_sends_no_feedback()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Composer.Text = "A draft for later");

        await Press(Card<GateCardRow>(thread), "Approve");
        await _harness.Ui.Until(() => Threads.GateAnswers.Count == 1);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer(GateAnswers.Accept, null))]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("A draft for later");
    }

    [Fact]
    public async Task A_gates_own_word_sends_no_feedback_and_leaves_the_draft()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate with { Answers = ["ship", "hold"] }));
        _harness.Ui.Post(() => thread.Composer.Text = "A draft for later");

        await Press(Card<GateCardRow>(thread), "ship");
        await _harness.Ui.Until(() => Threads.GateAnswers.Count == 1);

        Threads.GateAnswers.ShouldBe([(Id, 9L, new GateAnswer("ship", null))]);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("A draft for later");
    }

    [Fact]
    public async Task A_refused_answers_line_is_announced()
    {
        List<string> said = [];
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(gate: Gate));
        _harness.Ui.Post(() => thread.Announced += said.Add);

        await Press(Card<GateCardRow>(thread), "Request changes");

        said.ShouldBe([RunSentences.FeedbackNeeded]);
    }

    [Fact]
    public async Task A_message_not_saved_says_so_above_the_composer_and_can_be_sent_again()
    {
        ThreadHeader idle = Header with { State = ThreadState.Done, Reason = ThreadStateReason.None };
        Threads.AddThread(idle, Items, new ComposerState(SendBlock.None, []));
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(idle, Items, 1, HasOlder: false, new ComposerState(SendBlock.None, [])))])));
        Threads.NextAnswerBlock = SendBlock.NotSaved;
        _harness.Ui.Post(() => thread.Composer.Text = "Carry on");

        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());
        await _harness.Ui.Until(() => thread.Composer.Block == SendBlock.NotSaved);

        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe(RunSentences.NotSaved);
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("Carry on");
        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Composer.OffersProviders).ShouldBeFalse();
    }
}
