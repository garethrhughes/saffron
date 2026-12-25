using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.UI.Settings;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>Feature 0043: the page tells some codes of the engine's apart, which it can't see. They are the same on both sides.</summary>
public sealed class SignInCodesOnThePageTests
{
    [Theory]
    [InlineData(SignInCodes.NotKept, ConnectionSignInState.SignedIn)]
    [InlineData(SignInCodes.NotSaved, ConnectionSignInState.SignedIn)]
    [InlineData(SignInCodes.Changed, ConnectionSignInState.Needed)]
    [InlineData(SignInCodes.FileNotRead, ConnectionSignInState.Needed)]
    [InlineData(SignInCodes.WantsClientId, ConnectionSignInState.Needed)]
    public void Each_code_that_needs_more_than_its_sentence_gets_it(string code, ConnectionSignInState state)
    {
        string sentence = SignInCodes.Sentence(code);

        string said = SignInSentences.EndedOf(new ConnectionSignInRow(state) { Problem = sentence, ProblemCode = code }, isUsers: true)!;

        said.ShouldNotBe(sentence);
        said.Contains("you aren't signed in", StringComparison.Ordinal).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ConnectionCodes.WantsSignIn)]
    [InlineData(ConnectionCodes.MustSignIn)]
    public void A_server_that_stopped_for_want_of_a_sign_in_is_known_as_one(string code) => SignInSentences.AsksForSignInCodes.ShouldContain(code);
}
