using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.UI.Settings;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What the Connections page is given of a sign-in (feature 0043): the fake goes as the engine does, and there is a row for each way it can stand.</summary>
public sealed class SignInContractTests
{
    private static readonly ConnectionRef Docs = ConnectionRef.User("docs");

    private readonly FakeConnectionSettings _settings = new(FakeConnectionSettings.State(Row(SignInRows.All["needed"])));
    private readonly FakeConnectionSignIn _signIn;

    public SignInContractTests() => _signIn = new FakeConnectionSignIn(_settings);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ConnectionSignInRow Now => _settings.Current.Groups[0].Connections[0].SignIn!;

    private static ConnectionRow Row(ConnectionSignInRow signIn) =>
        new(Docs, string.Empty, [], ConnectionRunState.NotRunning) { Web = FakeConnectionSettings.WebOf("https://docs.example.com/mcp"), SignIn = signIn };

    [Fact]
    public void There_is_a_row_for_every_state_and_step()
    {
        SignInRows.All.Values.Select(row => row.State).Distinct().Order().ShouldBe(Enum.GetValues<ConnectionSignInState>());
        SignInRows.All.Values.Select(row => row.Attempt?.Step).OfType<ConnectionSignInStep>().Distinct().Order().ShouldBe(Enum.GetValues<ConnectionSignInStep>());
    }

    [Fact]
    public async Task It_goes_from_the_press_to_the_browser_and_one_at_a_time()
    {
        (await _signIn.StartAsync(Docs, Token)).ShouldBe(ConnectionChange.Done);
        Now.Attempt!.Question.ShouldBe(SignInRows.Question);
        (await _signIn.StartAsync(Docs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.SignInRunning);

        (await _signIn.OpenBrowserAsync(Docs, "another", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        (await _signIn.OpenBrowserAsync(Docs, SignInRows.Question.Id, Token)).ShouldBe(ConnectionChange.Done);
        Now.Attempt!.Step.ShouldBe(ConnectionSignInStep.Waiting);

        (await _signIn.CancelAsync(Docs, Token)).ShouldBe(ConnectionChange.Done);
        Now.ShouldBe(SignInRows.All["needed"]);
        (await _signIn.CancelAsync(Docs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Fact]
    public async Task A_service_that_wants_an_id_opens_no_browser_before_it_has_one()
    {
        _signIn.Next = SignInRows.ClientIdQuestion;
        await _signIn.StartAsync(Docs, Token);
        ConnectionChange refused = await _signIn.OpenBrowserAsync(Docs, "q3", Token);
        (refused.Outcome, refused.Reason is null).ShouldBe((ConnectionChangeOutcome.NotAccepted, false));

        await _signIn.SetClientIdAsync(Docs, "q3", "saffron", Token);

        Now.Attempt!.Question!.ClientId.ShouldBe(ConnectionClientIdUse.Used);
        (await _signIn.OpenBrowserAsync(Docs, "q3", Token)).ShouldBe(ConnectionChange.Done);
    }

    [Fact]
    public async Task What_is_left_of_one_that_is_gone_can_be_signed_out_of()
    {
        _settings.Publish(_settings.Current with { SignInsLeft = SignInRows.Left });

        await _signIn.SignOutAsync(SignInRows.Left[0].Connection, Token);

        _settings.Current.SignInsLeft.ShouldBe([SignInRows.Left[1]]);

        // Nothing of the other is kept: only its notice stays, until Saffron closes.
        (await _signIn.SignOutAsync(SignInRows.Left[1].Connection, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        _settings.Current.SignInsLeft.ShouldBe([SignInRows.Left[1]]);
    }

    [Theory]
    [InlineData("not asked for", ConnectionChangeOutcome.NotAccepted)]
    [InlineData("cannot", ConnectionChangeOutcome.NotAccepted)]
    [InlineData("needed", ConnectionChangeOutcome.Done)]
    [InlineData("wants more", ConnectionChangeOutcome.Done)]
    [InlineData("again", ConnectionChangeOutcome.Done)]
    public async Task One_begins_only_where_the_engine_lets_it(string row, ConnectionChangeOutcome outcome)
    {
        _signIn.End(Docs, SignInRows.All[row]);

        ConnectionChange change = await _signIn.StartAsync(Docs, Token);

        (change.Outcome, change.Reason is null, Now.Attempt is null).ShouldBe((outcome, change.IsDone, !change.IsDone));
    }

    [Theory]
    [InlineData("needed", ConnectionChangeOutcome.Gone)]
    [InlineData("waiting", ConnectionChangeOutcome.Gone)]
    [InlineData("signed in", ConnectionChangeOutcome.Done)]
    [InlineData("again", ConnectionChangeOutcome.Done)]
    [InlineData("again, waiting", ConnectionChangeOutcome.Done)]
    public async Task Sign_out_is_of_something_and_ends_a_sign_in_that_goes_on(string row, ConnectionChangeOutcome outcome)
    {
        _signIn.End(Docs, SignInRows.All[row]);

        (await _signIn.SignOutAsync(Docs, Token)).Outcome.ShouldBe(outcome);

        (Now.State, Now.Attempt).ShouldBe((ConnectionSignInState.Needed, null));
    }

    [Fact]
    public async Task An_id_that_cant_be_one_isnt_taken_and_one_that_is_kept_can_be_signed_out_of()
    {
        _signIn.Next = SignInRows.ClientIdQuestion;
        await _signIn.StartAsync(Docs, Token);

        foreach (string bad in new[] { "a\tb", "a\u200bb", new string('a', ConnectionSignInQuestion.MostClientIdCharacters + 1) })
        {
            ConnectionChange change = await _signIn.SetClientIdAsync(Docs, "q3", bad, Token);
            (change.Outcome, change.Reason is null, _signIn.ClientId).ShouldBe((ConnectionChangeOutcome.NotAccepted, false, null));
        }

        await _signIn.SetClientIdAsync(Docs, "q3", " saffron ", Token);

        _signIn.ClientId.ShouldBe("saffron");
        (await _signIn.SignOutAsync(Docs, Token)).ShouldBe(ConnectionChange.Done);
    }

    [Fact]
    public async Task Cancel_can_come_too_late()
    {
        _signIn.End(Docs, SignInRows.All["finishing"]);
        _signIn.KeptBeforeCancel = SignInRows.All["signed in"];

        ConnectionChange change = await _signIn.CancelAsync(Docs, Token);

        (change.Outcome, change.Reason is null).ShouldBe((ConnectionChangeOutcome.NotAccepted, false));
        Now.ShouldBe(SignInRows.All["signed in"]);
    }

    /// <summary>The engine makes its lists anew each time, so the page compares what is in them.</summary>
    [Fact]
    public void A_state_with_the_same_sign_in_in_new_lists_is_the_same_and_with_another_isnt()
    {
        static ConnectionSignInQuestion Copy(ConnectionSignInQuestion question) => question with { Scopes = [.. question.Scopes] };
        static ConnectionsState State(ConnectionSignInQuestion question) =>
            FakeConnectionSettings.State(Row(SignInRows.All["needed"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, question) })) with { SignInsLeft = [.. SignInRows.Left] };
        ConnectionsState one = State(Copy(SignInRows.LongQuestion));

        ReadingsOfConnections.IsSame(one, State(Copy(SignInRows.LongQuestion))).ShouldBeTrue();

        ReadingsOfConnections.IsSame(one, State(SignInRows.LongQuestion with { Scopes = [new ConnectionSignInScope("other", IsNew: true)] })).ShouldBeFalse();
        ReadingsOfConnections.IsSame(one, State(Copy(SignInRows.LongQuestion) with { Lasts = false })).ShouldBeFalse();
        ReadingsOfConnections.IsSame(one, FakeConnectionSettings.State(Row(SignInRows.All["needed"])) with { SignInsLeft = one.SignInsLeft }).ShouldBeFalse();
        ReadingsOfConnections.IsSame(one, one with { SignInsLeft = [] }).ShouldBeFalse();
    }
}
