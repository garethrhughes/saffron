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

    private Task SeesAsync(CheckerSwitch expected) => _world.View.WaitForAsync(view => view.Composer?.Checker == expected);

    private async Task<ProviderCard> CardAsync() => (await TurnTests.FirstAsync(Settings.ObserveAsync(Token))).Single();

    [Fact]
    public async Task A_thread_shows_its_switch_off_then_on_then_off()
    {
        CheckerSwitch off = new("Fake Provider", Passed);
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
        await SeesAsync(new CheckerSwitch("Fake Provider", Untested) { IsOn = true, NeedsYes = true });

        (await Threads.SetCheckerAsync(_world.Thread, Yes, Token)).ShouldBe(CheckerSwitchResult.ModelChanged);
        (await Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Untested, Warned: false), Token)).ShouldBe(CheckerSwitchResult.NeedsWarning);
        (await Threads.SetCheckerAsync(_world.Thread, new CheckerChoice(CheckerWorld.Untested, Warned: true), Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(new CheckerSwitch("Fake Provider", Untested) { IsOn = true, IsUntested = true });
    }

    [Fact]
    public async Task A_model_that_a_reply_named_instead_is_the_one_a_yes_is_asked_for()
    {
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2-default"));
        await _world.StartAsync();

        await _world.CardAsync("echo hi");

        await SeesAsync(new CheckerSwitch("Fake Provider", new CheckerModelCard("fake-default", "fake-2-default", CheckerStanding.Untested)) { IsOn = true, NeedsYes = true });
    }

    [Fact]
    public async Task An_off_that_isnt_saved_says_so_until_it_is()
    {
        await _world.StartAsync();
        _store!.HoldWrite = command => command.Ops.OfType<TurnCheckerOff>().Any() ? Task.FromException(new StoreWriteException("The test refused this write.")) : null;

        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.NotSaved);
        await SeesAsync(new CheckerSwitch("Fake Provider", Passed) { OffNotSaved = true });

        _store.HoldWrite = null;
        (await Threads.SetCheckerAsync(_world.Thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);
        await SeesAsync(new CheckerSwitch("Fake Provider", Passed));
    }

    /// <summary>Its first turn is told too who answers.</summary>
    [Fact]
    public async Task A_new_thread_can_start_with_it_on()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync(on: false, checker: Yes);

        CommandReply reply = await _world.RunAsync("echo hi");

        reply.Allowed.ShouldBeTrue();
        await SeesAsync(new CheckerSwitch("Fake Provider", Passed) { IsOn = true });
        Fixture.Provider.Requests.ShouldHaveSingleItem().UserMessage.ShouldContain(SaffronPreamble.CheckerApproves);
        Fixture.Column("SELECT kind FROM event WHERE kind = 'checker_switched'").Count.ShouldBe(1);
        await _world.NextTurnAfterARestartAsync("Go on");
        await SeesAsync(new CheckerSwitch("Fake Provider", Passed) { IsOn = true });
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
        await SeesAsync(new CheckerSwitch("Fake Provider", Untested));
    }

    [Fact]
    public async Task The_new_threads_form_has_it_and_hears_of_another_model()
    {
        await Fixture.StartAsync();
        await using IAsyncEnumerator<NewThreadState> states = Fixture.Engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), Token).GetAsyncEnumerator(Token);
        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker.ShouldBe(new CheckerSwitch("Fake Provider", Passed));

        await Settings.SetCheckerModelAsync(Fake, "fake-large", warned: true, Token);

        (await states.MoveNextAsync()).ShouldBeTrue();
        states.Current.Composer.Checker.ShouldBe(new CheckerSwitch("Fake Provider", Untested));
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
