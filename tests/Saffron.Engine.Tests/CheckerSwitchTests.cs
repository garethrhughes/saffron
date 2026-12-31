using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0046, AC-1 and AC-2, as the page sees them: the switch in a thread and in a new one, and the setting on a provider's card.</summary>
public sealed class CheckerSwitchTests : IAsyncDisposable
{
    private static readonly ProviderId Fake = new("fake");
    private static readonly DateOnly Tested = new(2026, 12, 28);
    private static readonly CheckerModelCard Passed = new("fake-default", CheckerWorld.Passed, CheckerStanding.Passed, Tested);
    private static readonly CheckerModelCard Untested = new("fake-large", CheckerWorld.Untested, CheckerStanding.Untested);
    private static readonly CheckerChoice Yes = new(CheckerWorld.Passed, Warned: false);

    private readonly CheckerWorld _world = new();
    private InterceptingStore? _store;

    public CheckerSwitchTests() => Fixture.WrapStore = inner => _store = new InterceptingStore(inner);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => Fixture.Engine.Threads;

    private IProviderSettings Settings => Fixture.Engine.Providers;

    private static CheckerSwitch Switch(CheckerModelCard now) => new("Fake Provider", now) { Registries = true };

    /// <summary>Every yes here is one of before Saffron let some commands run unasked (feature 0056, AC-14; <see cref="UnaskedTests"/> has the others), and the switch says so.</summary>
    private Task SeesAsync(CheckerSwitch expected) => _world.View.WaitForAsync(view => view.Composer?.Checker == expected with { LooksAtEverything = expected.IsOn });

    private async Task<ProviderCard> CardAsync() => (await TurnTests.FirstAsync(Settings.ObserveAsync(Token))).Single();

    [Fact]
    public async Task A_thread_shows_its_switch_off_then_on_then_off()
    {
        CheckerSwitch off = Switch(Passed);
        await _world.StartAsync(on: false);
        await SeesAsync(off);

        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(off with { IsOn = true });

        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(off);
    }

    [Fact]
    public async Task Another_model_in_the_setting_shows_at_once_and_waits_for_the_users_yes_in_the_thread()
    {
        await _world.StartAsync();

        (await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.Set);
        await SeesAsync(Switch(Untested) with { IsOn = true, NeedsYes = true });

        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.ModelChanged);
        (await Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Untested, Warned: false), Token)).ShouldBe(CheckerSwitchResult.NeedsWarning);
        (await Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Untested, Warned: true), Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(Switch(Untested) with { IsOn = true, IsUntested = true });
    }

    [Fact]
    public async Task A_model_that_a_reply_named_instead_is_the_one_a_yes_is_asked_for()
    {
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2-default"));
        await _world.StartAsync();

        await _world.CardAsync("echo hi");

        await SeesAsync(Switch(new CheckerModelCard("fake-default", "fake-2-default", CheckerStanding.Untested)) with { IsOn = true, NeedsYes = true });
    }

    /// <summary>What the chip says is what is done: a card with no call, though the right model would answer the next time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_it_says_that_it_needs_a_yes_no_model_is_asked(bool untested)
    {
        (string alias, string right) = untested ? ("fake-large", CheckerWorld.Untested) : ("fake-default", CheckerWorld.Passed);
        CheckerSwitch needsYes = Switch(new CheckerModelCard(alias, "fake-2", CheckerStanding.Untested)) with { IsOn = true, NeedsYes = true, IsUntested = untested };
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2"));
        await _world.StartAsync(on: false, checker: new CheckerChoice(right, untested), untested: untested);
        await CardThenDenyAsync("echo first");
        await SeesAsync(needsYes);
        _world.Answers(CheckerWorld.Said("allow", model: right));

        ApprovalCard card = await CardThenDenyAsync("echo second");

        (card.Checker!.Why, card.Checker.Model, Fixture.Provider.CheckRequests.Count).ShouldBe((CheckerCardReason.ConfirmModel, "fake-2", 1));
        _world.Codes().ShouldBe(["another_model", "confirm_model"]);
        _world.View.Composer!.Checker.ShouldBe(needsYes with { LooksAtEverything = true });
    }

    [Fact]
    public async Task An_untested_name_that_now_means_another_model_isnt_asked_without_a_new_yes()
    {
        _world.Answers(CheckerWorld.Said("allow", model: CheckerWorld.Untested));
        await _world.StartAsync(on: false, checker: new CheckerChoice(CheckerWorld.Untested, Warned: true), untested: true);
        Lists("fake-2-large");

        ApprovalCard card = await CardThenDenyAsync("echo hi");

        (card.Checker!.Why, card.Checker.Model, Fixture.Provider.CheckRequests.Count).ShouldBe((CheckerCardReason.ConfirmModel, "fake-2-large", 0));
        await SeesAsync(Switch(Untested with { Model = "fake-2-large" }) with { IsOn = true, IsUntested = true, NeedsYes = true });
    }

    [Fact]
    public async Task An_untested_model_that_has_since_failed_doesnt_show_as_answering()
    {
        await _world.StartAsync(on: false, checker: new CheckerChoice(CheckerWorld.Untested, Warned: true), untested: true);
        Lists("fake-0-bad");
        Fixture.Provider.Checker = Fixture.Provider.Checker! with { Tests = [Fixture.Provider.Checker.Tests[0] with { Model = "fake-0-bad", Passed = false }] };

        ApprovalCard card = await CardThenDenyAsync("echo hi");

        (card.Checker!.Why, Fixture.Provider.CheckRequests.Count).ShouldBe((CheckerCardReason.ModelFailed, 0));
        await SeesAsync(Switch(new CheckerModelCard("fake-large", "fake-0-bad", CheckerStanding.Failed, Tested)) with { IsOn = true, IsUntested = true, NeedsYes = true });
    }

    /// <summary>The name a reply gave is of no use once the switch was off, or the setting was set again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Off_or_a_choice_in_the_setting_forgets_the_other_model(bool off)
    {
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2-default"));
        await _world.StartAsync();
        await CardThenDenyAsync("echo first");
        _world.Answers(CheckerWorld.Said("allow"));

        if (off)
        {
            await Threads.SetCheckerAsync(_world.Thread, choice: null, Token);
            await SeesAsync(Switch(Passed));
            (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.Done);
        }
        else
        {
            (await Settings.SetCheckerModelAsync(Fake, "fake-default", warned: false, Token)).ShouldBe(CheckerModelChange.Set);
        }

        await SeesAsync(Switch(Passed) with { IsOn = true });
        (await _world.RunAsync("echo second")).Allowed.ShouldBeTrue();
    }

    /// <summary>A pass is no yes: of two that passed, only the one the user agreed to answers.</summary>
    [Fact]
    public async Task Of_two_models_that_passed_the_one_the_user_said_yes_to_answers()
    {
        CheckerSupport support = Fixture.Provider.Checker!;
        Fixture.Provider.Checker = support with { Tests = [.. support.Tests, support.Tests[0] with { Model = "fake-2-default" }] };
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2-default"));
        await _world.StartAsync();
        await CardThenDenyAsync("echo first");

        (await Threads.SetCheckerAsync(_world.Thread, new CheckerChoice("fake-2-default", Warned: false), Token)).ShouldBe(CheckerSwitchResult.Done);

        await SeesAsync(Switch(Passed with { Model = "fake-2-default" }) with { IsOn = true });
        (await _world.RunAsync("echo second")).Allowed.ShouldBeTrue();
        _world.Answers(CheckerWorld.Said("allow"));
        await CardThenDenyAsync("echo third");
        await SeesAsync(Switch(Passed) with { IsOn = true, NeedsYes = true });
        _world.Codes().ShouldBe(["another_model", "another_model"]);
    }

    /// <summary>Off is the last word, also over a yes that is being saved: that one never counts, and no model is asked by it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Off_while_a_yes_is_being_saved_never_turns_it_on(bool byItsTokenAlone)
    {
        using CancellationTokenSource press = new();
        (Task<CheckerSwitchResult> yes, TaskCompletionSource told) = await YesBeingSavedAsync(press.Token);

        if (byItsTokenAlone)
        {
            await press.CancelAsync();
        }
        else
        {
            (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done, "off doesn't wait for it");
        }

        Task card = CardThenDenyAsync("echo hi");
        told.SetResult();

        (await yes).ShouldBe(CheckerSwitchResult.TurnedOff);
        await card;
        _world.Threads.CheckerIn(_world.Thread).ShouldBeNull();
        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldBeNull();
        _world.View.Composer!.Checker!.IsOn.ShouldBeFalse();
        Fixture.Provider.CheckRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_yes_taken_back_before_it_was_told_that_it_is_stored_is_off_after_a_restart()
    {
        (_, TaskCompletionSource told) = await YesBeingSavedAsync(Token);
        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldNotBeNull("it is stored");
        _ = Threads.SetCheckerAsync(_world.Thread, choice: null, Token);

        await _world.NextTurnAfterARestartAsync("Go on");

        await SeesAsync(Switch(Passed));
        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldBeNull();
        told.SetResult();
    }

    /// <summary>The page sends every no; one that changes nothing leaves no event, and one behind a write that isn't stored yet is written too.</summary>
    [Fact]
    public async Task A_no_where_it_is_off_already_is_not_stored_again()
    {
        await _world.StartAsync(on: false);
        TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int offs = 0;
        _store!.HoldWritten = command =>
        {
            if (!command.Ops.OfType<TurnCheckerOff>().Any())
            {
                return null;
            }

            offs++;
            return told.Task;
        };

        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);
        offs.ShouldBe(0);

        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.Done);
        Task<CheckerSwitchResult> no = Threads.SetCheckerAsync(_world.Thread, choice: null, Token);
        Task<CheckerSwitchResult> another = Threads.SetCheckerAsync(_world.Thread, choice: null, Token);
        offs.ShouldBe(2, "nobody knows yet whether the first is stored");
        told.SetResult();
        (await no, await another, await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe((CheckerSwitchResult.Done, CheckerSwitchResult.Done, CheckerSwitchResult.Done));
        offs.ShouldBe(2);
    }

    /// <summary>The no can be the first to arrive: the yes it took back is then over before it begins.</summary>
    [Fact]
    public async Task A_yes_that_comes_after_its_own_no_is_not_stored()
    {
        await _world.StartAsync(on: false);

        (await Threads.SetCheckerAsync(_world.Thread, Yes, new CancellationToken(canceled: true))).ShouldBe(CheckerSwitchResult.TurnedOff);

        (_world.Threads.CheckerIn(_world.Thread), await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token)).ShouldBe((null, null));
        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.Done, "the next yes is another one");
    }

    private async Task<(Task<CheckerSwitchResult> Yes, TaskCompletionSource Told)> YesBeingSavedAsync(CancellationToken cancellationToken)
    {
        await _world.StartAsync(on: false);
        TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource given = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWritten = command =>
        {
            if (!command.Ops.OfType<TurnCheckerOn>().Any())
            {
                return null;
            }

            given.SetResult();
            return told.Task;
        };
        Task<CheckerSwitchResult> yes = Threads.SetCheckerAsync(_world.Thread, Yes, cancellationToken);
        await given.Task.WaitAsync(Patience.Limit, Token);
        await Fixture.Store.FlushAsync(Token);
        return (yes, told);
    }

    /// <summary>The explanation says what a command reaches, so it follows the switch in Settings, Sandbox.</summary>
    [Fact]
    public async Task It_says_whether_commands_have_the_registries_here_and_in_a_new_thread()
    {
        await _world.StartAsync(on: false);
        await SeesAsync(Switch(Passed));
        await using IAsyncEnumerator<NewThreadState> states = Fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token).GetAsyncEnumerator(Token);
        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker!.Registries.ShouldBeTrue();

        await Fixture.Engine.Registries.SetOnAsync(allowed: false, Token);

        await SeesAsync(Switch(Passed) with { Registries = false });
        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker!.Registries.ShouldBeFalse();
    }

    private void Lists(string large) => Fixture.Provider.Models = [new ModelInfo("fake-large", IsDefault: false) { Model = large }, Fixture.Provider.Models[1]];

    private async Task<ApprovalCard> CardThenDenyAsync(string command)
    {
        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync(command);
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await reply;
        return card;
    }

    [Fact]
    public async Task An_off_that_isnt_saved_says_so_until_it_is()
    {
        await _world.StartAsync();
        _store!.HoldWrite = command => command.Ops.OfType<TurnCheckerOff>().Any() ? Task.FromException(new StoreWriteException("The test refused this write.")) : null;

        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.NotSaved);
        await SeesAsync(Switch(Passed) with { OffNotSaved = true });

        _store.HoldWrite = null;
        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(Switch(Passed));
    }

    /// <summary>Its first turn is told too who answers.</summary>
    [Fact]
    public async Task A_new_thread_can_start_with_it_on()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false, checker: Yes);

        CommandReply reply = await _world.RunAsync("echo hi");

        reply.Allowed.ShouldBeTrue();
        await SeesAsync(Switch(Passed) with { IsOn = true });
        Fixture.Provider.Requests.ShouldHaveSingleItem().UserMessage.ShouldContain(SaffronPreamble.CheckerApproves);
        Fixture.Column("SELECT kind FROM event WHERE kind = 'checker_switched'").Count.ShouldBe(1);
        await _world.NextTurnAfterARestartAsync("Go on");
        await SeesAsync(Switch(Passed) with { IsOn = true });
    }

    public static TheoryData<string, bool> Refused => new() { { CheckerWorld.Untested, false }, { CheckerWorld.Passed, true }, { "fake-9", true } };

    /// <summary>The setting names the untested model: a yes without the warning, and one for another model, leave it off.</summary>
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_new_thread_starts_with_it_off_when_the_yes_isnt_for_the_model_there_is(string model, bool warned)
    {
        await _world.StartAsync(on: false, checker: new CheckerChoice(model, warned), untested: true);

        await _world.CardAsync("echo hi");

        Fixture.Provider.CheckRequests.ShouldBeEmpty();
        await SeesAsync(Switch(Untested));
    }

    [Fact]
    public async Task The_new_threads_form_has_it_and_hears_of_another_model()
    {
        await Fixture.StartAsync();
        await using IAsyncEnumerator<NewThreadState> states = Fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token).GetAsyncEnumerator(Token);
        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker.ShouldBe(Switch(Passed));

        await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token);

        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker.ShouldBe(Switch(Untested));
    }

    [Fact]
    public async Task The_providers_card_lists_its_models_with_what_is_known_of_each()
    {
        Fixture.Provider.Checker = Fixture.Provider.Checker! with { Notes = new Dictionary<string, string> { [CheckerWorld.Untested] = "was slow" } };
        await Fixture.StartAsync();

        CheckerCard checker = (await CardAsync()).Checker!;
        (checker.Models[0], checker.Models[1], checker.Chosen).ShouldBe((Untested with { Note = "was slow" }, Passed, "fake-default"));

        (await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: false, Token)).ShouldBe(CheckerModelChange.NeedsWarning);
        (await CardAsync()).Checker!.Chosen.ShouldBe("fake-default");
        (await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.Set);
        (await CardAsync()).Checker!.Chosen.ShouldBe("fake-large");
    }

    [Fact]
    public async Task A_choice_that_isnt_saved_leaves_the_model_as_it_was()
    {
        await Fixture.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<SetSetting>().Any(set => set.Key == CheckerModels.KeyFor("fake"));

        (await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.NotSaved);

        (await CardAsync()).Checker!.Chosen.ShouldBe("fake-default");
    }

    /// <summary>The adapter says whether it can make such a call at all.</summary>
    [Fact]
    public async Task A_provider_that_cant_answer_approvals_shows_neither()
    {
        Fixture.Provider.Checker = null;
        await _world.StartAsync(on: false);
        await _world.View.WaitForAsync(view => view.Composer is not null);

        _world.View.Composer!.Checker.ShouldBeNull();
        (await CardAsync()).Checker.ShouldBeNull();
        (await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.NotOffered);
        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.NotOffered);
    }
}
