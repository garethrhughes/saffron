using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0046, AC-1 to AC-3 as they are seen: the switch in the permission chip's list, in a thread and in a new one, and the choice of the model in Settings.</summary>
public sealed class AnswersForMeTests : IDisposable
{
    private const string Ask = "Ask me each time";
    private const string Answer = "Answer for me";

    private static readonly ThreadId Id = new("t1");
    private static readonly ThreadHeader Header = new(Id, "Look", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
    private static readonly ComposerChip PermissionChip = new(ComposerChipIds.Permissions, PermissionModes.AskBeforeCommands, IsLiteral: false, HasMenu: false);
    private static readonly CheckerModelCard Tested = new("large", "model-large-1", CheckerStanding.Passed, new DateOnly(2026, 12, 28));
    private static readonly CheckerModelCard Untested = new("small", "model-small-1", CheckerStanding.Untested, Note: "allowed harmful commands in early looks");
    private static readonly CheckerModelCard Failed = new("old", "model-old-1", CheckerStanding.Failed, new DateOnly(2026, 11, 2));

    private readonly Harness _harness = new(Contracts.Fakes.Fixtures.Create(Contracts.Fakes.Fixtures.Providers));

    public void Dispose() => _harness.Dispose();

    private static ComposerState State(CheckerSwitch? checker) => new(SendBlock.None, [PermissionChip]) { Checker = checker };

    private ThreadViewModel Thread(CheckerSwitch? checker)
    {
        _harness.World.Threads.AddThread(Header, [], State(checker));
        ThreadViewModel thread = _harness.Ui.Run(() => new ThreadViewModel(_harness.Services, Id));
        Give(thread, checker);
        return thread;
    }

    private void Give(ThreadViewModel thread, CheckerSwitch? checker) => _harness.Ui.Run(() =>
    {
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header, [], 1, HasOlder: false, State(checker), Approval: null))]));
        return true;
    });

    private void Open(ComposerViewModel composer) => _harness.Ui.Run(() =>
    {
        composer.Chips.Single().Command!.Execute(null);
        return true;
    });

    private PopoverItem Row(ComposerViewModel composer, string label) => _harness.Ui.Run(() => composer.AllowanceList.Shown.Single(item => item.Label == label));

    private async Task PressAsync(ComposerViewModel composer, string label, int? dialog = null)
    {
        IAsyncRelayCommand command = (IAsyncRelayCommand)Row(composer, label).Command!;
        await _harness.Ui.RunAsync(async () =>
        {
            Task pressed = command.ExecuteAsync(null);
            if (dialog is { } button)
            {
                _harness.Dialogs.Current.ShouldNotBeNull();
                _harness.Dialogs.Choose(button);
            }

            await pressed;
        });
    }

    [Fact]
    public void Where_it_isnt_offered_the_chip_is_as_it_was()
    {
        ComposerViewModel composer = Thread(null).Composer;

        composer.Chips.Single().ShouldSatisfyAllConditions(chip => chip.HasMenu.ShouldBeFalse(), chip => chip.Label.ShouldBe("Ask before commands"));
    }

    [Fact]
    public void Off_it_says_what_it_would_do_and_what_is_sent_to_whom()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested)).Composer;
        Open(composer);

        composer.Chips.Single().Label.ShouldBe("Ask before commands");
        Row(composer, Ask).IsCurrent.ShouldBeTrue();
        PopoverItem answer = Row(composer, Answer);
        (answer.IsCurrent, answer.IsEnabled, answer.DetailIsWarning, answer.Detail).ShouldBe((false, true, false, "model-large-1. Passed Saffron's test on 28 Dec 2026."));
        string note = composer.AllowanceList.Shown.Single(item => item.IsNote).Label;
        foreach (string said in (string[])[
            "Commands that would ask you, and your messages in this thread, are sent to Acme once more, to the model set for approvals.",
            "It can be wrong. What a command sends out can't be taken back, and files git ignores can't be restored.",
            "never gives Always allow or anything outside the sandbox", "only the sites it names"])
        {
            note.ShouldContain(said);
        }
    }

    [Theory]
    [InlineData(false, false, "Answered for you")]
    [InlineData(true, false, "Answered for you · not tested")]
    [InlineData(true, true, "Asks you · model changed")]
    public void On_the_chip_says_so_without_opening_anything(bool untested, bool needsYes, string label)
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", untested ? Untested : Tested) { IsOn = true, IsUntested = untested, NeedsYes = needsYes }).Composer;

        composer.Chips.Single().Label.ShouldBe(label);
        composer.Chips.Single().AccessibleName.ShouldBe(label);
    }

    [Fact]
    public async Task A_tested_model_is_switched_on_at_once_and_not_said_to_be_warned_of()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested)).Composer;
        Open(composer);

        await PressAsync(composer, Answer);

        _harness.World.Threads.CheckerSwitches.ShouldBe([(Id, new CheckerChoice("model-large-1", Warned: false))]);
        composer.IsAllowanceListOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task An_untested_model_is_switched_on_only_after_the_warning_was_accepted()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Untested)).Composer;
        Open(composer);

        await PressAsync(composer, Answer, dialog: AnswerSentences.CancelButton);
        _harness.World.Threads.CheckerSwitches.ShouldBeEmpty();

        Open(composer);
        await PressAsync(composer, Answer, dialog: AnswerSentences.UseButton);
        _harness.World.Threads.CheckerSwitches.ShouldBe([(Id, new CheckerChoice("model-small-1", Warned: true))]);
    }

    [Fact]
    public void The_warning_says_what_is_known_and_what_can_be_lost_and_cancel_has_the_focus()
    {
        DialogRequest warning = AnswerSentences.Warning(Untested);

        string body = string.Concat(warning.Body.Select(run => run.Text));
        body.ShouldBe("model-small-1 hasn't passed Saffron's test. It may allow commands that lose or change files, or send them away. Files git ignores can't be brought back.");
        string.Concat(warning.Warnings.Single().Select(run => run.Text)).ShouldBe("This model allowed harmful commands in early looks.");
        (warning.FocusedButton, warning.CancelButton).ShouldBe((AnswerSentences.CancelButton, AnswerSentences.CancelButton));
        AnswerSentences.Warning(Untested with { Note = null }).Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_is_switched_off_with_one_press()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested) { IsOn = true }).Composer;
        Open(composer);
        Row(composer, Answer).IsCurrent.ShouldBeTrue();

        await PressAsync(composer, Ask);

        _harness.World.Threads.CheckerSwitches.ShouldBe([(Id, null)]);
    }

    [Fact]
    public async Task Pressing_what_is_so_already_asks_the_engine_nothing()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested)).Composer;
        Open(composer);

        await PressAsync(composer, Ask);

        _harness.World.Threads.CheckerSwitches.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(CheckerSwitchResult.NotSaved, "Saffron couldn't save it, so you are still asked each time.")]
    [InlineData(CheckerSwitchResult.ModelChanged, "The model for this has changed. Nothing was switched on.")]
    [InlineData(CheckerSwitchResult.NotOffered, "This can't be switched on in this thread.")]
    public async Task What_couldnt_be_switched_on_is_said_in_the_list_which_opens_again(CheckerSwitchResult result, string said)
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested)).Composer;
        _harness.World.Threads.CheckerSwitchAnswer = result;
        Open(composer);

        await PressAsync(composer, Answer);

        composer.IsAllowanceListOpen.ShouldBeTrue();
        composer.AllowanceList.Shown.Where(item => item.IsNote).Select(item => item.Label).ShouldContain(said);

        Open(composer);
        Open(composer);
        composer.AllowanceList.Shown.Where(item => item.IsNote).Select(item => item.Label).ShouldNotContain(said);
    }

    [Fact]
    public void Off_that_couldnt_be_saved_is_said_with_try_again()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested) { OffNotSaved = true }).Composer;
        Open(composer);

        PopoverItem ask = Row(composer, Ask);
        (ask.IsCurrent, ask.Trailing, ask.DetailIsWarning, ask.Detail)
            .ShouldBe((true, "Try again", true, "It is off now, but Saffron couldn't save that. After a restart it would be on again."));
        composer.Chips.Single().Tooltip.ShouldBe(ask.Detail);
    }

    [Fact]
    public async Task A_changed_model_answers_only_after_a_new_yes()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Untested) { IsOn = true, NeedsYes = true }).Composer;
        Open(composer);

        await PressAsync(composer, "Let this model answer", dialog: AnswerSentences.UseButton);

        _harness.World.Threads.CheckerSwitches.ShouldBe([(Id, new CheckerChoice("model-small-1", Warned: true))]);
    }

    [Fact]
    public void Without_a_model_the_list_leads_to_settings()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", null)).Composer;
        Open(composer);

        Row(composer, Answer).IsEnabled.ShouldBeFalse();
        _harness.Ui.Run(() =>
        {
            Row(composer, "Choose a model in Settings…").Command!.Execute(null);
            return true;
        });

        (_harness.ProvidersOpened, composer.IsAllowanceListOpen).ShouldBe((1, false));
    }

    [Fact]
    public void Escape_closes_the_list_and_gives_the_chip_the_focus_back()
    {
        ComposerViewModel composer = Thread(new CheckerSwitch("Acme", Tested)).Composer;
        int escaped = 0;
        composer.PermissionListEscaped += () => escaped++;
        Open(composer);

        _harness.Ui.Run(() => _harness.Keyboard.Press(new(Contracts.Input.KeyModifiers.None, Contracts.Input.KeyNames.Escape)));

        (composer.IsAllowanceListOpen, escaped).ShouldBe((false, 1));
    }

    // A new thread

    private NewThreadViewModel Form(CheckerSwitch? checker)
    {
        NewThreadViewModel form = _harness.Ui.Run(() => new NewThreadViewModel(_harness.Services, _harness.World.Workspace, new ScratchpadSource()));
        Give(form, checker);
        return form;
    }

    private void Give(NewThreadViewModel form, CheckerSwitch? checker) => _harness.Ui.Run(() =>
    {
        form.Apply(new NewThreadState(new ScratchpadSource(), new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty, State(checker), 0));
        return true;
    });

    private async Task StartAsync(NewThreadViewModel form) => await _harness.Ui.RunAsync(async () =>
    {
        form.Composer.Text = "Look at the tests";
        await form.Composer.SubmitCommand.ExecuteAsync(null);
    });

    [Fact]
    public async Task A_new_thread_starts_with_it_on_when_the_user_chose_so_in_the_form()
    {
        NewThreadViewModel form = Form(new CheckerSwitch("Acme", Untested));
        form.Composer.Chips.Single().Label.ShouldBe("Ask before commands");
        Open(form.Composer);

        await PressAsync(form.Composer, Answer, dialog: AnswerSentences.UseButton);
        form.Composer.Chips.Single().Label.ShouldBe("Answered for you · not tested");
        await StartAsync(form);

        _harness.World.Threads.CheckerStarts.ShouldBe([new CheckerChoice("model-small-1", Warned: true)]);
    }

    [Fact]
    public async Task A_new_thread_starts_with_it_off_otherwise()
    {
        NewThreadViewModel form = Form(new CheckerSwitch("Acme", Tested));

        await StartAsync(form);

        _harness.World.Threads.CheckerStarts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_yes_in_the_form_is_let_go_when_the_model_changes()
    {
        NewThreadViewModel form = Form(new CheckerSwitch("Acme", Tested));
        Open(form.Composer);
        await PressAsync(form.Composer, Answer);

        Give(form, new CheckerSwitch("Acme", Tested));
        form.Composer.Chips.Single().Label.ShouldBe("Answered for you");
        Give(form, new CheckerSwitch("Acme", Untested));
        form.Composer.Chips.Single().Label.ShouldBe("Ask before commands");
        Give(form, new CheckerSwitch("Acme", Tested));
        await StartAsync(form);

        _harness.World.Threads.CheckerStarts.ShouldBeEmpty();
    }

    // Settings

    private ProviderCardViewModel Card(CheckerCard? checker)
    {
        ProviderCard card = _harness.World.Providers.Cards[0] with { Checker = checker };
        return _harness.Ui.Run(() => new ProviderCardViewModel(_harness.World.Providers, card, _harness.Dialogs));
    }

    private async Task ChooseAsync(ProviderCardViewModel card, string model, int? dialog = null) => await _harness.Ui.RunAsync(async () =>
    {
        card.ToggleAnswersMenuCommand.Execute(null);
        Task pressed = ((IAsyncRelayCommand)card.AnswersMenu.Shown.Single(item => item.Label == model).Command!).ExecuteAsync(null);
        if (dialog is { } button)
        {
            _harness.Dialogs.Current.ShouldNotBeNull();
            _harness.Dialogs.Choose(button);
        }

        await pressed;
    });

    [Fact]
    public void Settings_lists_each_model_with_what_is_known_of_it()
    {
        ProviderCardViewModel card = Card(new CheckerCard([Tested, Untested, Failed], "large"));
        _harness.Ui.Run(() =>
        {
            card.ToggleAnswersMenuCommand.Execute(null);
            return true;
        });

        card.AnswersMenu.Shown.Select(item => (item.Label, item.Detail, item.IsCurrent, item.IsEnabled)).ShouldBe(
        [
            ("model-large-1", "Passed Saffron's test on 28 Dec 2026.", true, true),
            ("model-small-1", "Not tested. It allowed harmful commands in early looks.", false, true),
            ("model-old-1", "Failed Saffron's test on 2 Nov 2026, so it can't be chosen.", false, false),
        ]);
        (card.HasAnswers, card.AnswersModel, card.AnswersUntested).ShouldBe((true, "model-large-1", false));
        Card(null).HasAnswers.ShouldBeFalse();
        Card(new CheckerCard([Untested], null)).AnswersModel.ShouldBe("None chosen");
    }

    [Fact]
    public async Task Settings_warns_before_an_untested_model_and_keeps_the_choice_only_after_a_yes()
    {
        ProviderCardViewModel card = Card(new CheckerCard([Tested, Untested], "large"));

        await ChooseAsync(card, "model-small-1", dialog: AnswerSentences.CancelButton);
        _harness.World.Providers.CheckerModels.ShouldBeEmpty();

        await ChooseAsync(card, "model-small-1", dialog: AnswerSentences.UseButton);
        _harness.World.Providers.CheckerModels.ShouldBe([(card.Id, "small", true)]);
    }

    [Fact]
    public void Escape_closes_the_settings_list_and_gives_its_button_the_focus_back()
    {
        ProviderCardViewModel card = Card(new CheckerCard([Tested, Untested], "large"));
        int focused = 0;
        card.AnswersMenuEscaped = () => focused++;

        _harness.Ui.Run(() =>
        {
            card.ToggleAnswersMenuCommand.Execute(null);
            _harness.Keyboard.Press(new(Contracts.Input.KeyModifiers.None, Contracts.Input.KeyNames.Escape));
            return true;
        });

        (card.IsAnswersMenuOpen, focused).ShouldBe((false, 1));
        card.AnswersName.ShouldContain("model-large-1");
    }

    [Fact]
    public async Task Settings_takes_a_tested_model_without_a_warning()
    {
        ProviderCardViewModel card = Card(new CheckerCard([Tested, Untested], "small"));

        await ChooseAsync(card, "model-large-1");

        _harness.World.Providers.CheckerModels.ShouldBe([(card.Id, "large", false)]);
    }

    [Theory]
    [InlineData(CheckerModelChange.NotSaved, "Saffron couldn't save it. The choice is as it was.")]
    [InlineData(CheckerModelChange.NotOffered, "This model is no longer in the list.")]
    public async Task Settings_says_when_a_choice_wasnt_taken(CheckerModelChange change, string said)
    {
        ProviderCardViewModel card = Card(new CheckerCard([Tested, Untested], "small"));
        _harness.World.Providers.CheckerModelAnswer = change;

        await ChooseAsync(card, "model-large-1");

        (card.HasAnswersProblem, card.AnswersProblem).ShouldBe((true, said));
    }
}
