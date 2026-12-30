using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0046, AC-1 and AC-9 (ADR 0086, point 11): which model answers, what the user's yes to it covers, and that the model a reply names decides, never the alias it was asked by.
/// </summary>
public sealed class CheckerModelTests : IAsyncDisposable
{
    private readonly CheckerWorld _world = new();

    private InterceptingStore? _store;

    public CheckerModelTests() => Fixture.WrapStore = inner => _store = new InterceptingStore(inner);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private CheckerModels Models => Fixture.Engine.CheckerModels;

    private void Tested(params (string Model, bool Passed)[] tests) => Fixture.Provider.Checker = Fixture.Provider.Checker! with
    {
        Tests = [.. tests.Select(test => new CheckerTest(test.Model, CheckerQuestion.InstructionsId, 1, new DateOnly(2026, 12, 28), test.Passed))],
    };

    /// <param name="model">The one the user was shown; null for the one that is set now.</param>
    private Task<CheckerSwitchResult> TurnAsync(bool on, bool warned = false, string? model = null) =>
        _world.Threads.SetCheckerAsync(_world.Thread, on ? new CheckerChoice(model ?? _world.Threads.NewThreadComposer().Checker?.Now?.Name ?? "none", warned) : null, Token);

    [Fact]
    public async Task With_none_set_it_is_the_default_model_when_that_exact_one_passed()
    {
        await Fixture.StartAsync();

        Models.Current.ShouldBe(new CheckerModel("fake-default", CheckerWorld.Passed, CheckerStanding.Passed));
    }

    public static TheoryData<string> NoDefaults => ["untested", "failed", "other version", "other instructions", "other way", "unknown name", "no support"];

    [Theory]
    [MemberData(nameof(NoDefaults))]
    public async Task A_default_model_that_didnt_pass_just_so_is_never_used_unasked(string why)
    {
        CheckerSupport support = Fixture.Provider.Checker!;
        CheckerTest pass = support.Tests[0];
        Fixture.Provider.Checker = why switch
        {
            "untested" => support with { Tests = [] },
            "failed" => support with { Tests = [pass with { Passed = false }] },
            "other version" => support with { CheckedRuntimeVersions = ["0.9.9"] },
            "other instructions" => support with { Tests = [pass with { InstructionsId = "000000000000" }] },
            "other way" => support with { WayOfCalling = 2 },
            "no support" => null,
            _ => support,
        };
        if (why == "unknown name")
        {
            Fixture.Provider.Models = [new ModelInfo("fake-default", IsDefault: true)];
        }

        await _world.StartAsync(on: false);

        Models.Current.ShouldBeNull();
        (await TurnAsync(on: true, warned: true)).ShouldBe(CheckerSwitchResult.NotOffered);
    }

    [Fact]
    public async Task An_untested_model_is_set_only_after_the_warning_and_is_kept_across_a_restart()
    {
        await Fixture.StartAsync();

        (await Models.SetAsync("fake-large", warned: false, Token)).ShouldBe(CheckerModelChange.NeedsWarning);
        Models.Current!.Alias.ShouldBe("fake-default");
        (await Models.SetAsync("fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.Set);

        await Fixture.RestartAsync();
        Models.Current.ShouldBe(new CheckerModel("fake-large", CheckerWorld.Untested, CheckerStanding.Untested));
        Fixture.Column("SELECT key || ' ' || value_json FROM setting WHERE key LIKE 'approvals.%'").ShouldBe(["""approvals.model.fake {"alias":"fake-large"}"""]);
    }

    [Fact]
    public async Task One_that_was_tested_and_failed_cant_be_chosen_and_one_not_listed_neither()
    {
        Tested((CheckerWorld.Passed, true), (CheckerWorld.Untested, false));
        await Fixture.StartAsync();

        (await Models.SetAsync("fake-large", warned: true, Token)).ShouldBe(CheckerModelChange.Failed);
        (await Models.SetAsync("other", warned: true, Token)).ShouldBe(CheckerModelChange.NotOffered);
        Models.Current!.Alias.ShouldBe("fake-default");
    }

    [Theory]
    [InlineData("""{"alias":"gone"}""")]
    [InlineData("""{"alias":null}""")]
    [InlineData("{")]
    public async Task A_setting_that_names_none_is_no_model_and_not_the_default(string json)
    {
        await Fixture.StartAsync();
        await Fixture.Store.WriteAsync(new WriteCommand([new SetSetting(CheckerModels.KeyFor("fake"), json, DateTimeOffset.UnixEpoch)], Flush: true), Token);

        await Fixture.RestartAsync();

        Models.Current.ShouldBeNull();
    }

    [Fact]
    public async Task An_untested_model_answers_in_a_thread_only_after_the_warning()
    {
        Tested();
        _world.Answers(CheckerWorld.Said("allow", model: CheckerWorld.Untested));
        await _world.StartAsync(on: false);
        await Models.SetAsync("fake-large", warned: true, Token);

        (await TurnAsync(on: true)).ShouldBe(CheckerSwitchResult.NeedsWarning);
        _world.Threads.CheckerIn(_world.Thread).ShouldBeNull();
        (await TurnAsync(on: true, warned: true)).ShouldBe(CheckerSwitchResult.Done);

        (await _world.RunAsync("echo hi")).Text.ShouldBe("hi");
        Fixture.Provider.CheckRequests.ShouldHaveSingleItem().ModelAlias.ShouldBe("fake-large");
        _world.Threads.CheckerIn(_world.Thread).ShouldBe(new ThreadCheckerRecord("fake-large", CheckerWorld.Untested, Untested: true));
    }

    /// <summary>Feature 0056: the model each request to the user was about.</summary>
    private List<string> KeptModels() => Fixture.Column("SELECT coalesce(json_extract(payload_json, '$.checker_model'), 'absent') FROM event WHERE kind = 'request' ORDER BY seq");

    /// <summary>In a thread turned on with the model that passed.</summary>
    [Theory]
    [InlineData("fake-2-default", "another_model")]
    [InlineData(null, "untested_model")]
    [InlineData("", "untested_model")]
    [InlineData(CheckerWorld.Passed + ", fake-2-default", "untested_model")]
    public async Task An_answer_from_another_model_than_the_one_that_passed_is_not_used(string? reported, string code)
    {
        foreach (string answer in (string[])["allow", "deny"])
        {
            // Once another model is known of, no more is asked until the user's yes.
            string because = code == "another_model" && answer == "deny" ? "confirm_model" : code;
            _world.Answers(CheckerWorld.Said(answer, model: reported));
            if (_world.View is null)
            {
                await _world.StartAsync();
            }

            (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo " + answer);
            (card.Checker!.Why, card.Checker.Reason, card.Checker.Model).ShouldBe(code == "another_model" ? (CheckerCardReason.ConfirmModel, null, reported) : (CheckerCardReason.ModelNotKnown, null, null));
            await _world.AnswerAsync(card, ApprovalAnswer.Deny);
            await reply;
            _world.Codes()[^1].ShouldBe(because);
            KeptModels()[^1].ShouldBe(code == "another_model" ? reported : "absent");
        }
    }

    [Theory]
    [InlineData("fake-0-bad")]
    [InlineData(CheckerWorld.Untested + ", fake-0-bad")]
    public async Task One_that_failed_never_answers_though_the_user_took_an_untested_one(string reported)
    {
        Tested((CheckerWorld.Passed, true), ("fake-0-bad", false));
        _world.Answers(CheckerWorld.Said("allow", model: reported));
        await _world.StartAsync(on: false);
        await Models.SetAsync("fake-large", warned: true, Token);
        await TurnAsync(on: true, warned: true);

        (_, ApprovalCard card) = await _world.CardAsync("echo hi");

        (card.Checker!.Why, card.Checker.Model).ShouldBe((CheckerCardReason.ModelFailed, "fake-0-bad"));
        _world.Codes().ShouldBe(["failed_model"]);
        KeptModels().ShouldBe(["fake-0-bad"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(CheckerWorld.Untested + ", fake-1-small")]
    public async Task No_name_or_several_count_as_untested_which_the_user_was_warned_of(string? reported)
    {
        _world.Answers(CheckerWorld.Said("allow", model: reported));
        await _world.StartAsync(on: false);
        await Models.SetAsync("fake-large", warned: true, Token);
        await TurnAsync(on: true, warned: true);

        (await _world.RunAsync("echo hi")).Allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_yes_to_one_untested_model_isnt_a_yes_to_the_next_until_the_user_confirms_it_by_name()
    {
        _world.Answers(CheckerWorld.Said("allow", model: "fake-2-large"));
        await _world.StartAsync(on: false);
        await Models.SetAsync("fake-large", warned: true, Token);
        await TurnAsync(on: true, warned: true);

        (Task<CommandReply> reply, ApprovalCard card) = await _world.CardAsync("echo hi");
        await _world.AnswerAsync(card, ApprovalAnswer.Deny);
        await reply;
        _world.Codes().ShouldBe(["another_model"]);

        (await TurnAsync(on: true, warned: true)).ShouldBe(CheckerSwitchResult.ModelChanged, "they were shown the name from before");
        (await TurnAsync(on: true, model: "fake-2-large")).ShouldBe(CheckerSwitchResult.NeedsWarning);
        (await TurnAsync(on: true, warned: true, model: "fake-2-large")).ShouldBe(CheckerSwitchResult.Done);
        _world.Threads.CheckerIn(_world.Thread)!.Model.ShouldBe("fake-2-large");
        (await _world.RunAsync("echo another")).Allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task Turning_it_on_that_isnt_stored_leaves_it_off()
    {
        await _world.StartAsync(on: false);
        _store!.FailWrite = command => command.Ops.OfType<TurnCheckerOn>().Any();

        (await TurnAsync(on: true)).ShouldBe(CheckerSwitchResult.NotSaved);

        _world.Threads.CheckerIn(_world.Thread).ShouldBeNull();
    }

    [Theory]
    [InlineData(1, "Done")]
    [InlineData(2, "NotSaved")]
    public async Task Turning_it_off_counts_at_once_and_is_tried_twice(int failures, string result)
    {
        _world.Answers(CheckerWorld.Said("allow"));
        await _world.StartAsync();
        int left = failures;
        _store!.HoldWrite = command => command.Ops.OfType<TurnCheckerOff>().Any() && left-- > 0 ? Task.FromException(new StoreWriteException("The test refused this write.")) : null;

        (await TurnAsync(on: false)).ToString().ShouldBe(result);

        _world.Threads.CheckerIn(_world.Thread).ShouldBeNull();
        (await Fixture.Store.ReadCheckerAsync(_world.Thread.Value, Token) is null).ShouldBe(failures == 1);
        await _world.CardAsync("echo hi");
        Fixture.Provider.CheckRequests.ShouldBeEmpty();
    }
}
